using System.Diagnostics;
using System.Text.Json;
using Ledger.Application.Interfaces;
using Ledger.Domain.Entities;
using Ledger.Domain.Exceptions;
using Ledger.Domain.Services;
using Ledger.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Controllers;

public sealed record CreatePaymentRequest(
    Guid BranchId,
    long Amount,
    DateTimeOffset? ReceivedAt);

public sealed record PaymentCreatedDto(
    Guid Id,
    Guid StudentId,
    Guid BranchId,
    string BranchName,
    string ReceiptNumber,
    long Amount,
    DateTimeOffset ReceivedAt,
    DateTimeOffset CreatedAt,
    long RemainingDue);

public sealed record ReversePaymentRequest(
    Guid? BranchId,
    Guid? ReversedByBranchId,
    string? Reason);

public sealed record PaymentReversedDto(
    Guid Id,
    Guid PaymentId,
    string ReceiptNumber,
    long Amount,
    Guid OriginalBranchId,
    Guid ReversedByBranchId,
    string Reason,
    DateTimeOffset ReversedAt,
    long UpdatedStudentDue);

[ApiController]
public class PaymentsController(
    LedgerDbContext db,
    IIdempotencyService idempotency,
    IDistributedLockService locks) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan StudentLockExpiry = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan StudentLockWaitTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ClockSkewTolerance = TimeSpan.FromSeconds(5);

    [HttpPost("students/{studentId:guid}/payments")]
    public async Task<IActionResult> CreatePayment(
        Guid studentId,
        [FromBody] CreatePaymentRequest request,
        CancellationToken ct)
    {
        if (request.Amount <= 0)
            throw new DomainValidationException("Payment amount must be at least 1 Taka.");

        var now = DateTimeOffset.UtcNow;
        var rawReceivedAtUtc = (request.ReceivedAt ?? now).ToUniversalTime();
        if (rawReceivedAtUtc > now.Add(ClockSkewTolerance))
            throw new DomainValidationException("Payment receivedAt cannot be in the future.");

        var receivedAtUtc = rawReceivedAtUtc > now ? now : rawReceivedAtUtc;

        var key = NormalizeIdempotencyKey(Request.Headers["Idempotency-Key"].FirstOrDefault());
        var idemScope = $"payment:{studentId}";

        if (key is not null)
        {
            var cached = await idempotency.GetAsync(idemScope, key, ct);
            if (cached is not null) return Replay(cached);

            var existingFast = await TryReplayPaymentFromDbAsync(studentId, idemScope, key, ct);
            if (existingFast is not null) return existingFast;
        }

        await using var studentLock = await AcquireStudentLockAsync(studentId, ct);

        if (key is not null)
        {
            var cached = await idempotency.GetAsync(idemScope, key, ct);
            if (cached is not null) return Replay(cached);

            var existingLocked = await TryReplayPaymentFromDbAsync(studentId, idemScope, key, ct);
            if (existingLocked is not null) return existingLocked;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Step A: Lock student row FIRST (strict lock hierarchy: students -> branch_receipt_counters).
        var student = await db.Students
            .FromSqlInterpolated($"SELECT * FROM students WHERE id = {studentId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(ct)
            ?? throw new EntityNotFoundException("Student", studentId);

        var branch = await db.Branches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == request.BranchId, ct)
            ?? throw new EntityNotFoundException("Branch", request.BranchId);

        // Step B: Compute exact current due directly from DB inside the student lock.
        var paidAmount = await GetActivePaidAmountAsync(studentId, ct);
        var currentDue = student.TotalPayable - paidAmount;

        if (request.Amount > currentDue)
            throw new DomainValidationException($"Payment amount exceeds current due of {currentDue} Taka.");

        // Step C: Lock branch receipt counter LAST so rejected payments never consume or skip a sequence number.
        var counter = await db.BranchReceiptCounters
            .FromSqlInterpolated($"SELECT * FROM branch_receipt_counters WHERE branch_id = {request.BranchId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new EntityNotFoundException("BranchReceiptCounter", request.BranchId);

        var nextSequence = counter.Next();
        var receiptNumber = ReceiptNumberFormatter.Format(branch.BranchCode, nextSequence);

        // Step D: Persist immutable payment and commit.
        var createdAt = DateTimeOffset.UtcNow;
        var effectiveReceivedAt = receivedAtUtc > createdAt ? createdAt : receivedAtUtc;
        var payment = Payment.Create(
            studentId,
            branch.Id,
            receiptNumber,
            request.Amount,
            effectiveReceivedAt,
            createdAt,
            key);

        db.Payments.Add(payment);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = new PaymentCreatedDto(
            payment.Id,
            payment.StudentId,
            branch.Id,
            branch.Name,
            payment.ReceiptNumber,
            payment.Amount,
            payment.ReceivedAt,
            payment.CreatedAt,
            currentDue - payment.Amount);

        if (key is not null)
        {
            await idempotency.SetAsync(
                idemScope,
                key,
                StatusCodes.Status201Created,
                JsonSerializer.Serialize(dto, JsonOptions),
                ct);
        }

        return Created($"/students/{studentId}/payments/{payment.Id}", dto);
    }

    [HttpPost("payments/{paymentId:guid}/reversal")]
    public async Task<IActionResult> ReversePayment(
        Guid paymentId,
        [FromBody] ReversePaymentRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new DomainValidationException("Reversal reason is required.");

        var reason = request.Reason.Trim();
        if (reason.Length > 500)
            throw new DomainValidationException("Reversal reason must be at most 500 characters.");

        var key = NormalizeIdempotencyKey(Request.Headers["Idempotency-Key"].FirstOrDefault());
        var idemScope = $"reversal:{paymentId}";

        if (key is not null)
        {
            var cached = await idempotency.GetAsync(idemScope, key, ct);
            if (cached is not null) return Replay(cached);
        }

        var paymentInfo = await db.Payments.AsNoTracking()
            .Where(p => p.Id == paymentId)
            .Select(p => new { p.Id, p.StudentId, p.BranchId })
            .FirstOrDefaultAsync(ct)
            ?? throw new EntityNotFoundException("Payment", paymentId);

        var reversedByBranchId = request.ReversedByBranchId ?? request.BranchId ?? paymentInfo.BranchId;
        var branchExists = await db.Branches.AsNoTracking()
            .AnyAsync(b => b.Id == reversedByBranchId, ct);
        if (!branchExists)
            throw new EntityNotFoundException("Branch", reversedByBranchId);

        await using var studentLock = await AcquireStudentLockAsync(paymentInfo.StudentId, ct);

        if (key is not null)
        {
            var cached = await idempotency.GetAsync(idemScope, key, ct);
            if (cached is not null) return Replay(cached);

            var usedElsewhere = await db.PaymentReversals.AsNoTracking()
                .AnyAsync(r => r.IdempotencyKey == key && r.PaymentId != paymentId, ct);
            if (usedElsewhere)
                throw new DomainConflictException("This Idempotency-Key has already been used for another reversal.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Lock student row FIRST — identical lock ordering as payments to prevent overlap or deadlocks.
        var student = await db.Students
            .FromSqlInterpolated($"SELECT * FROM students WHERE id = {paymentInfo.StudentId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(ct)
            ?? throw new EntityNotFoundException("Student", paymentInfo.StudentId);

        var payment = await db.Payments
            .Include(p => p.Reversal)
            .FirstAsync(p => p.Id == paymentId, ct);

        if (payment.Reversal is not null)
        {
            // Replay only when the exact same non-empty Idempotency-Key was supplied (e.g. Redis cache missed).
            if (key is not null && payment.Reversal.IdempotencyKey == key)
            {
                var currentPaid = await GetActivePaidAmountAsync(student.Id, ct);
                var existingDto = new PaymentReversedDto(
                    payment.Reversal.Id,
                    payment.Id,
                    payment.ReceiptNumber,
                    payment.Amount,
                    payment.BranchId,
                    payment.Reversal.ReversedByBranchId,
                    payment.Reversal.Reason,
                    payment.Reversal.ReversedAt,
                    student.TotalPayable - currentPaid);

                await tx.CommitAsync(ct);
                await idempotency.SetAsync(
                    idemScope,
                    key,
                    StatusCodes.Status200OK,
                    JsonSerializer.Serialize(existingDto, JsonOptions),
                    ct);
                return Ok(existingDto);
            }

            throw new DomainConflictException("This payment has already been reversed.");
        }

        var reversal = payment.Reverse(reversedByBranchId, reason, DateTimeOffset.UtcNow, key);
        db.PaymentReversals.Add(reversal);
        await db.SaveChangesAsync(ct);

        var paidAfterReversal = await GetActivePaidAmountAsync(student.Id, ct);
        var updatedDue = student.TotalPayable - paidAfterReversal;

        await tx.CommitAsync(ct);

        var dto = new PaymentReversedDto(
            reversal.Id,
            payment.Id,
            payment.ReceiptNumber,
            payment.Amount,
            payment.BranchId,
            reversal.ReversedByBranchId,
            reversal.Reason,
            reversal.ReversedAt,
            updatedDue);

        if (key is not null)
        {
            await idempotency.SetAsync(
                idemScope,
                key,
                StatusCodes.Status200OK,
                JsonSerializer.Serialize(dto, JsonOptions),
                ct);
        }

        return Ok(dto);
    }

    private async Task<long> GetActivePaidAmountAsync(Guid studentId, CancellationToken ct) =>
        await db.Payments
            .Where(p => p.StudentId == studentId && p.Reversal == null)
            .SumAsync(p => (long?)p.Amount, ct) ?? 0L;

    private async Task<IActionResult?> TryReplayPaymentFromDbAsync(
        Guid studentId,
        string idemScope,
        string key,
        CancellationToken ct)
    {
        var existing = await db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.IdempotencyKey == key, ct);
        if (existing is null)
            return null;

        if (existing.StudentId != studentId)
            throw new DomainConflictException("This Idempotency-Key has already been used for another student's payment.");

        var student = await db.Students.AsNoTracking()
            .FirstAsync(s => s.Id == studentId, ct);
        var branchName = await db.Branches.AsNoTracking()
            .Where(b => b.Id == existing.BranchId)
            .Select(b => b.Name)
            .FirstAsync(ct);
        var paidAmount = await GetActivePaidAmountAsync(studentId, ct);

        var dto = new PaymentCreatedDto(
            existing.Id,
            existing.StudentId,
            existing.BranchId,
            branchName,
            existing.ReceiptNumber,
            existing.Amount,
            existing.ReceivedAt,
            existing.CreatedAt,
            student.TotalPayable - paidAmount);

        var json = JsonSerializer.Serialize(dto, JsonOptions);
        await idempotency.SetAsync(idemScope, key, StatusCodes.Status201Created, json, ct);

        return new ContentResult
        {
            StatusCode = StatusCodes.Status201Created,
            ContentType = "application/json",
            Content = json
        };
    }

    private async Task<IAsyncDisposable> AcquireStudentLockAsync(Guid studentId, CancellationToken ct)
    {
        var resourceKey = $"student:{studentId}";
        var start = Stopwatch.GetTimestamp();

        while (true)
        {
            var handle = await locks.TryAcquireLockAsync(resourceKey, StudentLockExpiry, ct);
            if (handle is not null)
                return handle;

            if (Stopwatch.GetElapsedTime(start) >= StudentLockWaitTimeout)
                throw new DomainConflictException("Another operation is currently in progress for this student. Please try again.");

            await Task.Delay(Random.Shared.Next(5, 20), ct);
        }
    }

    private static string? NormalizeIdempotencyKey(string? raw)
    {
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        if (trimmed.Length > 100)
            throw new DomainValidationException("Idempotency-Key must be at most 100 characters.");
        return trimmed;
    }

    private static ContentResult Replay(IdempotentResponse stored) => new()
    {
        StatusCode = stored.StatusCode,
        ContentType = "application/json",
        Content = stored.JsonBody
    };
}
