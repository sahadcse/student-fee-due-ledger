using FluentAssertions;
using Ledger.Domain.Exceptions;
using Ledger.Domain.Services;

namespace Ledger.UnitTests;

public class FeeCalculatorTests
{
    [Fact]
    public void Half_up_rounds_87_5_to_88()
    {
        // 875 * 10% = 87.5
        FeeCalculator.CalculateDiscount(875, 10m).Should().Be(88);
    }

    [Fact]
    public void Half_up_rounds_88_5_to_89_proving_no_bankers_rounding()
    {
        // Banker's rounding would give 88.
        FeeCalculator.CalculateDiscount(885, 10m).Should().Be(89);
    }

    [Fact]
    public void Zero_percent_gives_no_discount()
    {
        var r = FeeCalculator.Calculate([5000], 0m);
        r.TotalDiscount.Should().Be(0);
        r.TotalPayable.Should().Be(5000);
        r.Courses[0].AllocatedDiscount.Should().Be(0);
    }

    [Fact]
    public void Hundred_percent_gives_full_discount()
    {
        var r = FeeCalculator.Calculate([5000, 1234], 100m);
        r.TotalDiscount.Should().Be(6234);
        r.TotalPayable.Should().Be(0);
        r.Courses.Should().OnlyContain(c => c.PayableSnapshot == 0);
    }

    [Theory]
    [InlineData(10.001)]
    [InlineData(0.005)]
    [InlineData(33.333)]
    public void More_than_two_decimals_rejected(double value)
    {
        var act = () => FeeCalculator.Calculate([1000], (decimal)value);
        act.Should().Throw<DomainValidationException>();
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    public void Out_of_range_rejected(double value)
    {
        var act = () => FeeCalculator.Calculate([1000], (decimal)value);
        act.Should().Throw<DomainValidationException>();
    }

    [Fact]
    public void Two_decimals_accepted()
    {
        var r = FeeCalculator.Calculate([10000], 12.34m);
        r.TotalDiscount.Should().Be(1234);
    }

    [Fact]
    public void Penny_allocation_two_courses_103_103_at_15_percent()
    {
        var r = FeeCalculator.Calculate([103, 103], 15m);

        r.TotalFee.Should().Be(206);
        r.TotalDiscount.Should().Be(31); // 30.9 -> 31
        r.TotalPayable.Should().Be(175);
        r.Courses.Sum(c => c.AllocatedDiscount).Should().Be(31);
        r.Courses.Sum(c => c.PayableSnapshot).Should().Be(175);
        r.Courses.Should().OnlyContain(c => c.PayableSnapshot == c.FeeSnapshot - c.AllocatedDiscount);
    }

    [Theory]
    [InlineData(15.0, new long[] { 103, 103, 103 })]
    [InlineData(33.33, new long[] { 1, 1, 1, 1 })]
    [InlineData(50.0, new long[] { 1, 3, 5, 7 })]
    [InlineData(99.99, new long[] { 7, 11, 13 })]
    [InlineData(0.5, new long[] { 999, 1, 250 })]
    public void Allocation_always_sums_exactly_and_stays_within_bounds(double pct, long[] fees)
    {
        var r = FeeCalculator.Calculate(fees, (decimal)pct);

        r.Courses.Sum(c => c.FeeSnapshot).Should().Be(r.TotalFee);
        r.Courses.Sum(c => c.AllocatedDiscount).Should().Be(r.TotalDiscount);
        r.Courses.Sum(c => c.PayableSnapshot).Should().Be(r.TotalPayable);
        r.TotalFee.Should().Be(r.TotalDiscount + r.TotalPayable);
        r.Courses.Should().OnlyContain(c =>
            c.AllocatedDiscount >= 0 && c.AllocatedDiscount <= c.FeeSnapshot
            && c.PayableSnapshot == c.FeeSnapshot - c.AllocatedDiscount);
    }

    [Fact]
    public void Empty_or_nonpositive_fees_rejected()
    {
        FluentActions.Invoking(() => FeeCalculator.Calculate([], 10m)).Should().Throw<DomainValidationException>();
        FluentActions.Invoking(() => FeeCalculator.Calculate([0], 10m)).Should().Throw<DomainValidationException>();
    }
}
