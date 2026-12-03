# Backend automated tests

Run from the repository root with the .NET 10 SDK:

```sh
dotnet test BrightSmileDEntal.slnx --configuration Release
```

The initial xUnit suite contains 21 test cases covering appointment scheduling policy: South African working hours, weekdays, exact half-hour starts, seconds/fractional seconds, UTC requirements, future dates, two-year booking horizon and active appointment statuses. The clock input is explicit in date-boundary tests to avoid timing-dependent results.

These unit tests require no database, credentials or network at runtime. GitHub Actions restores/builds the solution, runs the tests, uploads TRX results and only publishes the application if tests pass.

Remaining coverage: PostgreSQL integration tests for concurrent bookings and rollback, appointment lifecycle and role/ownership authorization, login/password reset and global exception responses. These are not covered by the initial suite.
