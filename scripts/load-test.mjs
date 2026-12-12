#!/usr/bin/env node
/**
 * Spec 1.6 Bonus #2 — Zero-Dependency Admission-Season Load & Concurrency Benchmark
 * Usage:
 *   node scripts/load-test.mjs
 *   BASE_URL=http://localhost:8080 node scripts/load-test.mjs
 */

import assert from 'node:assert/strict';
import { performance } from 'node:perf_hooks';

const BASE_URL = (process.env.BASE_URL || 'http://localhost:8080').replace(/\/+$/, '');
const ADMISSION_CONCURRENCY = Number(process.env.CONCURRENCY || 40);
const runId = Math.random().toString(36).slice(2, 8).toUpperCase();

async function httpJson(method, path, body) {
  const t0 = performance.now();
  const res = await fetch(`${BASE_URL}${path}`, {
    method,
    headers: body ? { 'Content-Type': 'application/json', Accept: 'application/json' } : { Accept: 'application/json' },
    body: body ? JSON.stringify(body) : undefined,
  });
  const text = await res.text();
  const latencyMs = performance.now() - t0;
  let json = null;
  if (text) {
    try {
      json = JSON.parse(text);
    } catch {
      json = { raw: text };
    }
  }
  return { status: res.status, body: json, latencyMs };
}

async function runPool(items, concurrency, workerFn) {
  const results = new Array(items.length);
  let cursor = 0;

  async function worker() {
    while (true) {
      const idx = cursor++;
      if (idx >= items.length) break;
      results[idx] = await workerFn(items[idx], idx);
    }
  }

  const workers = Array.from(
    { length: Math.min(concurrency, items.length) },
    () => worker()
  );
  await Promise.all(workers);
  return results;
}

function percentile(sortedValues, p) {
  if (sortedValues.length === 0) return 0;
  const idx = Math.min(
    sortedValues.length - 1,
    Math.max(0, Math.ceil((p / 100) * sortedValues.length) - 1)
  );
  return sortedValues[idx];
}

function summarizeLatencies(latenciesMs, totalWallMs) {
  const sorted = [...latenciesMs].sort((a, b) => a - b);
  const rps = (latenciesMs.length / (totalWallMs / 1000)).toFixed(1);
  return {
    count: latenciesMs.length,
    wallMs: totalWallMs.toFixed(0),
    rps,
    p50: percentile(sorted, 50).toFixed(1),
    p95: percentile(sorted, 95).toFixed(1),
    p99: percentile(sorted, 99).toFixed(1),
    max: sorted[sorted.length - 1].toFixed(1),
  };
}

