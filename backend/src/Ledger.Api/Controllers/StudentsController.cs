using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ledger.Application.Interfaces;
using Ledger.Domain.Entities;
using Ledger.Domain.Exceptions;
using Ledger.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Controllers;

public sealed record EnrollStudentRequest(
    Guid BranchId,
    Guid ProgramId,
    List<Guid>? CourseIds,
    string? Name,
    string? Mobile,
    decimal DiscountPercent);

public sealed record StudentCourseDto(Guid CourseId, string CourseName, long Fee, long Discount, long Payable);

public sealed record EnrolledStudentDto(
    Guid Id, string Name, string Mobile,
    Guid EnrolledBranchId, string EnrolledBranchName,
    Guid ProgramId, string ProgramName,
    decimal DiscountPercent, long TotalFee, long TotalDiscount, long TotalPayable,
    long TotalPaid, long Due, DateTimeOffset EnrolledAt,
    List<StudentCourseDto> Courses);

public sealed record StudentListItemDto(
    Guid Id, string Name, string Mobile,
    Guid EnrolledBranchId, string EnrolledBranchName,
    Guid ProgramId, string ProgramName,
    decimal DiscountPercent, long TotalFee, long TotalDiscount, long TotalPayable,
    long TotalPaid, long Due, DateTimeOffset EnrolledAt);

public sealed record ReversalDto(Guid Id, string Reason, DateTimeOffset ReversedAt, Guid ReversedByBranchId, string ReversedByBranchName);

public sealed record PaymentDto(
    Guid Id, string ReceiptNumber, long Amount, Guid BranchId, string BranchName,
    DateTimeOffset ReceivedAt, DateTimeOffset CreatedAt, bool IsReversed, ReversalDto? Reversal);

public sealed record StudentLedgerDto(
    Guid Id, string Name, string Mobile,
    Guid EnrolledBranchId, string EnrolledBranchName,
    Guid ProgramId, string ProgramName,
    decimal DiscountPercent, long TotalFee, long TotalDiscount, long TotalPayable,
    long TotalPaid, long Due, DateTimeOffset EnrolledAt,
    List<StudentCourseDto> Courses, List<PaymentDto> Payments);

