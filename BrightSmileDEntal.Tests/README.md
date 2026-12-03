# Backend automated tests

Run from the repository root with the .NET 10 SDK:

```sh
dotnet test BrightSmileDEntal.slnx --configuration Release --filter 'Category!=Integration'
```

The initial xUnit suite contains 21 test cases covering appointment scheduling policy: South African working hours, weekdays, exact half-hour starts, seconds/fractional seconds, UTC requirements, future dates, two-year booking horizon and active appointment statuses. The clock input is explicit in date-boundary tests to avoid timing-dependent results.

These unit tests require no database, credentials or network at runtime. GitHub Actions restores/builds the solution, runs the tests, uploads TRX results and only publishes the application if tests pass.

Remaining coverage: PostgreSQL integration tests for concurrent bookings and rollback, appointment lifecycle and role/ownership authorization, login/password reset and global exception responses. These are not covered by the initial suite.

## PostgreSQL integration tests

CI starts a disposable PostgreSQL 16 service and runs all tests. The five integration scenarios use the real ASP.NET Core HTTP pipeline, JWT validation, EF Core migrations and independent request scopes. For local execution use a dedicated PostgreSQL database named brightsmile_test on localhost only, and set these PowerShell environment variables (example credentials for an isolated local instance):

```powershell
$env:ConnectionStrings__DefaultConnection = 'Host=127.0.0.1;Database=brightsmile_test;Username=test_runner;Password=ci-only-password'
$env:Jwt__Key = 'test-only-signing-key-not-used-in-any-deployment-123456789'
$env:Jwt__Issuer = 'BrightSmileIntegrationTests'
$env:Jwt__Audience = 'BrightSmileIntegrationTests'
dotnet test BrightSmileDEntal.slnx --configuration Release
```

The test fixture refuses non-loopback or differently named databases. It applies migrations and adds uniquely named synthetic records; local test data is retained. Never point the tests at production. Coverage includes overlapping booking requests, rejected reschedule persistence, role/ownership checks, confirm/cancel/rebook lifecycle, expired and single-use reset tokens plus old/new password login. SMTP delivery and forced mid-transaction failure are not covered. Concurrency tests submit requests together but do not force a particular thread interleaving.

## API error regression tests

Three HTTP integration scenarios verify empty 401/403/404 error metadata, preservation of the bearer challenge and field-level model validation, and safe handling of an unexpected exception with CORS headers. The throwing controller is registered only in a derived test host and is not compiled into the production project. Total test cases: 29 (21 unit and 8 integration).

## Security regression tests

Three additional integration scenarios cover atomic concurrent reset consumption and invalid password boundaries, protection of reserved demo identities, and rate-limit response headers. The dedicated demo fixture requires a clean test database without the reserved patient account and removes its own record. Total: 32 test cases (21 unit, 11 integration). Limits are per peer address per five-minute window, in memory, and reset on process restart. Verify proxy-aware client identification and tune limits before production; do not trust arbitrary forwarding headers.

## Reporting performance tests

Two additional integration cases validate the new appointment-date index after applying migrations and preserve report totals, South African calendar-day boundaries and administrator authorization. Total: 34 cases (21 unit, 13 integration). Query-plan and timing benchmarks with representative data remain outstanding.

## Health probe regression tests

Three integration cases cover anonymous healthy liveness/readiness, database-unavailable readiness returning 503 while liveness remains healthy, and an internal HTTP liveness probe without redirection. Total: 37 cases (21 unit, 16 integration). The failure scenario overrides only the derived host with a loopback unreachable database connection; the shared PostgreSQL container remains intact.
