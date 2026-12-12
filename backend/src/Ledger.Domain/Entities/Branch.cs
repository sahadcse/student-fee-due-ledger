using Ledger.Domain.Exceptions;
using Ledger.Domain.Services;

namespace Ledger.Domain.Entities;

public class Branch
{
    private Branch() { Name = string.Empty; BranchCode = string.Empty; }

    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string BranchCode { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Branch Create(string name, string branchCode, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainValidationException("Branch name is required.");
        if (!ReceiptNumberFormatter.IsValidBranchCode(branchCode))
            throw new DomainValidationException("Branch code must be exactly 3 numeric digits (001-999).");

        return new Branch { Id = Guid.NewGuid(), Name = name.Trim(), BranchCode = branchCode, CreatedAt = now };
    }
}

public class BranchReceiptCounter
{
    private BranchReceiptCounter() { }

    public Guid BranchId { get; private set; }
    public int LastSequence { get; private set; }

    public static BranchReceiptCounter Create(Guid branchId) => new() { BranchId = branchId };

    /// <summary>Advances and returns the next receipt sequence.</summary>
    public int Next()
    {
        if (LastSequence >= ReceiptNumberFormatter.MaxSequence)
            throw new DomainConflictException("Receipt sequence exhausted for this branch.");
        return ++LastSequence;
    }
}
