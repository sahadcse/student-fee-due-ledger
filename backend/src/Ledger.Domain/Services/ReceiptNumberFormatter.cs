using Ledger.Domain.Exceptions;

namespace Ledger.Domain.Services;

/// <summary>Receipt number: {branchCode:3 digits}{sequence:7 digits, zero padded} = 10 digits.</summary>
public static class ReceiptNumberFormatter
{
    public const int MaxSequence = 9_999_999;

    public static bool IsValidBranchCode(string? branchCode) =>
        branchCode is { Length: 3 }
        && branchCode.All(c => c is >= '0' and <= '9')
        && branchCode != "000";

    public static string Format(string branchCode, int sequenceNumber)
    {
        if (!IsValidBranchCode(branchCode))
            throw new DomainValidationException("Branch code must be exactly 3 numeric digits (001-999).");
        if (sequenceNumber < 1 || sequenceNumber > MaxSequence)
            throw new DomainValidationException($"Receipt sequence must be between 1 and {MaxSequence}.");

        return branchCode + sequenceNumber.ToString("D7");
    }
}
