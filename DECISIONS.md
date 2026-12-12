# Architectural & Financial Design Decisions

This document records our end-to-end engineering approach, target reliability metrics, how specification ambiguities were resolved, the trade-offs behind each financial invariant, how Redis is bounded, and what we would evolve for a nationwide production rollout.

---

## 0. Engineering Approach, Design Metrics & A-to-Z Execution Plan

- **Requirement Triage & Ambiguity Mapping:** Before writing application code, we separated explicit ledger rules from 16+ unstated operational edge cases—including multi-course discount rounding drift, transactional vs. sequence-based receipt numbering under rollback, cross-day and cross-branch reversal attribution, Redis outage degradation, shared guardian/alumni mobile numbers, `100%` scholarship (`0` payable) enrollments, and runtime container API URL injection.
- **Engineering Metrics & Quality Gates:**
  - **`0` Taka Rounding or Sum Drift:** `MidpointRounding.AwayFromZero` on total discount plus remainder penny allocation so course-level snapshots always sum to exact contract totals.
  - **`0` Overpayments Under Contention:** Verified across 50–60 simultaneous same-student payment attempts (`totalPaid <= totalPayable` invariant).
  - **`0` Receipt Gaps or Duplicates:** Contiguous 10-digit per-branch receipts verified across 305 concurrent accepted payments mixed with 55 rejected attempts.
  - **`0` Deadlocks:** Strict topological lock acquisition (`Redis lock:student:{id}` -> `PostgreSQL students FOR UPDATE` -> `PostgreSQL branch_receipt_counters FOR UPDATE`).
  - **`>= 100 req/s` Single-Branch Burst Throughput:** Benchmarked at **`124.3 req/s`** (`0` HTTP 5xx) against the Dockerized PostgreSQL 16 + Redis 7 + .NET 8 stack.
  - **`100%` Timezone Independence & Zero-Warning Builds:** Fixed `Asia/Dhaka` (`UTC+6`) boundaries regardless of server/browser locale, enforced with `dotnet test -warnaserror` (`56/56` passing) and `tsc -b`.
- **Risk-First Progressive Delivery:** Pure domain model & boundary unit proofs -> PostgreSQL schema (`citext`, check constraints, filtered unique indexes) & fail-open Redis adapters -> Setup & immutable-snapshot Enrollment APIs -> Concurrent Payments/Reversals & contention tests -> `Asia/Dhaka` Collection & Program Due reports -> React 18 responsive UI with synchronous `useRef` + `Idempotency-Key` guards -> Multi-stage Docker Compose with runtime `/env-config.js` -> Zero-dependency load benchmark -> Forensic audit & cold-start hardening.

---

## 1. 10-Digit Branch-Identifiable Zero-Gap Receipt Numbers

- **Chosen Format:** `{BranchCode: 3 digits}{Sequence: 7 digits}` (e.g., branch `101`, sequence `1` -> `1010000001`).
  - Supports `999` branches (`001`–`999`, auto-assigned from `101` upward when omitted at branch creation, serialized via `pg_advisory_xact_lock`) and `9,999,999` (~10 million) receipts per branch while visually identifying the collecting branch in the leading 3 digits.
- **Why NOT PostgreSQL `SEQUENCE` or Redis `INCR`:**
  - Database sequences (`nextval`) and Redis atomic counters advance **outside** PostgreSQL transaction rollback semantics. Whenever a payment fails validation after incrementing, hits a serialization error, or rolls back on network drop, that sequence value is permanently burned—creating audit gaps (`1010000001`, `1010000003`).
- **Chosen Mechanism & Trade-off:**
  - Each branch owns a row in `branch_receipt_counters(branch_id, last_sequence)` created atomically in the same transaction as the branch.
  - During `POST /students/{studentId}/payments`, `SELECT * FROM branch_receipt_counters WHERE branch_id = @branchId FOR UPDATE` is executed **only as the final step** after student locking, branch validation, and uncached due verification have all succeeded.
  - **Trade-off:** Serializes receipt assignment per branch for the final ~1–2 ms of commit time (benchmarked at **~124.3 payments/sec per single branch** in Docker), trading infinite non-transactional sequence parallelism for strict **100% zero-gap, zero-duplicate financial audit compliance**.

