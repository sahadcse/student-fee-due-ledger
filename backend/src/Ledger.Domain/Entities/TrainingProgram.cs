using Ledger.Domain.Exceptions;

namespace Ledger.Domain.Entities;

public class TrainingProgram
{
    private TrainingProgram() { Name = string.Empty; Courses = new List<Course>(); }

    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public ICollection<Course> Courses { get; private set; }

    public static TrainingProgram Create(string name, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainValidationException("Program name is required.");
        return new TrainingProgram { Id = Guid.NewGuid(), Name = name.Trim(), CreatedAt = now };
    }

    public Course AddCourse(string name, long fee, DateTimeOffset now)
    {
        var course = Course.Create(Id, name, fee, now);
        if (Courses.Any(c => string.Equals(c.Name, course.Name, StringComparison.OrdinalIgnoreCase)))
            throw new DomainConflictException($"Course '{course.Name}' already exists in this program.");
        Courses.Add(course);
        return course;
    }
}

public class Course
{
    private Course() { Name = string.Empty; }

    public Guid Id { get; private set; }
    public Guid ProgramId { get; private set; }
    public string Name { get; private set; }
    public long CurrentFee { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Course Create(Guid programId, string name, long fee, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainValidationException("Course name is required.");
        EnsureValidFee(fee);
        return new Course { Id = Guid.NewGuid(), ProgramId = programId, Name = name.Trim(), CurrentFee = fee, UpdatedAt = now };
    }

    public void UpdateFee(long newFee, DateTimeOffset? now = null)
    {
        EnsureValidFee(newFee);
        CurrentFee = newFee;
        UpdatedAt = now ?? DateTimeOffset.UtcNow;
    }

    private static void EnsureValidFee(long fee)
    {
        if (fee <= 0)
            throw new DomainValidationException("Course fee must be greater than zero.");
    }
}
