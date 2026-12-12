using System.Net;
using FluentAssertions;

namespace Ledger.IntegrationTests;

[Collection("api")]
public class StudentApiTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<Guid> CreateBranch()
    {
        var (_, b) = await _client.SendJson(HttpMethod.Post, "/branches", new { name = "Br " + Http.Unique() });
        return b.GetProperty("id").GetGuid();
    }

    private async Task<(Guid ProgramId, List<Guid> CourseIds)> CreateProgram(params long[] fees)
    {
        var courses = fees.Select((f, i) => new { name = $"Course{i}", fee = f }).ToArray();
        var (res, p) = await _client.SendJson(HttpMethod.Post, "/programs", new { name = "Prog " + Http.Unique(), courses });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var ids = p.GetProperty("courses").EnumerateArray()
            .OrderBy(c => c.GetProperty("name").GetString())
            .Select(c => c.GetProperty("id").GetGuid()).ToList();
        return (p.GetProperty("id").GetGuid(), ids);
    }

    private static string RandomMobile() => "017" + Random.Shared.Next(10_000_000, 99_999_999);

    [Fact]
    public async Task Enrollment_penny_allocation_and_snapshots_survive_course_fee_change()
    {
        var branchId = await CreateBranch();
        var (programId, courseIds) = await CreateProgram(103, 103);

        var (res, s) = await _client.SendJson(HttpMethod.Post, "/students", new
        {
            branchId, programId, courseIds, name = "Rahim " + Http.Unique(), mobile = RandomMobile(), discountPercent = 15m
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        s.GetProperty("totalFee").GetInt64().Should().Be(206);
        s.GetProperty("totalDiscount").GetInt64().Should().Be(31);
        s.GetProperty("totalPayable").GetInt64().Should().Be(175);
        s.GetProperty("totalPaid").GetInt64().Should().Be(0);
        s.GetProperty("due").GetInt64().Should().Be(175);
        var cs = s.GetProperty("courses").EnumerateArray().ToList();
        cs.Sum(c => c.GetProperty("discount").GetInt64()).Should().Be(31);
        cs.Sum(c => c.GetProperty("payable").GetInt64()).Should().Be(175);
        var studentId = s.GetProperty("id").GetGuid();

        var (_, before) = await _client.SendJson(HttpMethod.Get, $"/students/{studentId}");

        // Change a course fee after enrollment.
        var (patch, _) = await _client.SendJson(HttpMethod.Patch, $"/courses/{courseIds[0]}", new { fee = 999L });
        patch.StatusCode.Should().Be(HttpStatusCode.OK);

        var (_, after) = await _client.SendJson(HttpMethod.Get, $"/students/{studentId}");
        after.GetRawText().Should().Be(before.GetRawText());
        after.GetProperty("due").GetInt64().Should().Be(175);
        after.GetProperty("courses").EnumerateArray().Select(c => c.GetProperty("fee").GetInt64())
            .Should().AllSatisfy(f => f.Should().Be(103));
        after.GetProperty("payments").GetArrayLength().Should().Be(0);
    }

    [Theory]
    [InlineData(875, 88)]  // 87.5 -> 88
    [InlineData(885, 89)]  // 88.5 -> 89 (banker's rounding would give 88)
    public async Task Enrollment_rounds_half_up(long fee, long expectedDiscount)
    {
        var branchId = await CreateBranch();
        var (programId, courseIds) = await CreateProgram(fee);

        var (res, s) = await _client.SendJson(HttpMethod.Post, "/students", new
        {
            branchId, programId, courseIds, name = "Half " + Http.Unique(), mobile = RandomMobile(), discountPercent = 10m
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        s.GetProperty("totalDiscount").GetInt64().Should().Be(expectedDiscount);
        s.GetProperty("totalPayable").GetInt64().Should().Be(fee - expectedDiscount);
    }

    [Fact]
    public async Task Search_by_name_and_mobile_and_validation_errors()
    {
        var branchId = await CreateBranch();
        var (programId, courseIds) = await CreateProgram(1000);
        var token = Http.Unique();
        var mobile = RandomMobile();

        var (res, created) = await _client.SendJson(HttpMethod.Post, "/students", new
        {
            branchId, programId, courseIds, name = $"Karim {token}", mobile = mobile.Insert(3, " "), discountPercent = 0m
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        created.GetProperty("mobile").GetString().Should().Be(mobile); // cleaned

        var (_, byName) = await _client.SendJson(HttpMethod.Get, $"/students?search={token.ToUpperInvariant()}");
        byName.GetArrayLength().Should().Be(1);
        byName[0].GetProperty("due").GetInt64().Should().Be(1000);

        var (_, byMobile) = await _client.SendJson(HttpMethod.Get, $"/students?search={mobile[3..9]}");
        byMobile.EnumerateArray().Select(x => x.GetProperty("mobile").GetString()).Should().Contain(mobile);

        // validation
        object Body(string? name = "Valid", string? mob = null, Guid? branch = null, Guid? program = null, List<Guid>? ids = null, decimal pct = 0m) =>
            new { branchId = branch ?? branchId, programId = program ?? programId, courseIds = ids ?? courseIds, name, mobile = mob ?? RandomMobile(), discountPercent = pct };

        async Task Expect(object body, HttpStatusCode code) =>
            (await _client.SendJson(HttpMethod.Post, "/students", body)).Response.StatusCode.Should().Be(code);

        await Expect(Body(name: " "), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(mob: "12345"), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(mob: "abc1234567890"), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(ids: new List<Guid>()), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(ids: [courseIds[0], courseIds[0]]), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(ids: [Guid.NewGuid()]), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(pct: 10.001m), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(pct: 101m), HttpStatusCode.UnprocessableEntity);
        await Expect(Body(branch: Guid.NewGuid()), HttpStatusCode.NotFound);
        await Expect(Body(program: Guid.NewGuid()), HttpStatusCode.NotFound);

        (await _client.SendJson(HttpMethod.Get, $"/students/{Guid.NewGuid()}")).Response.StatusCode
            .Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Idempotency_key_prevents_duplicate_students()
    {
        var branchId = await CreateBranch();
        var (programId, courseIds) = await CreateProgram(500);
        var key = "key-" + Http.Unique();
        var body = new { branchId, programId, courseIds, name = "Idem " + Http.Unique(), mobile = RandomMobile(), discountPercent = 5m };
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = key };

        var (r1, b1) = await _client.SendJson(HttpMethod.Post, "/students", body, headers);
        var (r2, b2) = await _client.SendJson(HttpMethod.Post, "/students", body, headers);

        r1.StatusCode.Should().Be(HttpStatusCode.Created);
        r2.StatusCode.Should().Be(HttpStatusCode.Created);
        b2.GetProperty("id").GetGuid().Should().Be(b1.GetProperty("id").GetGuid());

        var (_, list) = await _client.SendJson(HttpMethod.Get, $"/students?search={Uri.EscapeDataString(body.name)}");
        list.GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Enroll_ConcurrentDuplicateIdempotencyKey_CreatesSingleStudentAndReplays201()
    {
        var branchId = await CreateBranch();
        var (programId, courseIds) = await CreateProgram(1_500);
        var key = "conc-idem-" + Http.Unique();
        var mobile = "019" + Random.Shared.Next(10_000_000, 99_999_999);
        var body = new
        {
            branchId,
            programId,
            courseIds,
            name = "ConcIdem " + Http.Unique(),
            mobile,
            discountPercent = 10m
        };
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = key };

        using var barrier = new SemaphoreSlim(0, 10);
        var tasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            await barrier.WaitAsync();
            return await _client.SendJson(HttpMethod.Post, "/students", body, headers);
        }).ToArray();

        barrier.Release(10);
        var results = await Task.WhenAll(tasks);

        results.Should().AllSatisfy(r => r.Response.StatusCode.Should().Be(HttpStatusCode.Created));

        var distinctIds = results.Select(r => r.Body.GetProperty("id").GetGuid()).Distinct().ToList();
        distinctIds.Should().HaveCount(1);

        var (searchRes, list) = await _client.SendJson(HttpMethod.Get, $"/students?search={mobile}");
        searchRes.StatusCode.Should().Be(HttpStatusCode.OK);
        list.GetArrayLength().Should().Be(1);
        list[0].GetProperty("id").GetGuid().Should().Be(distinctIds[0]);
    }
}
