using Ledger.Domain.Exceptions;

namespace Ledger.Domain.Services;

public sealed record CourseAllocation(long FeeSnapshot, long AllocatedDiscount, long PayableSnapshot);

public sealed record FeeCalculation(
    long TotalFee,
    long TotalDiscount,
    long TotalPayable,
    IReadOnlyList<CourseAllocation> Courses);

/// <summary>
/// Money is whole BDT Taka stored as <see cref="long"/>.
/// All rounding is half-away-from-zero (exact .5 rounds UP), never banker's rounding.
/// </summary>
public static class FeeCalculator
{
    public static void ValidateDiscountPercent(decimal discountPercent)
    {
        if (discountPercent < 0m || discountPercent > 100m)
            throw new DomainValidationException("Discount percent must be between 0 and 100 inclusive.");

        if (decimal.Round(discountPercent, 2) != discountPercent)
            throw new DomainValidationException("Discount percent must have at most 2 decimal places.");
    }

    public static long CalculateDiscount(long fee, decimal discountPercent)
    {
        ValidateDiscountPercent(discountPercent);
        if (fee < 0)
            throw new DomainValidationException("Fee cannot be negative.");

        return (long)Math.Round(fee * discountPercent / 100m, 0, MidpointRounding.AwayFromZero);
    }

    public static FeeCalculation Calculate(IReadOnlyList<long> courseFees, decimal discountPercent)
    {
        ArgumentNullException.ThrowIfNull(courseFees);
        ValidateDiscountPercent(discountPercent);

        if (courseFees.Count == 0)
            throw new DomainValidationException("At least one course is required.");
        if (courseFees.Any(f => f <= 0))
            throw new DomainValidationException("Every course fee must be greater than zero.");

        long totalFee;
        try
        {
            totalFee = courseFees.Aggregate(0L, (acc, f) => checked(acc + f));
        }
        catch (OverflowException)
        {
            throw new DomainValidationException("Total fee is too large.");
        }

        var totalDiscount = CalculateDiscount(totalFee, discountPercent);
        var totalPayable = totalFee - totalDiscount;

        var discounts = courseFees.Select(f => CalculateDiscount(f, discountPercent)).ToArray();

        // Penny allocation: push the rounding delta onto the last course(s),
        // keeping 0 <= discount <= fee for every course.
        var delta = totalDiscount - discounts.Sum();
        for (var i = discounts.Length - 1; i >= 0 && delta != 0; i--)
        {
            var fee = courseFees[i];
            var adjusted = Math.Clamp(discounts[i] + delta, 0L, fee);
            delta -= adjusted - discounts[i];
            discounts[i] = adjusted;
        }

        var courses = courseFees
            .Select((fee, i) => new CourseAllocation(fee, discounts[i], fee - discounts[i]))
            .ToList();

        return new FeeCalculation(totalFee, totalDiscount, totalPayable, courses);
    }
}