async function main() {
  console.log(`\n🚀 Student Fee & Due Ledger — Load & Concurrency Benchmark`);
  console.log(`   Target Backend : ${BASE_URL}`);
  console.log(`   Run ID         : ${runId}\n`);

  // 0. Health check
  const health = await httpJson('GET', '/health');
  assert.equal(
    health.status,
    200,
    `Expected GET /health -> 200 OK, got ${health.status}`
  );

  // Setup dedicated branch & program for deterministic receipt sequence verification (1..305)
  const branchRes = await httpJson('POST', '/branches', {
    name: `LoadTest Branch ${runId}`,
  });
  assert.equal(branchRes.status, 201, `Branch creation failed: ${JSON.stringify(branchRes.body)}`);
  const branch = branchRes.body;

  const progRes = await httpJson('POST', '/programs', {
    name: `LoadTest Program ${runId}`,
    courses: [
      { name: 'Physics', fee: 5000 },
      { name: 'Mathematics', fee: 5000 },
    ],
  });
  assert.equal(progRes.status, 201, `Program creation failed: ${JSON.stringify(progRes.body)}`);
  const program = progRes.body;
  const courseIds = program.courses.map((c) => c.id);

  // =========================================================================
  // SCENARIO A: High-Throughput Admission Burst (120 enrollments + 300 payments)
  // =========================================================================
  console.log(`▶ Scenario A: Enrolling 120 students (payable 10,000 BDT each)...`);
  const studentIndexes = Array.from({ length: 120 }, (_, i) => i);
  const enrollStart = performance.now();
  const enrolledResponses = await runPool(studentIndexes, 30, async (i) => {
    const mobile = `017${String(10000000 + i).padStart(8, '0')}`;
    const r = await httpJson('POST', '/students', {
      branchId: branch.id,
      programId: program.id,
      courseIds,
      name: `Admission Student ${runId}-${i + 1}`,
      mobile,
      discountPercent: 0,
    });
    assert.equal(r.status, 201, `Enrollment #${i} failed with ${r.status}`);
    return r;
  });
  const enrollWallMs = performance.now() - enrollStart;
  const enrollStats = summarizeLatencies(
    enrolledResponses.map((r) => r.latencyMs),
    enrollWallMs
  );
  const studentIds = enrolledResponses.map((r) => r.body.id);

  // Build 300 valid payments interleaved across the 120 students against the SAME branch:
  // Pass 1: students 0..119 (120 x 2,500), Pass 2: students 0..119 (120 x 2,500), Pass 3: students 0..59 (60 x 2,500)
  const paymentJobs = [
    ...studentIds,
    ...studentIds,
    ...studentIds.slice(0, 60),
  ];
  assert.equal(paymentJobs.length, 300);

  console.log(
    `▶ Scenario A: Firing 300 concurrent payments (concurrency=${ADMISSION_CONCURRENCY}) on Branch ${branch.branchCode}...`
  );
  const burstStart = performance.now();
  const burstResults = await runPool(
    paymentJobs,
    ADMISSION_CONCURRENCY,
    async (studentId) =>
      httpJson('POST', `/students/${studentId}/payments`, {
        branchId: branch.id,
        amount: 2500,
      })
  );
  const burstWallMs = performance.now() - burstStart;

  const status5xxA = burstResults.filter((r) => r.status >= 500).length;
  const createdA = burstResults.filter((r) => r.status === 201);

  assert.equal(status5xxA, 0, `Scenario A encountered ${status5xxA} HTTP 5xx errors!`);
  assert.equal(
    createdA.length,
    300,
    `Expected all 300 payments to return 201 Created, got ${createdA.length}`
  );

  // Verify 10-digit format and strict contiguous sequence 1..300 with ZERO gaps and ZERO duplicates
  const receiptsA = createdA.map((r) => r.body.receiptNumber);
  const uniqueReceiptsA = new Set(receiptsA);
  assert.equal(uniqueReceiptsA.size, 300, 'Duplicate receipt numbers detected in Scenario A!');

  const sequencesA = receiptsA
    .map((rcpt) => {
      assert.match(rcpt, /^\d{10}$/, `Invalid receipt length/digits: ${rcpt}`);
      assert.ok(
        rcpt.startsWith(branch.branchCode),
        `Receipt ${rcpt} does not start with branch code ${branch.branchCode}`
      );
      return Number(rcpt.slice(3));
    })
    .sort((a, b) => a - b);

  assert.equal(sequencesA[0], 1, `Expected first sequence 1, got ${sequencesA[0]}`);
  assert.equal(sequencesA[299], 300, `Expected last sequence 300, got ${sequencesA[299]}`);
  for (let i = 0; i < 300; i++) {
    assert.equal(
      sequencesA[i],
      i + 1,
      `Receipt gap detected at index ${i}: expected ${i + 1}, got ${sequencesA[i]}`
    );
  }

  const burstStats = summarizeLatencies(
    burstResults.map((r) => r.latencyMs),
    burstWallMs
  );

  // =========================================================================
  // SCENARIO B: Same-Student Race Condition Stress (60 simultaneous 2,000 BDT payments vs 10,000 due)
  // =========================================================================
  console.log(
    `▶ Scenario B: Blasting 60 simultaneous 2,000 BDT payments against 1 student (due = 10,000 BDT)...`
  );
  const raceEnroll = await httpJson('POST', '/students', {
    branchId: branch.id,
    programId: program.id,
    courseIds,
    name: `Race Target Student ${runId}`,
    mobile: '01899999999',
    discountPercent: 0,
  });
  assert.equal(raceEnroll.status, 201);
  const raceStudentId = raceEnroll.body.id;

  const raceStart = performance.now();
  const raceResults = await Promise.all(
    Array.from({ length: 60 }, () =>
      httpJson('POST', `/students/${raceStudentId}/payments`, {
        branchId: branch.id,
        amount: 2000,
      })
    )
  );
  const raceWallMs = performance.now() - raceStart;

  const status5xxB = raceResults.filter((r) => r.status >= 500).length;
  const createdB = raceResults.filter((r) => r.status === 201);
  const rejected422B = raceResults.filter((r) => r.status === 422);
  const rejected409B = raceResults.filter((r) => r.status === 409);

  assert.equal(status5xxB, 0, `Scenario B encountered ${status5xxB} HTTP 5xx errors!`);
  assert.equal(
    createdB.length,
    5,
    `Expected exactly 5 payments of 2,000 BDT to succeed, got ${createdB.length}`
  );
  assert.equal(
    rejected422B.length + rejected409B.length,
    55,
    `Expected 55 rejected payments (422/409), got 422=${rejected422B.length}, 409=${rejected409B.length}`
  );

  // Verify ledger balance: totalPaid === 10000, due === 0
  const ledgerRes = await httpJson('GET', `/students/${raceStudentId}`);
  assert.equal(ledgerRes.status, 200);
  assert.equal(ledgerRes.body.totalPayable, 10000);
  assert.equal(ledgerRes.body.totalPaid, 10000, 'Overpayment or underpayment detected!');
  assert.equal(ledgerRes.body.due, 0, 'Final student due must be 0!');

  // Verify the 5 successful receipts continue contiguously 301..305 with ZERO skipped receipts from the 55 rejections!
  const sequencesB = createdB
    .map((r) => Number(r.body.receiptNumber.slice(3)))
    .sort((a, b) => a - b);
  assert.deepEqual(
    sequencesB,
    [301, 302, 303, 304, 305],
    `Expected contiguous sequences [301..305] despite 55 failed attempts, got ${JSON.stringify(sequencesB)}`
  );

  const raceStats = summarizeLatencies(
    raceResults.map((r) => r.latencyMs),
    raceWallMs
  );

  // =========================================================================
  // PRINT MARKDOWN SUMMARY REPORT
  // =========================================================================
  console.log(`\n✅ ALL INVARIANTS & CONCURRENCY ASSERTIONS PASSED!\n`);
  console.log(`### Benchmark Results (${BASE_URL})\n`);
  console.log(
    `| Scenario | Requests | Concurrency | 2xx OK | 422/409 Rejected | 5xx Errors | Wall Time | Throughput (RPS) | p50 (ms) | p95 (ms) | p99 (ms) |`
  );
  console.log(
    `|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|`
  );
  console.log(
    `| **A1. Student Enrollment Warmup** | ${enrollStats.count} | 30 | ${enrollStats.count} | 0 | 0 | ${enrollStats.wallMs} ms | ${enrollStats.rps} req/s | ${enrollStats.p50} | ${enrollStats.p95} | ${enrollStats.p99} |`
  );
  console.log(
    `| **A2. Multi-Cashier Branch Payment Burst** | ${burstStats.count} | ${ADMISSION_CONCURRENCY} | ${createdA.length} | 0 | 0 | ${burstStats.wallMs} ms | ${burstStats.rps} req/s | ${burstStats.p50} | ${burstStats.p95} | ${burstStats.p99} |`
  );
  console.log(
    `| **B. Same-Student Overpayment Attack** | ${raceStats.count} | 60 | ${createdB.length} | ${rejected422B.length + rejected409B.length} (${rejected422B.length}×422, ${rejected409B.length}×409) | 0 | ${raceStats.wallMs} ms | ${raceStats.rps} req/s | ${raceStats.p50} | ${raceStats.p95} | ${raceStats.p99} |`
  );
  console.log(`\n#### Financial & Receipt Integrity Checks`);
  console.log(
    `- **Zero-Gap 10-Digit Receipts**: \`${branch.branchCode}0000001\` → \`${branch.branchCode}0000305\` strictly contiguous across **305** accepted payments and **55** rejected concurrent attempts (**0 gaps, 0 duplicates**).`
  );
  console.log(
    `- **Zero Overpayment Guarantee**: 60 simultaneous \`2,000\` BDT requests against \`10,000\` BDT payable resulted in \`totalPaid = 10,000\` BDT and \`due = 0\` BDT.`
  );
}

main().catch((err) => {
  console.error('\n❌ Load test failed:', err);
  process.exit(1);
});
