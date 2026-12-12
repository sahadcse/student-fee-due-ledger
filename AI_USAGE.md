# AI Usage Disclosure

## Tools Used & Division of Work

AI coding assistants (Claude and Gemini CLI) were used as pair-programming accelerators under human architectural direction and review:

- **Human Direction & Verification:** Defined the Clean Architecture boundaries, PostgreSQL `FOR UPDATE` lock hierarchy, zero-gap receipt counter design, half-up + penny-allocation rules, `Asia/Dhaka` UTC range math, and concurrency test scenarios; reviewed every generated migration, query, and UI workflow against financial edge cases.
- **AI-Assisted Implementation:** Accelerated boilerplate and scaffolding across EF Core entity configurations (`snake_case` + `citext` + check constraints), ASP.NET Core controller DTO wiring, React 18 + TypeScript + Tailwind screens, xUnit unit/integration test suites, Docker multi-stage configs, and the zero-dependency `scripts/load-test.mjs` benchmark script.

---

## Mistakes Proposed or Made by AI & How They Were Caught and Fixed

### 1. Default .NET Banker's Rounding (`ToEven`) & 1-Taka Multi-Course Drift
- **What Happened:** Standard C# `Math.Round(decimal)` defaults to `MidpointRounding.ToEven` (rounding `88.5` to `88` instead of `89`). In addition, computing course-wise discounts independently without reconciling the rounding remainder produces a 1-Taka mismatch between the sum of course discounts and the student's total discount (e.g., two `103` BDT courses at `15%`: `15 + 15 = 30` vs. `206 * 15% = 30.9 -> 31`).
- **How Caught & Fixed:** Caught during domain formula design before building endpoints. Enforced `MidpointRounding.AwayFromZero` in `FeeCalculator` along with remainder (`delta`) penny allocation across selected courses, and locked the behavior down with explicit boundary unit tests (`87.5 -> 88`, `88.5 -> 89`, and `103 + 103 @ 15%`) in `FeeCalculatorTests.cs`.

### 2. Receipt Number Gaps from Non-Transactional Sequences or Early Counter Locking
- **What Happened:** Common AI patterns generate receipt numbers via PostgreSQL `SEQUENCE` (`nextval`) or Redis `INCR`, or increment a counter before validating student due. Whenever a concurrent request fails with `422` (overpayment) or rolls back, non-transactional counters leave permanent sequence gaps.
- **How Caught & Fixed:** Replaced sequence generation with a transactional `branch_receipt_counters` table locked via `SELECT ... FOR UPDATE` **strictly as the final step** after locking the `students` row and verifying `amount <= currentDue`. Verified via `PaymentConcurrencyTests` (firing 20 valid + 10 invalid payments concurrently on one branch and asserting contiguous `0000001..0000020` receipts with zero gaps).

### 3. Over-Restrictive Backdated `receivedAt` Validation Breaking Historical Reporting
- **What Happened:** An initial validation draft considered rejecting `receivedAt < student.EnrolledAt`. While seemingly defensive, doing so prevents cashiers from entering delayed offline payment slips on a newly created student record and blocks testing historical `Asia/Dhaka` daily collection reports and cross-day reversals.
- **How Caught & Fixed:** Caught while cross-checking daily collection report scenarios. Restricted timestamp validation strictly to rejecting future timestamps (`receivedAt > UtcNow + 5s` clock-skew tolerance) while allowing past dates, and verified cross-day reversal immutability in `ReportingApiTests.cs`.

### 4. Build-Time-Only `VITE_API_BASE_URL` Baking in Dockerized Vite Builds
- **What Happened:** Standard Vite builds inline `import.meta.env.VITE_API_BASE_URL` into static JavaScript bundles at `npm run build` time, causing `docker run -e VITE_API_BASE_URL=...` runtime overrides to be ignored unless the image is rebuilt.
- **How Caught & Fixed:** Added an Nginx container startup hook (`/docker-entrypoint.d/40-env-config.sh`, CRLF-sanitized for Windows checkouts) that generates `/usr/share/nginx/html/env-config.js` (`window.__LEDGER_CONFIG__`) on container start, paired with a fallback chain (`window.__LEDGER_CONFIG__?.VITE_API_BASE_URL || import.meta.env.VITE_API_BASE_URL || 'http://localhost:8080'`) in `frontend/src/api/client.ts`.
