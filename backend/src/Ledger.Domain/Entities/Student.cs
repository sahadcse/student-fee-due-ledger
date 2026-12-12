using Ledger.Domain.Exceptions;
using Ledger.Domain.Services;

namespace Ledger.Domain.Entities;

public class Student
{
    private Student()
    {
        Name = string.Empty;
        Mobile = string.Empty;
        EnrolledCourses = new List<StudentCourse>();
        Payments = new List<Payment>();
    }

    public Guid Id { get; private set; }
    public Guid EnrolledBranchId { get; private set; }
    public Guid ProgramId { get; private set; }
    public string Name { get; private set; }
    public string Mobile { get; private set; }
    public decimal DiscountPercent { get; private set; }
    public long TotalFee { get; private set; }
    public long TotalDiscount { get; private set; }
    public long TotalPayable { get; private set; }
    public DateTimeOffset EnrolledAt { get; private set; }
    public ICollection<StudentCourse> EnrolledCourses { get; private set; }
    public ICollection<Payment> Payments { get; private set; }

    /// <summary>Enrolls a student, snapshotting each course's current fee and allocated discount.</summary>
    public static Student Enroll(
        Guid branchId,
        Guid programId,
        string name,
        string mobile,
        decimal discountPercent,
        IReadOnlyList<Course> courses,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainValidationException("Student name is required.");
        if (string.IsNullOrWhiteSpace(mobile))
            throw new DomainValidationException("Mobile is required.");
        ArgumentNullException.ThrowIfNull(courses);
        if (courses.Select(c => c.Id).Distinct().Count() != courses.Count)
            throw new DomainValidationException("Duplicate courses are not allowed.");
        if (courses.Any(c => c.ProgramId != programId))
            throw new DomainValidationException("All courses must belong to the selected program.");

        var calc = FeeCalculator.Calculate(courses.Select(c => c.CurrentFee).ToList(), discountPercent);

        var student = new Student
        {
            Id = Guid.NewGuid(),
            EnrolledBranchId = branchId,
            ProgramId = programId,
            Name = name.Trim(),
            Mobile = mobile.Trim(),
            DiscountPercent = discountPercent,
            TotalFee = calc.TotalFee,
            TotalDiscount = calc.TotalDiscount,
            TotalPayable = calc.TotalPayable,
            EnrolledAt = now
        };

        for (var i = 0; i < courses.Count; i++)
        {
            student.EnrolledCourses.Add(
                StudentCourse.Create(student.Id, courses[i].Id, courses[i].Name, calc.Courses[i]));
        }

        return student;
    }
}

/// <summary>Immutable enrollment snapshot; later course fee changes never affect it.</summary>
public class StudentCourse
{
    private StudentCourse() { CourseNameSnapshot = string.Empty; }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid CourseId { get; private set; }
    public string CourseNameSnapshot { get; private set; }
    public long FeeSnapshot { get; private set; }
    public long AllocatedDiscount { get; private set; }
    public long PayableSnapshot { get; private set; }

    internal static StudentCourse Create(Guid studentId, Guid courseId, string courseName, CourseAllocation allocation) =>
        new()
        {
            Id = Guid.NewGuid(),
            StudentId = studentId,
            CourseId = courseId,
            CourseNameSnapshot = courseName,
            FeeSnapshot = allocation.FeeSnapshot,
            AllocatedDiscount = allocation.AllocatedDiscount,
            PayableSnapshot = allocation.PayableSnapshot
        };
}
