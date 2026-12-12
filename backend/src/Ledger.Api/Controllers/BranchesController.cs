using Ledger.Application.Interfaces;
using Ledger.Domain.Entities;
using Ledger.Domain.Exceptions;
using Ledger.Domain.Services;
using Ledger.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Controllers;

public static class CacheKeys
{
    public const string Branches = "cache:branches";
    public const string Programs = "cache:programs";
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
}

public sealed record CreateBranchRequest(string? Name, string? BranchCode);
public sealed record BranchDto(Guid Id, string Name, string BranchCode, DateTimeOffset CreatedAt);

[ApiController]
[Route("branches")]
public class BranchesController(LedgerDbContext db, ICacheService cache) : ControllerBase
{
    private const int AdvisoryLockKey = 7101;

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateBranchRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new DomainValidationException("Branch name is required.");
        var name = request.Name.Trim();
        if (name.Length > 150)
            throw new DomainValidationException("Branch name must be at most 150 characters.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialize branch creation so auto-generated codes can never collide.
        await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({AdvisoryLockKey})", ct);

        if (await db.Branches.AnyAsync(b => b.Name == name, ct))
            throw new DomainConflictException($"A branch named '{name}' already exists.");

        string code;
        if (string.IsNullOrWhiteSpace(request.BranchCode))
        {
            var used = (await db.Branches.Select(b => b.BranchCode).ToListAsync(ct)).ToHashSet();
            var next = Enumerable.Range(101, 899).Select(n => n.ToString("D3")).FirstOrDefault(c => !used.Contains(c));
            code = next ?? throw new DomainConflictException("No branch codes are available.");
        }
        else
        {
            code = request.BranchCode.Trim();
        }

        var branch = Branch.Create(name, code, DateTimeOffset.UtcNow); // validates the code (001-999)
        if (await db.Branches.AnyAsync(b => b.BranchCode == branch.BranchCode, ct))
            throw new DomainConflictException($"Branch code '{branch.BranchCode}' is already in use.");

        db.Branches.Add(branch);
        db.BranchReceiptCounters.Add(BranchReceiptCounter.Create(branch.Id));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await cache.RemoveAsync(CacheKeys.Branches, ct);

        var dto = new BranchDto(branch.Id, branch.Name, branch.BranchCode, branch.CreatedAt);
        return Created($"/branches/{branch.Id}", dto);
    }

    [HttpGet]
    public async Task<ActionResult<List<BranchDto>>> List(CancellationToken ct)
    {
        var cached = await cache.GetAsync<List<BranchDto>>(CacheKeys.Branches, ct);
        if (cached is not null) return Ok(cached);

        var branches = await db.Branches.AsNoTracking()
            .OrderBy(b => b.BranchCode)
            .Select(b => new BranchDto(b.Id, b.Name, b.BranchCode, b.CreatedAt))
            .ToListAsync(ct);

        await cache.SetAsync(CacheKeys.Branches, branches, CacheKeys.Ttl, ct);
        return Ok(branches);
    }
}