---

## 2. Half-Up `.5` Rounding & Multi-Course Penny Allocation

- **Integer Money Representation:** All monetary amounts are whole BDT Taka stored as 64-bit integers (`long` in C# / `bigint` in PostgreSQL), eliminating binary floating-point inaccuracy.
- **Half-Up Rounding (`MidpointRounding.AwayFromZero`):**
  - .NET's default `Math.Round(decimal)` uses Banker's rounding (`ToEven`), which rounds `88.5` down to `88`.
  - `FeeCalculator` enforces `Math.Round(totalFee * discountPercent / 100m, 0, MidpointRounding.AwayFromZero)` so exact `.5` values always round up (`87.5 -> 88`, `88.5 -> 89`), and rejects `discountPercent` outside `[0, 100]` or with more than 2 decimal places (`422`).
- **Ambiguity Resolved — Course-Wise Breakdown vs. Total Discount:**
  - When a student enrolls in multiple courses, displaying course-wise `(fee, discount, payable)` in the UI can drift by 1+ Taka from the total discount if each course is rounded independently. For example, two `103` BDT courses at `15%` yield `103 * 15% = 15.45 -> 15` each (`15 + 15 = 30`), whereas `206 * 15% = 30.9 -> 31`.
  - **Resolution:** Total discount (`31`) is treated as the authoritative contract figure. Each course receives its proportionally rounded discount, and any remainder `delta = totalDiscount - Sum(courseDiscounts)` is allocated across trailing courses (clamped within `[0, courseFee]`). This guarantees `Sum(allocatedDiscount) == totalDiscount`, `Sum(payableSnapshot) == totalPayable`, and `payableSnapshot == feeSnapshot - allocatedDiscount` for every row.

---

## 3. Immutable Enrollment Snapshots & Append-Only Payment Ledger

- **Enrollment Snapshots:** `student_courses` records `course_name_snapshot`, `fee_snapshot`, `allocated_discount`, and `payable_snapshot` at enrollment time, while `students` stores `total_fee`, `total_discount`, and `total_payable`. `PATCH /courses/{courseId}` updates `courses.current_fee` exclusively and never touches `students` or `student_courses`.
- **Append-Only Payments & Single Reversals:** `payments` rows have no update or delete endpoints. Corrections are modeled exclusively as an immutable `payment_reversals` record with a `UNIQUE (payment_id)` constraint at both domain and PostgreSQL levels (`409 Conflict` on any repeat reversal attempt). Reversed receipts remain permanently bound to the original payment and are never reused.

---

## 4. Multi-Instance Concurrency Control & Deadlock Elimination

- **Two-Tier Locking Strategy:**
  1. **Tier 1 — Redis Fast Distributed Lock (`lock:student:{studentId}`):** Acquired via `SET key token NX PX 15000` with token-verified Lua release and jittered spin-wait (up to 8s before returning `409 Conflict`). Coalesces cross-instance traffic bursts before hitting PostgreSQL connection pools.
  2. **Tier 2 — PostgreSQL `SELECT ... FOR UPDATE` Row Lock:** Ultimate ACID source of truth inside an explicit database transaction (`BeginTransactionAsync`).
- **Deterministic Lock Hierarchy (Zero Deadlocks):**
  - Simultaneous payment and reversal operations on the same student could deadlock if they acquired locks in opposite orders.
  - Every student financial mutation locks in strict topological order:
    `Redis lock:student:{studentId}` -> `PostgreSQL students(id) FOR UPDATE` -> *(uncached active payments `SUM` check)* -> `PostgreSQL branch_receipt_counters(branch_id) FOR UPDATE` (payments only).
  - Because no transaction ever locks `branch_receipt_counters` before `students` or locks multiple students simultaneously, circular lock waits (AB-BA deadlocks) cannot occur.

---

## 5. Redis Responsibilities & Fail-Open Resilience

- **What Redis Stores:**
  1. **Reference Read Cache (`cache:branches`, `cache:programs`, 10m TTL):** Speeds up high-frequency UI dropdown/catalog reads, explicitly invalidated on `POST /branches`, `POST /programs`, and `PATCH /courses/{id}`.
  2. **Scoped Idempotency Cache (`idemp:{scope}:{key}`, 24h TTL):** Replays `POST /students`, `POST /students/{id}/payments`, and `POST /payments/{id}/reversal` responses on rapid double-submits or network retries.
  3. **Distributed Student Coordination Locks (`lock:student:{id}`):** Coordinates multi-instance bursts per student.
- **What Redis NEVER Stores:** Student `totalPaid` or `due` balances are **never** trusted from cache during payment validation; due is always computed directly inside the PostgreSQL `students FOR UPDATE` transaction (`SELECT COALESCE(SUM(amount), 0) FROM payments LEFT JOIN payment_reversals ...`).
- **Fail-Open Availability:** `IConnectionMultiplexer` is configured with `AbortOnConnectFail = false`, and all three Redis services catch `RedisException` / `TimeoutException`, log warnings, and fail open—falling back seamlessly to PostgreSQL `SELECT ... FOR UPDATE` row locks and filtered unique indexes (`ux_payments_idempotency_key`, `ux_payment_reversals_idempotency_key`, `ux_payment_reversals_payment_id`, `ux_payments_receipt_number`).

---

## 6. `Asia/Dhaka` (`UTC+6`) Accounting & Historical Report Immutability

- **Index-Friendly Timezone Range Queries:** All timestamps are persisted in PostgreSQL as UTC `timestamptz`. Because Bangladesh (`Asia/Dhaka`) observes a fixed `+06:00` offset year-round with no DST, `DhakaTime.GetUtcDayRange(DateOnly)` deterministically maps any Dhaka calendar date (e.g., `2026-12-12`) to `[2026-12-11T18:00:00Z, 2026-12-12T18:00:00Z)`. Querying `received_at >= @startUtc AND received_at < @endExclusiveUtc` uses composite B-tree indexes (`ix_payments_branch_id_received_at`, `ix_payment_reversals_reversed_at`) directly without wrapping columns in `AT TIME ZONE`.
- **Cross-Day & Cross-Branch Reversal Reconciliation:**
  - `grossCollection` on day $D$ at Branch $A$ includes all payments received at Branch $A$ during day $D$ in Dhaka time—even if a payment is reversed days later.
  - Reversals are deducted (`totalReversals`) on the Dhaka date of `reversed_at` and attributed to the **original payment's branch** (`payment.BranchId`), regardless of which branch initiated the reversal (`reversedByBranchId`).
  - Consequently, historical daily cash reports never mutate retroactively, and a day with prior-day reversals exceeding new collections legitimately reports a negative `netCollection`.
- **Backdated vs. Future `receivedAt`:** Future `receivedAt` (`> UtcNow + 5s` clock-skew tolerance) is rejected with `422`. Past `receivedAt` timestamps are permitted so cashiers can record offline physical receipts on their actual collection date and historical reporting can be verified without artificial clock manipulation.

---

## 7. Additional Practical Ambiguities Resolved

- **Enrollment Branch & Cross-Branch Due Attribution:** Every student is enrolled under the currently selected Active Branch (`enrolledBranchId`). Payments may be collected at any branch; `GET /branches/{branchId}/due-report` groups students enrolled in `branchId` by program while crediting valid (non-reversed) payments made by those students across **all** branches.
- **Case-Insensitive Uniqueness:** Branch names, program names, and `(program_id, name)` course names use PostgreSQL `citext` unique indexes (`409 Conflict`).
- **Defense-in-Depth UI Double-Click Protection:** Mutation forms combine a synchronous `useRef<boolean>` lock (blocking sub-5ms double clicks before React state re-renders), disabled button state, and a sticky `Idempotency-Key` header rotated only upon success or input modification.
- **Browser-Timezone Independence & Runtime API URL:** All frontend timestamps format explicitly with `timeZone: 'Asia/Dhaka'`, `datetime-local` payment inputs append `+06:00` directly, and `VITE_API_BASE_URL` works both at Vite build/dev time and at Docker container startup via `/env-config.js`.
- **Repeat Mobile Enrollments & 100% Discount (`0` Payable) Edge Cases:**
  - `students.mobile` is non-uniquely indexed (`ix_students_mobile`) for fast lookup rather than constrained `UNIQUE`, because siblings frequently share a guardian's mobile number and returning alumni legitimately enroll across multiple batch programs (the domain explicitly models alumni/previous-batch discounts).
  - `100%` scholarship enrollments (`discountPercent = 100` -> `totalPayable = 0`, `due = 0`) are supported end-to-end; any payment attempt against `0` due deterministically rejects with `422 Unprocessable Entity` and disables the UI payment collection form.

---

## 8. Pragmatic Vertical-Slice Controllers + Rich Domain Model (SOLID Trade-Off)

- All financial and domain invariants (`FeeCalculator`, `ReceiptNumberFormatter`, `DhakaTime`, `Student.Enroll`, `Course.UpdateFee`, `Payment.Create`, `Payment.Reverse`, `BranchReceiptCounter.Next`) are strictly encapsulated inside a zero-dependency `Ledger.Domain` assembly.
- `Ledger.Application` intentionally exposes only cross-cutting infrastructure ports (`ICacheService`, `IDistributedLockService`, `IIdempotencyService`), while API controllers orchestrate `LedgerDbContext` directly per endpoint slice rather than wrapping EF Core (`DbContext` is already a Unit-of-Work + Repository) in pass-through `IRepository<T>` abstractions or MediatR handler indirection.
- **Why:** In a concurrency-critical financial ledger, keeping explicit PostgreSQL transaction boundaries, deterministic `SELECT ... FOR UPDATE` row-lock ordering, `pg_advisory_xact_lock`, and `.AsNoTracking()` SQL scalar projections directly visible inside each vertical endpoint slice eliminates leaky abstraction bugs and makes lock ordering 100% auditable, while remaining straightforward to extract into dedicated command/query handlers if orchestration complexity grows.

---

## 9. What We Would Change for Large-Scale Production

1. **Authentication, RBAC & Maker-Checker Controls:** Add OIDC/JWT authentication binding cashiers to authorized branches, require supervisor dual-control approval for cross-day reversals, and record `created_by_user_id` / `approved_by_user_id` on every ledger entry.
2. **Keyset / Cursor Pagination:** Add cursor pagination and date-range filters on `GET /students`, student payment histories, and daily collection line items once datasets grow beyond tens of thousands of rows.
3. **Read Replicas & Partitioning:** Route read-heavy reporting endpoints (`collections`, `due-report`) to PostgreSQL read replicas and range-partition `payments` by `received_at` month at multi-million-row scale.
4. **Observability & Disaster Recovery:** Export OpenTelemetry traces and Prometheus histograms (branch counter lock wait time, Redis hit/miss/fallback counters), structured JSON logs with correlation IDs, and automated PostgreSQL continuous WAL archiving (PITR).
5. **Production Deployment Hardening:** Startup `db.Database.MigrateAsync()` uses a bounded transient-fault retry loop for single-command `docker compose up` evaluation ergonomics; in a multi-replica production cluster, schema migrations would execute in an isolated CI/CD pre-deploy job before rolling pods, and `/swagger` would be disabled (`Swagger__Enabled=false`) on public ingress.
