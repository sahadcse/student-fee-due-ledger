# Student Fee & Due Ledger

Multi-branch training institute financial ledger for student enrollment, immutable course fee snapshots, half-up discount rounding, concurrent payment collection, zero-gap 10-digit branch-identifiable receipting, immutable payment reversals, and `Asia/Dhaka` (`UTC+6`) daily cash reconciliation.

**Tech Stack:** .NET 8 (ASP.NET Core Web API, EF Core 8), PostgreSQL 16 (`citext`, row-level `FOR UPDATE` locking), Redis 7 (`StackExchange.Redis`), React 18 + TypeScript + Vite + Tailwind CSS, Docker Compose.

---

## Quick Start

### Option A — Full Stack via Docker Compose (Recommended)

Boots PostgreSQL 16, Redis 7, the .NET 8 Backend API (auto-applying EF Core migrations on startup via `db.Database.MigrateAsync()`), and the React 18 SPA served via Nginx:

```bash
docker compose up --build -d
```

| Service | Default URL / Port | Notes |
|---|---|---|
| **Frontend UI** | `http://localhost:5173` | React 18 SPA (Nginx + runtime `/env-config.js`) |
| **Backend API** | `http://localhost:8080` | Health: `http://localhost:8080/health`, Swagger: `http://localhost:8080/swagger` (enabled by default; disable via `Swagger__Enabled=false`) |
| **PostgreSQL 16** | `localhost:5432` | Database: `ledger_db` (`postgres` / `postgres`) |
| **Redis 7** | `localhost:6379` | Reference cache, idempotency cache, distributed student locks |

> **Port Conflict Tip:** If another service on your host is already bound to `8080` or `5173`, override `BACKEND_PORT` or `FRONTEND_PORT` without editing any files:
> ```bash
> BACKEND_PORT=18080 docker compose up --build -d
> ```

### Option B — Local Development (Infra in Docker, App on Host)

**Prerequisites:** .NET 8 SDK, Node.js 18+ (`npm`), Docker.

1. **Start PostgreSQL & Redis:**
   ```bash
   docker compose up -d postgres redis
   ```
2. **Run the .NET 8 Backend (`http://localhost:8080`):**
   ```bash
   dotnet run --project backend/src/Ledger.Api
   ```
3. **Run the React 18 Frontend (`http://localhost:5173`):**
   ```bash
   cd frontend
   npm ci
   npm run dev
   ```

---

## Environment Variable Configuration

Every infrastructure connection and service endpoint is configurable via environment variables without code changes:

| Scope | Variable | Default | Purpose |
|---|---|---|---|
| **Backend** | `ConnectionStrings__Postgres` *(or `POSTGRES_CONNECTION_STRING`)* | `Host=localhost;Port=5432;Database=ledger_db;Username=postgres;Password=postgres` | PostgreSQL connection string (`ConnectionStrings__Postgres` takes precedence, falling back to `POSTGRES_CONNECTION_STRING`, then `appsettings.json`). |
| **Backend** | `ConnectionStrings__Redis` *(or `REDIS_CONNECTION_STRING`)* | `localhost:6379,abortConnect=false` | Redis connection string (`abortConnect=false` enforced so API boots cleanly even if Redis is starting). |
| **Backend** | `ASPNETCORE_URLS` | `http://localhost:8080` | Kestrel listen address (`http://+:8080` inside Docker). |
| **Backend** | `Swagger__Enabled` | `true` | Enables `/swagger` UI in both local and Docker runs; set `false` to disable on public ingress. |
| **Frontend** | `VITE_API_BASE_URL` | `http://localhost:8080` | Backend API base URL. Supported **both** at Vite dev/build time (`import.meta.env.VITE_API_BASE_URL`) **and** at Docker container runtime via `/docker-entrypoint.d/40-env-config.sh` writing `/env-config.js` (`window.__LEDGER_CONFIG__`) without rebuilding the image. |
| **Compose** | `BACKEND_PORT` / `FRONTEND_PORT` | `8080` / `5173` | Host port mappings for `docker-compose.yml`. |
| **Load Test** | `BASE_URL` / `CONCURRENCY` | `http://localhost:8080` / `40` | Target backend URL and parallel worker count for `scripts/load-test.mjs`. |