[ApiController]
[Route("students")]
public partial class StudentsController(
    LedgerDbContext db,
    IIdempotencyService idempotency,
    IDistributedLockService locks) : ControllerBase
{
    private const string IdempotencyScope = "students:create";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan IdempotencyLockExpiry = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdempotencyLockWaitTimeout = TimeSpan.FromSeconds(5);

    [GeneratedRegex(@"^\+?\d{10,15}$")]
    private static partial Regex MobileRegex();

    [HttpPost]
    public async Task<IActionResult> Enroll([FromBody] EnrollStudentRequest request, CancellationToken ct)
    {
        var key = Request.Headers["Idempotency-Key"].FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(key))
            return await EnrollCore(request, ct);

        if (key.Length > 100)
            throw new DomainValidationException("Idempotency-Key must be at most 100 characters.");

        var stored = await idempotency.GetAsync(IdempotencyScope, key, ct);
        if (stored is not null) return Replay(stored);

        await using var guard = await AcquireIdempotencyLockAsync(key, ct);

        // Re-check inside the acquired lock in case a concurrent identical request just populated the cache.
        stored = await idempotency.GetAsync(IdempotencyScope, key, ct);
        if (stored is not null) return Replay(stored);

        var result = await EnrollCore(request, ct);
        if (result is CreatedResult { Value: not null } created)
        {
            await idempotency.SetAsync(IdempotencyScope, key, StatusCodes.Status201Created,
                JsonSerializer.Serialize(created.Value, JsonOptions), ct);
        }
        return result;
    }

    private async Task<IAsyncDisposable> AcquireIdempotencyLockAsync(string key, CancellationToken ct)
    {
        var resourceKey = $"idem:{IdempotencyScope}:{key}";
        var start = Stopwatch.GetTimestamp();

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var handle = await locks.TryAcquireLockAsync(resourceKey, IdempotencyLockExpiry, ct);
            if (handle is not null)
                return handle;

            if (Stopwatch.GetElapsedTime(start) >= IdempotencyLockWaitTimeout)
                throw new DomainConflictException("A request with this Idempotency-Key is already being processed.");

            await Task.Delay(Random.Shared.Next(25, 55), ct);
        }
    }

    private ContentResult Replay(IdempotentResponse stored) => new()
    {
        StatusCode = stored.StatusCode,
        ContentType = "application/json",
        Content = stored.JsonBody
    };

    private async Task<IActionResult> EnrollCore(EnrollStudentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new DomainValidationException("Student name is required.");
        var name = request.Name.Trim();
        if (name.Length > 200)
            throw new DomainValidationException("Student name must be at most 200 characters.");

        var mobile = NormalizeMobile(request.Mobile);

        if (request.CourseIds is null || request.CourseIds.Count == 0)
            throw new DomainValidationException("At least one course must be selected.");
        if (request.CourseIds.Distinct().Count() != request.CourseIds.Count)
            throw new DomainValidationException("Duplicate course ids are not allowed.");

        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == request.BranchId, ct)
                     ?? throw new EntityNotFoundException("Branch", request.BranchId);
        var program = await db.Programs.Include(p => p.Courses).FirstOrDefaultAsync(p => p.Id == request.ProgramId, ct)
                      ?? throw new EntityNotFoundException("Program", request.ProgramId);

        var byId = program.Courses.ToDictionary(c => c.Id);
        var missing = request.CourseIds.Where(id => !byId.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            throw new DomainValidationException(
                $"Course(s) not part of the selected program: {string.Join(", ", missing)}.");

        var selected = request.CourseIds.Select(id => byId[id]).ToList();

        var student = Student.Enroll(branch.Id, program.Id, name, mobile, request.DiscountPercent, selected, DateTimeOffset.UtcNow);

        db.Students.Add(student);
        await db.SaveChangesAsync(ct);

        var dto = new EnrolledStudentDto(
            student.Id, student.Name, student.Mobile,
            branch.Id, branch.Name, program.Id, program.Name,
            student.DiscountPercent, student.TotalFee, student.TotalDiscount, student.TotalPayable,
            0, student.TotalPayable, student.EnrolledAt,
            student.EnrolledCourses.Select(ToCourseDto).ToList());

        return Created($"/students/{student.Id}", dto);
    }

    [HttpGet]
    public async Task<ActionResult<List<StudentListItemDto>>> List([FromQuery] string? search, CancellationToken ct)
    {
        var query = db.Students.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(s => EF.Functions.ILike(s.Name, pattern) || EF.Functions.ILike(s.Mobile, pattern));
        }

        var items = await (
            from s in query
            join b in db.Branches on s.EnrolledBranchId equals b.Id
            join p in db.Programs on s.ProgramId equals p.Id
            orderby s.EnrolledAt descending
            select new
            {
                s.Id, s.Name, s.Mobile, BranchId = b.Id, BranchName = b.Name, ProgramId = p.Id, ProgramName = p.Name,
                s.DiscountPercent, s.TotalFee, s.TotalDiscount, s.TotalPayable, s.EnrolledAt,
                Paid = s.Payments.Where(x => x.Reversal == null).Sum(x => x.Amount)
            }).ToListAsync(ct);

        return Ok(items.Select(x => new StudentListItemDto(
            x.Id, x.Name, x.Mobile, x.BranchId, x.BranchName, x.ProgramId, x.ProgramName,
            x.DiscountPercent, x.TotalFee, x.TotalDiscount, x.TotalPayable, x.Paid, x.TotalPayable - x.Paid, x.EnrolledAt)).ToList());
    }

    [HttpGet("{studentId:guid}")]
    public async Task<ActionResult<StudentLedgerDto>> Get(Guid studentId, CancellationToken ct)
    {
        var s = await db.Students.AsNoTracking()
                    .Include(x => x.EnrolledCourses)
                    .Include(x => x.Payments).ThenInclude(p => p.Reversal)
                    .AsSplitQuery()
                    .FirstOrDefaultAsync(x => x.Id == studentId, ct)
                ?? throw new EntityNotFoundException("Student", studentId);

        var branchIds = new HashSet<Guid> { s.EnrolledBranchId };
        foreach (var p in s.Payments)
        {
            branchIds.Add(p.BranchId);
            if (p.Reversal is not null) branchIds.Add(p.Reversal.ReversedByBranchId);
        }

        var branchNames = await db.Branches.AsNoTracking()
            .Where(b => branchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var programName = await db.Programs.AsNoTracking()
            .Where(p => p.Id == s.ProgramId).Select(p => p.Name).FirstAsync(ct);

        string BranchName(Guid id) => branchNames.GetValueOrDefault(id, string.Empty);

        var totalPaid = s.Payments.Where(p => p.Reversal is null).Sum(p => p.Amount);

        var payments = s.Payments
            .OrderByDescending(p => p.ReceivedAt)
            .ThenByDescending(p => p.CreatedAt)
            .Select(p => new PaymentDto(
                p.Id, p.ReceiptNumber, p.Amount, p.BranchId, BranchName(p.BranchId),
                p.ReceivedAt, p.CreatedAt, p.Reversal is not null,
                p.Reversal is null
                    ? null
                    : new ReversalDto(p.Reversal.Id, p.Reversal.Reason, p.Reversal.ReversedAt,
                        p.Reversal.ReversedByBranchId, BranchName(p.Reversal.ReversedByBranchId))))
            .ToList();

        return Ok(new StudentLedgerDto(
            s.Id, s.Name, s.Mobile, s.EnrolledBranchId, BranchName(s.EnrolledBranchId), s.ProgramId, programName,
            s.DiscountPercent, s.TotalFee, s.TotalDiscount, s.TotalPayable, totalPaid, s.TotalPayable - totalPaid, s.EnrolledAt,
            s.EnrolledCourses.OrderBy(c => c.CourseNameSnapshot).Select(ToCourseDto).ToList(),
            payments));
    }

    private static StudentCourseDto ToCourseDto(StudentCourse c) =>
        new(c.CourseId, c.CourseNameSnapshot, c.FeeSnapshot, c.AllocatedDiscount, c.PayableSnapshot);

    private static string NormalizeMobile(string? raw)
    {
        var cleaned = (raw ?? string.Empty).Trim().Replace(" ", "").Replace("-", "");
        if (!MobileRegex().IsMatch(cleaned))
            throw new DomainValidationException(
                "Mobile must be 10 to 15 digits, with an optional leading '+' (e.g. 01712345678).");
        return cleaned;
    }
}
