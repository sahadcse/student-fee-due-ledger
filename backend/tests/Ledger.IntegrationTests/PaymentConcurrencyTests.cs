using System.Net;
using System.Text.Json;
using FluentAssertions;

namespace Ledger.IntegrationTests;

[Collection("api")]
public class PaymentConcurrencyTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<(Guid Id, string BranchCode)> CreateBranchAsync()
    {
        var (res, body) = await _client.SendJson(HttpMethod.Post, "/branches", new { name = "PayBr " + Http.Unique() });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("branchCode").GetString()!);
    }

    private async Task<(Guid ProgramId, Guid CourseId)> CreateProgramAsync(long fee)
    {
        var (res, body) = await _client.SendJson(HttpMethod.Post, "/programs", new
        {
            name = "PayProg " + Http.Unique(),
            courses = new[] { new { name = "Core", fee } }
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var courseId = body.GetProperty("courses")[0].GetProperty("id").GetGuid();
        return (body.GetProperty("id").GetGuid(), courseId);
    }

    private async Task<Guid> EnrollStudentAsync(Guid branchId, Guid programId, Guid courseId)
    {
        var mobile = "017" + Random.Shared.Next(10_000_000, 99_999_999);
        var (res, body) = await _client.SendJson(HttpMethod.Post, "/students", new
        {
            branchId,
            programId,
            courseIds = new[] { courseId },
            name = "Student " + Http.Unique(),
            mobile,
            discountPercent = 0m
        });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return body.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Fifty_parallel_cashiers_never_overpay_student()
    {
        var (branchId, _) = await CreateBranchAsync();
        var (programId, courseId) = await CreateProgramAsync(10_000L);
        var studentId = await EnrollStudentAsync(branchId, programId, courseId);

        using var barrier = new SemaphoreSlim(0, 50);
        var tasks = Enumerable.Range(0, 50).Select(async _ =>
        {
            await barrier.WaitAsync();
            return await _client.SendJson(
                HttpMethod.Post,
                $"/students/{studentId}/payments",
                new { branchId, amount = 2_500L });
        }).ToArray();

        barrier.Release(50);
        var results = await Task.WhenAll(tasks);

        var succeeded = results.Where(r => r.Response.StatusCode == HttpStatusCode.Created).ToList();
        var rejected = results.Where(r => r.Response.StatusCode == HttpStatusCode.UnprocessableEntity).ToList();

        succeeded.Should().HaveCount(4);
        rejected.Should().HaveCount(46);

        succeeded.Sum(r => r.Body.GetProperty("amount").GetInt64()).Should().Be(10_000L);
        succeeded.Select(r => r.Body.GetProperty("remainingDue").GetInt64())
            .Should().BeEquivalentTo([7_500L, 5_000L, 2_500L, 0L]);

        var (ledgerRes, ledger) = await _client.SendJson(HttpMethod.Get, $"/students/{studentId}");
        ledgerRes.StatusCode.Should().Be(HttpStatusCode.OK);
        ledger.GetProperty("totalPayable").GetInt64().Should().Be(10_000L);
        ledger.GetProperty("totalPaid").GetInt64().Should().Be(10_000L);
        ledger.GetProperty("due").GetInt64().Should().Be(0L);
        ledger.GetProperty("payments").GetArrayLength().Should().Be(4);
    }

    [Fact]
    public async Task Zero_gap_sequential_10_digit_receipts_under_parallel_valid_and_invalid_payments()
    {
        var (branchId, branchCode) = await CreateBranchAsync();
        var (programId, courseId) = await CreateProgramAsync(1_000L);

        var validStudents = new List<Guid>(20);
        for (var i = 0; i < 20; i++)
            validStudents.Add(await EnrollStudentAsync(branchId, programId, courseId));

        var extraStudent = await EnrollStudentAsync(branchId, programId, courseId);

        using var barrier = new SemaphoreSlim(0, 30);

        // 20 valid concurrent payments on the same branch
        var validTasks = validStudents.Select(async sid =>
        {
            await barrier.WaitAsync();
            return await _client.SendJson(
                HttpMethod.Post,
                $"/students/{sid}/payments",
                new { branchId, amount = 600L });
        });

        // 10 invalid concurrent payments on the same branch (4 overpayments, 3 non-positive, 3 future receivedAt)
        var invalidPayloads = new object[]
        {
            new { branchId, amount = 5_000L },
            new { branchId, amount = 1_001L },
            new { branchId, amount = 2_000L },
            new { branchId, amount = 9_999L },
            new { branchId, amount = 0L },
            new { branchId, amount = -1L },
            new { branchId, amount = -500L },
            new { branchId, amount = 100L, receivedAt = DateTimeOffset.UtcNow.AddHours(1) },
            new { branchId, amount = 100L, receivedAt = DateTimeOffset.UtcNow.AddDays(1) },
            new { branchId, amount = 100L, receivedAt = DateTimeOffset.UtcNow.AddMinutes(5) }
        };

        var invalidTasks = invalidPayloads.Select(async payload =>
        {
            await barrier.WaitAsync();
            return await _client.SendJson(
                HttpMethod.Post,
                $"/students/{extraStudent}/payments",
                payload);
        });

        var allTasks = validTasks.Concat(invalidTasks).ToArray();
        barrier.Release(30);
        var results = await Task.WhenAll(allTasks);

        var validResults = results[..20];
        var invalidResults = results[20..];

        invalidResults.Should().AllSatisfy(r =>
            r.Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity));

        validResults.Should().AllSatisfy(r =>
            r.Response.StatusCode.Should().Be(HttpStatusCode.Created));

        var receipts = validResults
            .Select(r => r.Body.GetProperty("receiptNumber").GetString()!)
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToList();

        receipts.Should().AllSatisfy(r =>
        {
            r.Should().HaveLength(10);
            r.Should().StartWith(branchCode);
        });

        var expectedReceipts = Enumerable.Range(1, 20)
            .Select(seq => $"{branchCode}{seq:D7}")
            .ToList();

        receipts.Should().Equal(expectedReceipts);
    }

    [Fact]
    public async Task Reversal_rules_receipt_preservation_cross_branch_and_idempotency()
    {
        var (branchAId, _) = await CreateBranchAsync();
        var (branchBId, branchBCode) = await CreateBranchAsync();
        var (programId, courseId) = await CreateProgramAsync(1_000L);
        var studentId = await EnrollStudentAsync(branchAId, programId, courseId);

        // 1. Cross-branch payment at Branch B with Idempotency-Key and backdated receivedAt (for daily report support)
        var payIdemKey = "pay-idem-" + Http.Unique();
        var payHeaders = new Dictionary<string, string> { ["Idempotency-Key"] = payIdemKey };
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        var payPayload = new { branchId = branchBId, amount = 600L, receivedAt = yesterday };

        var (payRes1, payBody1) = await _client.SendJson(HttpMethod.Post, $"/students/{studentId}/payments", payPayload, payHeaders);
        var (payRes2, payBody2) = await _client.SendJson(HttpMethod.Post, $"/students/{studentId}/payments", payPayload, payHeaders);

        payRes1.StatusCode.Should().Be(HttpStatusCode.Created);
        payRes2.StatusCode.Should().Be(HttpStatusCode.Created);

        var paymentId = payBody1.GetProperty("id").GetGuid();
        payBody2.GetProperty("id").GetGuid().Should().Be(paymentId);
        payBody1.GetProperty("receiptNumber").GetString().Should().Be($"{branchBCode}0000001");
        payBody1.GetProperty("remainingDue").GetInt64().Should().Be(400L);

        // 2. Reversal validation & 404 checks
        (await _client.SendJson(HttpMethod.Post, $"/payments/{paymentId}/reversal", new { reason = "   " }))
            .Response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await _client.SendJson(HttpMethod.Post, $"/payments/{Guid.NewGuid()}/reversal", new { reason = "Not found" }))
            .Response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.SendJson(HttpMethod.Post, $"/payments/{paymentId}/reversal", new { reversedByBranchId = Guid.NewGuid(), reason = "Bad branch" }))
            .Response.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 3. Cross-branch reversal by Branch A with Idempotency-Key
        var revIdemKey = "rev-idem-" + Http.Unique();
        var revHeaders = new Dictionary<string, string> { ["Idempotency-Key"] = revIdemKey };
        var revPayload = new { reversedByBranchId = branchAId, reason = "Duplicate entry by cashier" };

        var (revRes1, revBody1) = await _client.SendJson(HttpMethod.Post, $"/payments/{paymentId}/reversal", revPayload, revHeaders);
        revRes1.StatusCode.Should().Be(HttpStatusCode.OK);
        revBody1.GetProperty("paymentId").GetGuid().Should().Be(paymentId);
        revBody1.GetProperty("receiptNumber").GetString().Should().Be($"{branchBCode}0000001");
        revBody1.GetProperty("originalBranchId").GetGuid().Should().Be(branchBId);
        revBody1.GetProperty("reversedByBranchId").GetGuid().Should().Be(branchAId);
        revBody1.GetProperty("updatedStudentDue").GetInt64().Should().Be(1_000L);

        // Same Idempotency-Key replays 200 OK
        var (revReplay, revReplayBody) = await _client.SendJson(HttpMethod.Post, $"/payments/{paymentId}/reversal", revPayload, revHeaders);
        revReplay.StatusCode.Should().Be(HttpStatusCode.OK);
        revReplayBody.GetProperty("id").GetGuid().Should().Be(revBody1.GetProperty("id").GetGuid());

        // Second reversal without Idempotency-Key or with different Idempotency-Key MUST return 409 Conflict
        (await _client.SendJson(HttpMethod.Post, $"/payments/{paymentId}/reversal", new { reason = "Second try" }))
            .Response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await _client.SendJson(
                HttpMethod.Post,
                $"/payments/{paymentId}/reversal",
                new { reason = "Different key" },
                new Dictionary<string, string> { ["Idempotency-Key"] = "rev-other-" + Http.Unique() }))
            .Response.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 4. Next payment on Branch B gets sequence N+1 (0000002), never reusing reversed receipt 0000001
        var (nextPayRes, nextPayBody) = await _client.SendJson(
            HttpMethod.Post,
            $"/students/{studentId}/payments",
            new { branchId = branchBId, amount = 750L });
        nextPayRes.StatusCode.Should().Be(HttpStatusCode.Created);
        nextPayBody.GetProperty("receiptNumber").GetString().Should().Be($"{branchBCode}0000002");
        nextPayBody.GetProperty("remainingDue").GetInt64().Should().Be(250L);

        // 5. Minimal reversal payload { reason } (falls back to original payment branch)
        var secondPaymentId = nextPayBody.GetProperty("id").GetGuid();
        var (minRevRes, minRevBody) = await _client.SendJson(
            HttpMethod.Post,
            $"/payments/{secondPaymentId}/reversal",
            new { reason = "Minimal payload test" });
        minRevRes.StatusCode.Should().Be(HttpStatusCode.OK);
        minRevBody.GetProperty("reversedByBranchId").GetGuid().Should().Be(branchBId);
        minRevBody.GetProperty("updatedStudentDue").GetInt64().Should().Be(1_000L);

        // 6. Verify student ledger reflects full audit history and restored due
        var (_, ledger) = await _client.SendJson(HttpMethod.Get, $"/students/{studentId}");
        ledger.GetProperty("totalPaid").GetInt64().Should().Be(0L);
        ledger.GetProperty("due").GetInt64().Should().Be(1_000L);
        var payments = ledger.GetProperty("payments").EnumerateArray().ToList();
        payments.Should().HaveCount(2);
        payments.Should().AllSatisfy(p =>
        {
            p.GetProperty("isReversed").GetBoolean().Should().BeTrue();
            p.GetProperty("reversal").ValueKind.Should().Be(JsonValueKind.Object);
        });
    }

    [Fact]
    public async Task Concurrent_reversal_and_payments_on_same_student_never_deadlock_or_overpay()
    {
        var (branchId, _) = await CreateBranchAsync();
        var (programId, courseId) = await CreateProgramAsync(2_000L);
        var studentId = await EnrollStudentAsync(branchId, programId, courseId);

        var (initRes, initBody) = await _client.SendJson(
            HttpMethod.Post,
            $"/students/{studentId}/payments",
            new { branchId, amount = 2_000L });
        initRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var initialPaymentId = initBody.GetProperty("id").GetGuid();

        using var barrier = new SemaphoreSlim(0, 11);

        var revTask = Task.Run(async () =>
        {
            await barrier.WaitAsync();
            return await _client.SendJson(
                HttpMethod.Post,
                $"/payments/{initialPaymentId}/reversal",
                new { branchId, reason = "Concurrent reversal" });
        });

        var payTasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            await barrier.WaitAsync();
            return await _client.SendJson(
                HttpMethod.Post,
                $"/students/{studentId}/payments",
                new { branchId, amount = 1_000L });
        });

        var allTasks = payTasks.Append(revTask).ToArray();
        barrier.Release(11);
        var results = await Task.WhenAll(allTasks);

        results.Should().AllSatisfy(r =>
            ((int)r.Response.StatusCode).Should().BeLessThan(500));

        var (_, ledger) = await _client.SendJson(HttpMethod.Get, $"/students/{studentId}");
        var totalPaid = ledger.GetProperty("totalPaid").GetInt64();
        var due = ledger.GetProperty("due").GetInt64();

        totalPaid.Should().BeInRange(0L, 2_000L);
        (totalPaid + due).Should().Be(2_000L);
    }
}
