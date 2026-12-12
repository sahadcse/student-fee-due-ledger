using System.Globalization;
using System.Net;
using FluentAssertions;
using Ledger.Domain.Services;

namespace Ledger.IntegrationTests;

[Collection("api")]
public class ReportingApiTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<(Guid Id, string Name, string BranchCode)> CreateBranchAsync()
    {
        var name = "RepBr " + Http.Unique();
        var (res, body) = await _client.SendJson(HttpMethod.Post, "/branches", new { name });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (body.GetProperty("id").GetGuid(), name, body.GetProperty("branchCode").GetString()!);
    }

    private async Task<(Guid ProgramId, string ProgramName, Guid CourseId)> CreateProgramAsync(long fee)
    {
        var name = "RepProg " + Http.Unique();
        var (res, body) = await _client.SendJson(HttpMethod.Post, "/programs", new
        {
            name,
            courses = new[] { new { name = "Core", fee } }
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var courseId = body.GetProperty("courses")[0].GetProperty("id").GetGuid();
        return (body.GetProperty("id").GetGuid(), name, courseId);
    }

    private async Task<Guid> EnrollStudentAsync(Guid branchId, Guid programId, Guid courseId, decimal discountPercent = 0m)
    {
        var mobile = "018" + Random.Shared.Next(10_000_000, 99_999_999);
        var (res, body) = await _client.SendJson(HttpMethod.Post, "/students", new
        {
            branchId,
            programId,
            courseIds = new[] { courseId },
            name = "RepStu " + Http.Unique(),
            mobile,
            discountPercent
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return body.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Asia_Dhaka_daily_collection_boundaries_and_validation()
    {
        var (branchId, _, branchCode) = await CreateBranchAsync();
        var (programId, _, courseId) = await CreateProgramAsync(20_000L);
        var studentId = await EnrollStudentAsync(branchId, programId, courseId);

        // Validation checks: unknown branch -> 404, missing/invalid date -> 422
        (await _client.SendJson(HttpMethod.Get, $"/branches/{Guid.NewGuid()}/collections?date=2026-12-11"))
            .Response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.SendJson(HttpMethod.Get, $"/branches/{branchId}/collections"))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await _client.SendJson(HttpMethod.Get, $"/branches/{branchId}/collections?date=12-11-2026"))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 1) 2026-12-10T18:30:00Z == 2026-12-11 00:30:00+06:00 (Dhaka Dec 11, NOT Dec 10)
        var dec11Early = new DateTimeOffset(2026, 12, 10, 18, 30, 0, TimeSpan.Zero);
        // 2) 2026-12-11T17:59:59Z == 2026-12-11 23:59:59+06:00 (Dhaka Dec 11, NOT Dec 12)
        var dec11LastSecond = new DateTimeOffset(2026, 12, 11, 17, 59, 59, TimeSpan.Zero);
        // 3) 2026-12-11T18:30:00Z == 2026-12-12 00:30:00+06:00 (Dhaka Dec 12, NOT Dec 11)
        var dec12Early = new DateTimeOffset(2026, 12, 11, 18, 30, 0, TimeSpan.Zero);

        foreach (var (amt, ts) in new[] { (1_500L, dec11Early), (2_500L, dec11LastSecond), (3_000L, dec12Early) })
        {
            var (payRes, _) = await _client.SendJson(
                HttpMethod.Post,
                $"/students/{studentId}/payments",
                new { branchId, amount = amt, receivedAt = ts });
            payRes.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Dec 10 Dhaka report: 0 payments
        var (r10Res, r10) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchId}/collections?date=2026-12-10");
        r10Res.StatusCode.Should().Be(HttpStatusCode.OK);
        r10.GetProperty("paymentCount").GetInt32().Should().Be(0);
        r10.GetProperty("grossCollection").GetInt64().Should().Be(0L);
        r10.GetProperty("netCollection").GetInt64().Should().Be(0L);

        // Dec 11 Dhaka report: includes 00:30+06:00 and 23:59:59+06:00, excludes Dec 12 00:30+06:00
        var (r11Res, r11) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchId}/collections?date=2026-12-11");
        r11Res.StatusCode.Should().Be(HttpStatusCode.OK);
        r11.GetProperty("branchCode").GetString().Should().Be(branchCode);
        r11.GetProperty("date").GetString().Should().Be("2026-12-11");
        r11.GetProperty("timezone").GetString().Should().Be("Asia/Dhaka");
        r11.GetProperty("paymentCount").GetInt32().Should().Be(2);
        r11.GetProperty("grossCollection").GetInt64().Should().Be(4_000L);
        r11.GetProperty("reversalCount").GetInt32().Should().Be(0);
        r11.GetProperty("totalReversals").GetInt64().Should().Be(0L);
        r11.GetProperty("netCollection").GetInt64().Should().Be(4_000L);

        var dec11Amounts = r11.GetProperty("payments").EnumerateArray()
            .Select(p => p.GetProperty("amount").GetInt64()).ToList();
        dec11Amounts.Should().Equal([1_500L, 2_500L]);

        // Dec 12 Dhaka report: includes 2026-12-11T18:30:00Z (00:30+06:00 Dec 12 Dhaka)
        var (r12Res, r12) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchId}/collections?date=2026-12-12");
        r12Res.StatusCode.Should().Be(HttpStatusCode.OK);
        r12.GetProperty("paymentCount").GetInt32().Should().Be(1);
        r12.GetProperty("grossCollection").GetInt64().Should().Be(3_000L);
        r12.GetProperty("netCollection").GetInt64().Should().Be(3_000L);
        r12.GetProperty("payments")[0].GetProperty("receivedAt").GetString().Should().EndWith("+06:00");
    }

    [Fact]
    public async Task Cross_day_reversal_preserves_historical_report_and_attributes_reversal_to_original_branch()
    {
        var (branchAId, _, _) = await CreateBranchAsync();
        var (branchBId, branchBName, _) = await CreateBranchAsync();
        var (programId, _, courseId) = await CreateProgramAsync(10_000L);
        var studentId = await EnrollStudentAsync(branchAId, programId, courseId);

        // Payment collected on 2026-12-10 in Dhaka at Branch A (5,000 Taka)
        var dec10DhakaNoon = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.FromHours(6));
        var (payRes, payBody) = await _client.SendJson(
            HttpMethod.Post,
            $"/students/{studentId}/payments",
            new { branchId = branchAId, amount = 5_000L, receivedAt = dec10DhakaNoon });
        payRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var paymentId = payBody.GetProperty("id").GetGuid();

        // Check Branch A report for 2026-12-10 BEFORE reversal
        var (_, before10) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchAId}/collections?date=2026-12-10");
        before10.GetProperty("paymentCount").GetInt32().Should().Be(1);
        before10.GetProperty("grossCollection").GetInt64().Should().Be(5_000L);
        before10.GetProperty("reversalCount").GetInt32().Should().Be(0);
        before10.GetProperty("totalReversals").GetInt64().Should().Be(0L);
        before10.GetProperty("netCollection").GetInt64().Should().Be(5_000L);

        // Reverse today from Branch B
        var (revRes, _) = await _client.SendJson(
            HttpMethod.Post,
            $"/payments/{paymentId}/reversal",
            new { reversedByBranchId = branchBId, reason = "Cheque dishonored" });
        revRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Re-fetch Branch A report for 2026-12-10 -> historical accounting numbers MUST remain unchanged!
        var (_, after10) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchAId}/collections?date=2026-12-10");
        after10.GetProperty("paymentCount").GetInt32().Should().Be(1);
        after10.GetProperty("grossCollection").GetInt64().Should().Be(5_000L);
        after10.GetProperty("reversalCount").GetInt32().Should().Be(0);
        after10.GetProperty("totalReversals").GetInt64().Should().Be(0L);
        after10.GetProperty("netCollection").GetInt64().Should().Be(5_000L);

        // Fetch today's Dhaka date report for Branch A -> reversal of 5,000 attributed to Branch A (net -5,000)
        var todayDhaka = DhakaTime.Today(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (_, todayA) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchAId}/collections?date={todayDhaka}");
        todayA.GetProperty("paymentCount").GetInt32().Should().Be(0);
        todayA.GetProperty("grossCollection").GetInt64().Should().Be(0L);
        todayA.GetProperty("reversalCount").GetInt32().Should().Be(1);
        todayA.GetProperty("totalReversals").GetInt64().Should().Be(5_000L);
        todayA.GetProperty("netCollection").GetInt64().Should().Be(-5_000L);

        var revItem = todayA.GetProperty("reversals")[0];
        revItem.GetProperty("paymentId").GetGuid().Should().Be(paymentId);
        revItem.GetProperty("amount").GetInt64().Should().Be(5_000L);
        revItem.GetProperty("reversedByBranchId").GetGuid().Should().Be(branchBId);
        revItem.GetProperty("reversedByBranchName").GetString().Should().Be(branchBName);
        revItem.GetProperty("reason").GetString().Should().Be("Cheque dishonored");

        // Branch B's report today has 0 reversals
        var (_, todayB) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchBId}/collections?date={todayDhaka}");
        todayB.GetProperty("reversalCount").GetInt32().Should().Be(0);
        todayB.GetProperty("totalReversals").GetInt64().Should().Be(0L);
        todayB.GetProperty("netCollection").GetInt64().Should().Be(0L);
    }

    [Fact]
    public async Task Bonus_branch_due_report_groups_by_program_and_counts_cross_branch_payments()
    {
        var (branchAId, branchAName, branchACode) = await CreateBranchAsync();
        var (branchBId, _, _) = await CreateBranchAsync();
        var (prog1Id, prog1Name, course1Id) = await CreateProgramAsync(10_000L);
        var (prog2Id, prog2Name, course2Id) = await CreateProgramAsync(6_000L);

        // Unknown branch -> 404
        (await _client.SendJson(HttpMethod.Get, $"/branches/{Guid.NewGuid()}/due-report"))
            .Response.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Branch A enrollments:
        // Program 1: Student 1 (10% discount -> payable 9,000) + Student 2 (0% -> payable 10,000) => totalPayable = 19,000
        var s1 = await EnrollStudentAsync(branchAId, prog1Id, course1Id, discountPercent: 10m);
        _ = await EnrollStudentAsync(branchAId, prog1Id, course1Id, discountPercent: 0m);
        // Program 2: Student 3 (0% -> payable 6,000)
        var s3 = await EnrollStudentAsync(branchAId, prog2Id, course2Id, discountPercent: 0m);

        // Enroll another student in Branch B (must NOT appear in Branch A's due report)
        _ = await EnrollStudentAsync(branchBId, prog1Id, course1Id);

        // Cross-branch partial payments at Branch B for Branch A's students
        (await _client.SendJson(HttpMethod.Post, $"/students/{s1}/payments", new { branchId = branchBId, amount = 4_000L }))
            .Response.StatusCode.Should().Be(HttpStatusCode.Created);

        // Also record a payment and reverse it to verify reversed payments do not reduce due
        var (_, toRev) = await _client.SendJson(HttpMethod.Post, $"/students/{s1}/payments", new { branchId = branchAId, amount = 1_000L });
        (await _client.SendJson(HttpMethod.Post, $"/payments/{toRev.GetProperty("id").GetGuid()}/reversal", new { reason = "Void" }))
            .Response.StatusCode.Should().Be(HttpStatusCode.OK);

        (await _client.SendJson(HttpMethod.Post, $"/students/{s3}/payments", new { branchId = branchBId, amount = 2_000L }))
            .Response.StatusCode.Should().Be(HttpStatusCode.Created);

        var (res, report) = await _client.SendJson(HttpMethod.Get, $"/branches/{branchAId}/due-report");
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        report.GetProperty("branchId").GetGuid().Should().Be(branchAId);
        report.GetProperty("branchName").GetString().Should().Be(branchAName);
        report.GetProperty("branchCode").GetString().Should().Be(branchACode);
        report.GetProperty("totalStudents").GetInt32().Should().Be(3);
        report.GetProperty("totalPayable").GetInt64().Should().Be(25_000L);
        report.GetProperty("totalPaid").GetInt64().Should().Be(6_000L);
        report.GetProperty("totalDue").GetInt64().Should().Be(19_000L);

        var programs = report.GetProperty("programs").EnumerateArray().ToList();
        programs.Should().HaveCount(2);

        // Ordered by totalDue desc: Program 1 (due 15,000) then Program 2 (due 4,000)
        programs[0].GetProperty("programId").GetGuid().Should().Be(prog1Id);
        programs[0].GetProperty("programName").GetString().Should().Be(prog1Name);
        programs[0].GetProperty("studentCount").GetInt32().Should().Be(2);
        programs[0].GetProperty("totalFee").GetInt64().Should().Be(20_000L);
        programs[0].GetProperty("totalDiscount").GetInt64().Should().Be(1_000L);
        programs[0].GetProperty("totalPayable").GetInt64().Should().Be(19_000L);
        programs[0].GetProperty("totalPaid").GetInt64().Should().Be(4_000L);
        programs[0].GetProperty("totalDue").GetInt64().Should().Be(15_000L);

        programs[1].GetProperty("programId").GetGuid().Should().Be(prog2Id);
        programs[1].GetProperty("programName").GetString().Should().Be(prog2Name);
        programs[1].GetProperty("studentCount").GetInt32().Should().Be(1);
        programs[1].GetProperty("totalFee").GetInt64().Should().Be(6_000L);
        programs[1].GetProperty("totalDiscount").GetInt64().Should().Be(0L);
        programs[1].GetProperty("totalPayable").GetInt64().Should().Be(6_000L);
        programs[1].GetProperty("totalPaid").GetInt64().Should().Be(2_000L);
        programs[1].GetProperty("totalDue").GetInt64().Should().Be(4_000L);
    }
}
