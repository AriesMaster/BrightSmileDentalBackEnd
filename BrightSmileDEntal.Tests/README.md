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
