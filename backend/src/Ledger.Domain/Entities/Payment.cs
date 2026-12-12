using Ledger.Domain.Exceptions;

namespace Ledger.Domain.Entities;

/// <summary>Immutable once created; the only permitted change is attaching a single reversal.</summary>
public class Payment
{
    private Payment() { ReceiptNumber = string.Empty; }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid BranchId { get; private set; }
    public string ReceiptNumber { get; private set; }
    public long Amount { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public PaymentReversal? Reversal { get; private set; }

    public bool IsReversed => Reversal is not null;

    public static Payment Create(
        Guid studentId,
        Guid branchId,
        string receiptNumber,
        long amount,
        DateTimeOffset receivedAt,
        DateTimeOffset now,
        string? idempotencyKey = null)
    {
        if (amount <= 0)
            throw new DomainValidationException("Payment amount must be greater than zero.");
        if (receiptNumber is not { Length: 10 } || !receiptNumber.All(char.IsAsciiDigit))
            throw new DomainValidationException("Receipt number must be exactly 10 digits.");
        if (receivedAt > now)
            throw new DomainValidationException("ReceivedAt cannot be in the future.");

        return new Payment
        {
            Id = Guid.NewGuid(),
            StudentId = studentId,
            BranchId = branchId,
            ReceiptNumber = receiptNumber,
            Amount = amount,
            ReceivedAt = receivedAt,
            CreatedAt = now,
            IdempotencyKey = idempotencyKey
        };
    }

    public PaymentReversal Reverse(
        Guid reversedByBranchId,
        string reason,
        DateTimeOffset reversedAt,
        string? idempotencyKey = null)
    {
        if (Reversal is not null)
            throw new DomainConflictException("Payment has already been reversed.");

        Reversal = PaymentReversal.Create(Id, reversedByBranchId, reason, reversedAt, idempotencyKey);
        return Reversal;
    }
}

public class PaymentReversal
{
    private PaymentReversal() { Reason = string.Empty; }

    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public Guid ReversedByBranchId { get; private set; }
    public string Reason { get; private set; }
    public DateTimeOffset ReversedAt { get; private set; }
    public string? IdempotencyKey { get; private set; }

    internal static PaymentReversal Create(
        Guid paymentId,
        Guid reversedByBranchId,
        string reason,
        DateTimeOffset reversedAt,
        string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainValidationException("Reversal reason is required.");

        return new PaymentReversal
        {
            Id = Guid.NewGuid(),
            PaymentId = paymentId,
            ReversedByBranchId = reversedByBranchId,
            Reason = reason.Trim(),
            ReversedAt = reversedAt,
            IdempotencyKey = idempotencyKey
        };
    }
}