---

## Project Structure

```text
.
├── backend/
│   ├── Ledger.sln
│   ├── Dockerfile
│   ├── src/
│   │   ├── Ledger.Domain/          # Entities, Half-Up FeeCalculator, ReceiptNumberFormatter, DhakaTime, typed exceptions
│   │   ├── Ledger.Application/     # Abstractions: ICacheService, IDistributedLockService, IIdempotencyService
│   │   ├── Ledger.Infrastructure/  # EF Core LedgerDbContext, snake_case + citext configs, migrations, Redis services
│   │   └── Ledger.Api/             # REST controllers, global exception -> { error, code } middleware, DI & auto-migrate
│   └── tests/
│       ├── Ledger.UnitTests/       # 41 domain unit tests (rounding, penny allocation, snapshots, receipts, UTC+6)
│       └── Ledger.IntegrationTests/# 15 live Postgres + Redis concurrency, idempotency, and reporting tests
├── frontend/
│   ├── Dockerfile                  # Multi-stage Node 20 -> Nginx SPA with runtime /env-config.js injection
│   ├── nginx.conf
│   └── src/
│       ├── api/                    # Typed REST client with friendly offline/error translation
│       ├── components/             # Top-level ErrorBoundary & dismissible AlertBanner
│       ├── screens/                # Setup, Enrollment, Student List, Student Ledger, Daily Collection, Branch Due Report
│       └── utils/                  # Asia/Dhaka (UTC+6) formatters, half-up fee preview, UUID idempotency helper
├── scripts/
│   └── load-test.mjs               # Zero-dependency Node.js admission burst & same-student race condition benchmark
├── docker-compose.yml
├── DECISIONS.md
└── AI_USAGE.md
```

---

## API Reference Summary

All error responses return a consistent JSON envelope `{ "error": "Human-readable message", "code": "ERROR_CODE" }` with exact HTTP status semantics (`404` Not Found, `409` Conflict, `422` Unprocessable Entity, `500` Internal Server Error).

| # | Method & Path | Description | Key Rules & Status Codes |
|---|---|---|---|
| 0 | `GET /health` | Liveness check | `200 OK` `{ "status": "ok" }` |
| 1 | `POST /branches` | Create a branch + receipt counter | Auto-assigns 3-digit `branchCode` (`101`..`999`) if omitted; `201`, `409` duplicate, `422` invalid |
| 2 | `GET /branches` | List branches ordered by `branchCode` | `200 OK` (Redis cache-aside `cache:branches`, 10m TTL) |
| 3 | `POST /programs` | Create program with 1+ courses | Validates fees `> 0`, unique course names; `201`, `409`, `422` |
| 4 | `GET /programs` | List programs with current course fees | `200 OK` (Redis cache-aside `cache:programs`, 10m TTL) |
| 5 | `PATCH /courses/{courseId}` | Update a course's current fee | Updates `courses.current_fee` only; existing student snapshots stay untouched (`200`, `404`, `422`) |
| 6 | `POST /students` | Enroll student in 1+ program courses | Snapshots course fees, half-up discount + penny allocation; optional `Idempotency-Key` (`201`, `404`, `422`) |
| 7 | `GET /students?search=` | List/search students by name or mobile | Case-insensitive partial match, computes live `totalPaid` & `due` (`200`) |
| 8 | `GET /students/{studentId}` | Full student account ledger | Immutable course snapshots, `totalPaid`, `due`, and payments/reversals audit history (`200`, `404`) |
| 9 | `POST /students/{studentId}/payments` | Collect payment at any branch | Rejects overpayment (`422`) & future `receivedAt` (`422`); issues contiguous 10-digit receipt; `Idempotency-Key` supported (`201`, `404`, `409`, `422`) |
| 10 | `POST /payments/{paymentId}/reversal` | Reverse a payment once with reason | Single reversal per payment (`409` on repeat), mandatory reason (`422`), restores student due, preserves receipt (`200`, `404`, `409`, `422`) |
| 11 | `GET /branches/{branchId}/collections?date=YYYY-MM-DD` | Daily collection report (`Asia/Dhaka`) | `00:00:00`–`23:59:59` (`+06:00`); reversals deduct on `reversedAt` day at original payment branch (`200`, `404`, `422`) |
| 12 | `GET /branches/{branchId}/due-report` | **Bonus:** Branch due grouped by program | Aggregates enrolled students' payable, cross-branch paid, and due per program (`200`, `404`) |

