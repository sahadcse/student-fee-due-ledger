using FluentAssertions;
using Ledger.Domain.Exceptions;
using Ledger.Domain.Services;

namespace Ledger.UnitTests;

public class ReceiptNumberFormatterTests
{
    [Fact]
    public void Formats_ten_digits()
    {
        ReceiptNumberFormatter.Format("101", 1).Should().Be("1010000001");
        ReceiptNumberFormatter.Format("001", 42).Should().Be("0010000042");
        ReceiptNumberFormatter.Format("999", 9_999_999).Should().Be("9999999999");
        ReceiptNumberFormatter.Format("101", 1).Should().HaveLength(10);
    }

    [Theory]
    [InlineData("")]
    [InlineData("10")]
    [InlineData("1011")]
    [InlineData("abc")]
    [InlineData("1a1")]
    [InlineData("000")]
    [InlineData(" 10")]
    public void Invalid_branch_code_rejected(string code)
    {
        FluentActions.Invoking(() => ReceiptNumberFormatter.Format(code, 1))
            .Should().Throw<DomainValidationException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10_000_000)]
    public void Sequence_out_of_bounds_rejected(int seq)
    {
        FluentActions.Invoking(() => ReceiptNumberFormatter.Format("101", seq))
            .Should().Throw<DomainValidationException>();
    }
}
