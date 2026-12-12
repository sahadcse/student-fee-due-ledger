using System.Globalization;
using Ledger.Domain.Exceptions;
using Ledger.Domain.Services;
using Ledger.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Controllers;

public sealed record CollectionPaymentItemDto(
    Guid PaymentId,
    string ReceiptNumber,
    Guid StudentId,
    string StudentName,
    string StudentMobile,
    long Amount,
    DateTimeOffset ReceivedAt,
    bool IsReversed);

public sealed record CollectionReversalItemDto(
    Guid ReversalId,
    Guid PaymentId,
    string ReceiptNumber,
    Guid StudentId,
    string StudentName,
    long Amount,
    DateTimeOffset OriginalReceivedAt,
    DateTimeOffset ReversedAt,
    Guid ReversedByBranchId,
    string ReversedByBranchName,
    string Reason);

public sealed record DailyCollectionReportDto(
    Guid BranchId,
    string BranchName,
    string BranchCode,
    string Date,
    string Timezone,
    int PaymentCount,
    long GrossCollection,
    int ReversalCount,
    long TotalReversals,
    long NetCollection,
    List<CollectionPaymentItemDto> Payments,
    List<CollectionReversalItemDto> Reversals);

public sealed record ProgramDueItemDto(
    Guid ProgramId,
    string ProgramName,
    int StudentCount,
    long TotalFee,
    long TotalDiscount,
    long TotalPayable,
    long TotalPaid,
    long TotalDue);

public sealed record BranchDueReportDto(
    Guid BranchId,
    string BranchName,
    string BranchCode,
    int TotalStudents,
    long TotalPayable,
    long TotalPaid,
    long TotalDue,
    List<ProgramDueItemDto> Programs);

[ApiController]
[Route("branches/{branchId:guid}")]
public class ReportsController(LedgerDbContext db) : ControllerBase
{
    [HttpGet("collections")]
    public async Task<ActionResult<DailyCollectionReportDto>> GetDailyCollections(
        Guid branchId,
        [FromQuery] string? date,
        CancellationToken ct)
    {
        var branch = await db.Branches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId, ct)
            ?? throw new EntityNotFoundException("Branch", branchId);

        if (string.IsNullOrWhiteSpace(date) ||
            !DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dhakaDate))
        {
            throw new DomainValidationException("Query parameter 'date' is required in YYYY-MM-DD format.");
        }

        var (startUtc, endExclusiveUtc) = DhakaTime.GetUtcDayRange(dhakaDate);

        var paymentRows = await (
            from p in db.Payments.AsNoTracking()
            where p.BranchId == branchId && p.ReceivedAt >= startUtc && p.ReceivedAt < endExclusiveUtc
            join s in db.Students.AsNoTracking() on p.StudentId equals s.Id
            orderby p.ReceivedAt ascending, p.CreatedAt ascending
            select new
            {
                p.Id,
                p.ReceiptNumber,
                p.StudentId,
                StudentName = s.Name,
                StudentMobile = s.Mobile,
                p.Amount,
                p.ReceivedAt,
                IsReversed = p.Reversal != null
            }).ToListAsync(ct);

        // Reversals are counted on the Dhaka day they were reversed, attributed to the ORIGINAL payment's branch.
        var reversalRows = await (
            from r in db.PaymentReversals.AsNoTracking()
            where r.ReversedAt >= startUtc && r.ReversedAt < endExclusiveUtc
            join p in db.Payments.AsNoTracking() on r.PaymentId equals p.Id
            where p.BranchId == branchId
            join s in db.Students.AsNoTracking() on p.StudentId equals s.Id
            join rb in db.Branches.AsNoTracking() on r.ReversedByBranchId equals rb.Id
            orderby r.ReversedAt ascending, r.Id ascending
            select new
            {
                ReversalId = r.Id,
                PaymentId = p.Id,
                p.ReceiptNumber,
                p.StudentId,
                StudentName = s.Name,
                p.Amount,
                OriginalReceivedAt = p.ReceivedAt,
                r.ReversedAt,
                r.ReversedByBranchId,
                ReversedByBranchName = rb.Name,
                r.Reason
            }).ToListAsync(ct);

        var payments = paymentRows.Select(x => new CollectionPaymentItemDto(
            x.Id,
            x.ReceiptNumber,
            x.StudentId,
            x.StudentName,
            x.StudentMobile,
            x.Amount,
            DhakaTime.ToDhaka(x.ReceivedAt),
            x.IsReversed)).ToList();

        var reversals = reversalRows.Select(x => new CollectionReversalItemDto(
            x.ReversalId,
            x.PaymentId,
            x.ReceiptNumber,
            x.StudentId,
            x.StudentName,
            x.Amount,
            DhakaTime.ToDhaka(x.OriginalReceivedAt),
            DhakaTime.ToDhaka(x.ReversedAt),
            x.ReversedByBranchId,
            x.ReversedByBranchName,
            x.Reason)).ToList();

        var grossCollection = payments.Sum(x => x.Amount);
        var totalReversals = reversals.Sum(x => x.Amount);
        var netCollection = grossCollection - totalReversals;

        return Ok(new DailyCollectionReportDto(
            branch.Id,
            branch.Name,
            branch.BranchCode,
            dhakaDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "Asia/Dhaka",
            payments.Count,
            grossCollection,
            reversals.Count,
            totalReversals,
            netCollection,
            payments,
            reversals));
    }

    [HttpGet("due-report")]
    public async Task<ActionResult<BranchDueReportDto>> GetBranchDueReport(
        Guid branchId,
        CancellationToken ct)
    {
        var branch = await db.Branches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId, ct)
            ?? throw new EntityNotFoundException("Branch", branchId);

        // Payments made at ANY branch by students enrolled in this branch reduce their due.
        var studentRows = await (
            from s in db.Students.AsNoTracking()
            where s.EnrolledBranchId == branchId
            join p in db.Programs.AsNoTracking() on s.ProgramId equals p.Id
            select new
            {
                s.ProgramId,
                ProgramName = p.Name,
                s.TotalFee,
                s.TotalDiscount,
                s.TotalPayable,
                Paid = s.Payments.Where(pay => pay.Reversal == null).Sum(pay => (long?)pay.Amount) ?? 0L
            }).ToListAsync(ct);

        var programs = studentRows
            .GroupBy(x => new { x.ProgramId, x.ProgramName })
            .Select(g =>
            {
                var totalFee = g.Sum(x => x.TotalFee);
                var totalDiscount = g.Sum(x => x.TotalDiscount);
                var totalPayable = g.Sum(x => x.TotalPayable);
                var totalPaid = g.Sum(x => x.Paid);
                return new ProgramDueItemDto(
                    g.Key.ProgramId,
                    g.Key.ProgramName,
                    g.Count(),
                    totalFee,
                    totalDiscount,
                    totalPayable,
                    totalPaid,
                    totalPayable - totalPaid);
            })
            .OrderByDescending(p => p.TotalDue)
            .ThenBy(p => p.ProgramName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var overallPayable = programs.Sum(p => p.TotalPayable);
        var overallPaid = programs.Sum(p => p.TotalPaid);

        return Ok(new BranchDueReportDto(
            branch.Id,
            branch.Name,
            branch.BranchCode,
            studentRows.Count,
            overallPayable,
            overallPaid,
            overallPayable - overallPaid,
            programs));
    }
}
