using FluentAssertions;
using Ledger.Domain.Entities;
using Ledger.Domain.Exceptions;

namespace Ledger.UnitTests;

public class EntityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(6));

    private static (TrainingProgram Program, Course A, Course B) SeedProgram()
    {
        var p = TrainingProgram.Create("Web Dev", Now);
        var a = p.AddCourse("HTML", 103, Now);
        var b = p.AddCourse("CSS", 103, Now);
        return (p, a, b);
    }

    [Fact]
    public void Course_fee_change_does_not_alter_student_snapshots()
    {
        var (p, a, b) = SeedProgram();
        var student = Student.Enroll(Guid.NewGuid(), p.Id, "Rahim", "01700000000", 15m, [a, b], Now);

        var before = student.EnrolledCourses.Select(c => (c.FeeSnapshot, c.AllocatedDiscount, c.PayableSnapshot)).ToList();
        var totals = (student.TotalFee, student.TotalDiscount, student.TotalPayable);

        a.UpdateFee(999, Now.AddDays(1));
        b.UpdateFee(1, Now.AddDays(1));

        a.CurrentFee.Should().Be(999);
        student.EnrolledCourses.Select(c => (c.FeeSnapshot, c.AllocatedDiscount, c.PayableSnapshot))
            .Should().Equal(before);
        (student.TotalFee, student.TotalDiscount, student.TotalPayable).Should().Be(totals);
        student.TotalFee.Should().Be(206);
        student.TotalDiscount.Should().Be(31);
        student.TotalPayable.Should().Be(175);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void UpdateFee_rejects_non_positive(long fee)
    {
        var (_, a, _) = SeedProgram();
        FluentActions.Invoking(() => a.UpdateFee(fee)).Should().Throw<DomainValidationException>();
    }

    [Fact]
    public void Duplicate_course_name_in_program_is_conflict()
    {
        var (p, _, _) = SeedProgram();
        FluentActions.Invoking(() => p.AddCourse("html", 50, Now)).Should().Throw<DomainConflictException>();
    }

    [Fact]
    public void Payment_validations()
    {
        var s = Guid.NewGuid();
        var b = Guid.NewGuid();
        FluentActions.Invoking(() => Payment.Create(s, b, "1010000001", 0, Now, Now))
            .Should().Throw<DomainValidationException>();
        FluentActions.Invoking(() => Payment.Create(s, b, "123", 10, Now, Now))
            .Should().Throw<DomainValidationException>();
        FluentActions.Invoking(() => Payment.Create(s, b, "1010000001", 10, Now.AddMinutes(1), Now))
            .Should().Throw<DomainValidationException>();

        var ok = Payment.Create(s, b, "1010000001", 10, Now, Now, "key");
        ok.IsReversed.Should().BeFalse();
        ok.Amount.Should().Be(10);
    }

    [Fact]
    public void Reversal_requires_reason_and_only_once()
    {
        var pay = Payment.Create(Guid.NewGuid(), Guid.NewGuid(), "1010000001", 10, Now, Now);
        var branch = Guid.NewGuid();

        FluentActions.Invoking(() => pay.Reverse(branch, "   ", Now)).Should().Throw<DomainValidationException>();
        pay.IsReversed.Should().BeFalse();

        pay.Reverse(branch, "wrong amount", Now);
        pay.IsReversed.Should().BeTrue();
        pay.Reversal!.Reason.Should().Be("wrong amount");

        FluentActions.Invoking(() => pay.Reverse(branch, "again", Now)).Should().Throw<DomainConflictException>();
    }

    [Fact]
    public void Branch_and_counter()
    {
        FluentActions.Invoking(() => Branch.Create("Main", "12", Now)).Should().Throw<DomainValidationException>();
        var branch = Branch.Create("Main", "101", Now);
        var counter = BranchReceiptCounter.Create(branch.Id);
        counter.Next().Should().Be(1);
        counter.Next().Should().Be(2);
        counter.LastSequence.Should().Be(2);
    }

    [Fact]
    public void Enroll_rejects_courses_from_other_program()
    {
        var (_, a, b) = SeedProgram();
        FluentActions.Invoking(() => Student.Enroll(Guid.NewGuid(), Guid.NewGuid(), "X", "017", 0m, [a, b], Now))
            .Should().Throw<DomainValidationException>();
    }
}
