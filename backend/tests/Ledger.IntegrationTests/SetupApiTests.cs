using System.Net;
using FluentAssertions;

namespace Ledger.IntegrationTests;

[Collection("api")]
public class SetupApiTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Branch_auto_code_duplicate_name_and_validation()
    {
        var name = "Branch " + Http.Unique();

        var (res, body) = await _client.SendJson(HttpMethod.Post, "/branches", new { name });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var code = body.GetProperty("branchCode").GetString()!;
        code.Should().MatchRegex(@"^\d{3}$");
        int.Parse(code).Should().BeGreaterThanOrEqualTo(101);

        // case-insensitive duplicate name
        var (dup, dupBody) = await _client.SendJson(HttpMethod.Post, "/branches", new { name = name.ToUpperInvariant() });
        dup.StatusCode.Should().Be(HttpStatusCode.Conflict);
        dupBody.GetProperty("code").GetString().Should().NotBeNullOrEmpty();

        // duplicate explicit code
        var (dupCode, _) = await _client.SendJson(HttpMethod.Post, "/branches", new { name = "Other " + Http.Unique(), branchCode = code });
        dupCode.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // invalid inputs
        (await _client.SendJson(HttpMethod.Post, "/branches", new { name = "X " + Http.Unique(), branchCode = "000" }))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await _client.SendJson(HttpMethod.Post, "/branches", new { name = "  " }))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // listing (cache invalidated on write) contains it, ordered by code
        var (listRes, list) = await _client.SendJson(HttpMethod.Get, "/branches");
        listRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var codes = list.EnumerateArray().Select(b => b.GetProperty("branchCode").GetString()!).ToList();
        codes.Should().Contain(code);
        codes.Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task Program_creation_validation_and_course_fee_patch()
    {
        var name = "Program " + Http.Unique();
        var (res, body) = await _client.SendJson(HttpMethod.Post, "/programs", new
        {
            name,
            courses = new[] { new { name = "HTML", fee = 103L }, new { name = "CSS", fee = 200L } }
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var courses = body.GetProperty("courses").EnumerateArray().ToList();
        courses.Should().HaveCount(2);

        // duplicate program name -> 409
        (await _client.SendJson(HttpMethod.Post, "/programs", new { name = name.ToLowerInvariant(), courses = new[] { new { name = "A", fee = 1L } } }))
            .Response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        // duplicate course names -> 409
        (await _client.SendJson(HttpMethod.Post, "/programs", new { name = "P " + Http.Unique(), courses = new[] { new { name = "A", fee = 1L }, new { name = "a", fee = 2L } } }))
            .Response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        // no courses / bad fee -> 422
        (await _client.SendJson(HttpMethod.Post, "/programs", new { name = "P " + Http.Unique(), courses = Array.Empty<object>() }))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await _client.SendJson(HttpMethod.Post, "/programs", new { name = "P " + Http.Unique(), courses = new[] { new { name = "A", fee = 0L } } }))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // PATCH
        var courseId = courses.First(c => c.GetProperty("name").GetString() == "HTML").GetProperty("id").GetGuid();
        var (patch, patched) = await _client.SendJson(HttpMethod.Patch, $"/courses/{courseId}", new { fee = 150L });
        patch.StatusCode.Should().Be(HttpStatusCode.OK);
        patched.GetProperty("currentFee").GetInt64().Should().Be(150);

        (await _client.SendJson(HttpMethod.Patch, $"/courses/{courseId}", new { fee = 0L }))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await _client.SendJson(HttpMethod.Patch, $"/courses/{Guid.NewGuid()}", new { fee = 10L }))
            .Response.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // cache invalidated: list shows the new fee
        var (_, list) = await _client.SendJson(HttpMethod.Get, "/programs");
        var program = list.EnumerateArray().First(p => p.GetProperty("name").GetString() == name);
        program.GetProperty("courses").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "HTML")
            .GetProperty("currentFee").GetInt64().Should().Be(150);
    }
}
