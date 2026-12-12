using Ledger.Application.Interfaces;
using Ledger.Domain.Entities;
using Ledger.Domain.Exceptions;
using Ledger.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Controllers;

public sealed record CreateCourseItem(string? Name, long Fee);
public sealed record CreateProgramRequest(string? Name, List<CreateCourseItem>? Courses);
public sealed record UpdateCourseFeeRequest(long Fee);

public sealed record CourseDto(Guid Id, Guid ProgramId, string Name, long CurrentFee, DateTimeOffset UpdatedAt);
public sealed record ProgramDto(Guid Id, string Name, DateTimeOffset CreatedAt, List<CourseDto> Courses);

[ApiController]
[Route("programs")]
public class ProgramsController(LedgerDbContext db, ICacheService cache) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateProgramRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new DomainValidationException("Program name is required.");
        var name = request.Name.Trim();
        if (name.Length > 200)
            throw new DomainValidationException("Program name must be at most 200 characters.");
        if (request.Courses is null || request.Courses.Count == 0)
            throw new DomainValidationException("At least one course is required.");
        if (request.Courses.Any(c => c.Name is { Length: > 200 }))
            throw new DomainValidationException("Course name must be at most 200 characters.");

        if (await db.Programs.AnyAsync(p => p.Name == name, ct))
            throw new DomainConflictException($"A program named '{name}' already exists.");

        var now = DateTimeOffset.UtcNow;
        var program = TrainingProgram.Create(name, now);
        foreach (var c in request.Courses)
            program.AddCourse(c.Name ?? string.Empty, c.Fee, now); // 422 on bad fee/name, 409 on duplicate name

        db.Programs.Add(program);
        await db.SaveChangesAsync(ct);
        await cache.RemoveAsync(CacheKeys.Programs, ct);

        return Created($"/programs/{program.Id}", ToDto(program));
    }

    [HttpGet]
    public async Task<ActionResult<List<ProgramDto>>> List(CancellationToken ct)
    {
        var cached = await cache.GetAsync<List<ProgramDto>>(CacheKeys.Programs, ct);
        if (cached is not null) return Ok(cached);

        var programs = await db.Programs.AsNoTracking()
            .Include(p => p.Courses)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        var result = programs.Select(ToDto).ToList();
        await cache.SetAsync(CacheKeys.Programs, result, CacheKeys.Ttl, ct);
        return Ok(result);
    }

    private static ProgramDto ToDto(TrainingProgram p) => new(
        p.Id, p.Name, p.CreatedAt,
        p.Courses.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(CoursesController.ToDto).ToList());
}

[ApiController]
[Route("courses")]
public class CoursesController(LedgerDbContext db, ICacheService cache) : ControllerBase
{
    /// <summary>Updates only the course's current fee; existing enrollments keep their snapshots.</summary>
    [HttpPatch("{courseId:guid}")]
    public async Task<ActionResult<CourseDto>> UpdateFee(Guid courseId, [FromBody] UpdateCourseFeeRequest request, CancellationToken ct)
    {
        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId, ct)
                     ?? throw new EntityNotFoundException("Course", courseId);

        course.UpdateFee(request.Fee, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        await cache.RemoveAsync(CacheKeys.Programs, ct);

        return Ok(ToDto(course));
    }

    internal static CourseDto ToDto(Course c) => new(c.Id, c.ProgramId, c.Name, c.CurrentFee, c.UpdatedAt);
}