---

## Running Automated Tests (56 Tests)

Ensure PostgreSQL and Redis are running (integration tests use an isolated `ledger_test` database and Redis DB `1` so development data in `ledger_db` is untouched):

```bash
docker compose up -d postgres redis
dotnet test backend/Ledger.sln -warnaserror
```

- **41 Unit Tests (`Ledger.UnitTests`):** Half-up `.5` rounding (`87.5 -> 88`, `88.5 -> 89` avoiding Banker's rounding), `> 2` decimal rejection, multi-course penny allocation (`103 + 103 @ 15% -> 31 discount, 175 payable`), snapshot isolation on `Course.UpdateFee`, 10-digit receipt bounds, and `Asia/Dhaka` UTC day-range boundaries.
- **15 Integration Tests (`Ledger.IntegrationTests`):** 50-parallel-cashier overpayment guard (`4 x 201`, `46 x 422`), 20 parallel valid + 10 parallel invalid payments verifying contiguous `0000001..0000020` receipts with zero gaps, simultaneous payment + reversal deadlock safety, 10-way concurrent duplicate `Idempotency-Key` enrollment replay, payment/reversal idempotency replay, `Asia/Dhaka` midnight cutoffs, historical daily report immutability on cross-day/cross-branch reversals, and branch program-wise due aggregation.

---

## Bonus Load & Concurrency Benchmark

With the stack running (`docker compose up -d`), run the zero-dependency Node.js v18+ load test:

```bash
node scripts/load-test.mjs
# Or against a custom backend port:
BASE_URL=http://localhost:8080 node scripts/load-test.mjs
```

### Verified Benchmark Results (Docker Compose Stack — PostgreSQL 16 + Redis 7 + .NET 8 Kestrel)

| Scenario | Requests | Concurrency | 2xx OK | 422/409 Rejected | 5xx Errors | Wall Time | Throughput (RPS) | p50 (ms) | p95 (ms) | p99 (ms) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **A1. Student Enrollment Warmup** | 120 | 30 | 120 | 0 | 0 | 848 ms | 141.6 req/s | 124.3 | 531.1 | 547.3 |
| **A2. Multi-Cashier Branch Payment Burst** | 300 | 40 | 300 | 0 | 0 | 2414 ms | 124.3 req/s | 198.4 | 943.8 | 1183.7 |
| **B. Same-Student Overpayment Attack** | 60 | 60 | 5 | 55 (55×422, 0×409) | 0 | 620 ms | 96.8 req/s | 327.1 | 577.7 | 618.4 |

#### Financial & Receipt Integrity Checks
- **Zero-Gap 10-Digit Receipts**: `1010000001` → `1010000305` strictly contiguous across **305** accepted payments and **55** rejected concurrent attempts (**0 gaps, 0 duplicates**).
- **Zero Overpayment Guarantee**: 60 simultaneous `2,000` BDT requests against `10,000` BDT payable resulted in `totalPaid = 10,000` BDT and `due = 0` BDT.
