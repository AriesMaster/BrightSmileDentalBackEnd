# BrightSmile technical debt review — 2026-12-03

Targeted static review: backend master a9b220f7970ba57a56b38bc8b60730a598c8570f, frontend main 4e09cd376716f2946d4750a0ae87cb23d5a5f6df. Not a full security audit. No production changes.

| ID | Priority | Evidence | Remediation / acceptance |
|---|---|---|---|
| BS-01 | High | AppointmentsController.cs is 885 lines; scheduling rules, EF queries, authorization, mapping and HTTP concerns coexist; AppointmentService.cs is empty | Extract pure scheduling policy first (implemented in this branch). Then move booking operations into an application service while preserving transaction and authorization boundaries. Add unit tests for date/time, booking conflicts, status transitions. |
| BS-02 | High | Frontend auth.service.ts stores JWT in localStorage (lines 207–238) | Evaluate in-memory access token + secure HttpOnly refresh cookie, CSP and CSRF controls; define session lifetime/revocation; test login, reload, expiry and logout. Storage is a risk under XSS, not evidence of exploitation. |
| BS-03 | High | Program.cs configures JWT but does not configure ASP.NET rate limiting or global ProblemDetails/exception middleware | Add rate limits for login/register/password reset, safe error responses and structured logging; verify reverse proxy configuration and external limits before deploying. |
| BS-04 | High | Public recruiter demo roles; real patient/dentist operations must not share real data with anonymous demo users | Verify deployment contains synthetic data only; test demo mutation permissions, abuse controls and isolation. Open verification. |
| BS-05 | Medium | Frontend tree contains tracked node_modules at repository root; empty core/services/user.service.ts | Remove tracked generated dependencies in a separate hygiene PR and confirm .gitignore + clean npm ci. Remove unused placeholders only after checking references. |
| BS-06 | Medium | Frontend login/register/dashboard each have large SCSS files; auth.service.ts 545 lines | Audit exact duplicated rules before extracting shared styles, split token/session logic when tests exist. Visual regression checks required. |
| BS-07 | High | No backend test project observed in repository tree | Add test project and CI coverage for authorization, password resets, concurrency and appointment workflow. Confirm CI actually runs tests, not only build. |
| BS-08 | Medium | AuthController has local catch/response blocks; Program.cs lacks centralized error middleware | Standardize error payloads without exposing internal exception text; test 400/401/403/409/500 and frontend messages. |
| BS-09 | Medium | Services/ProfileService.cs, ServiceService.cs, UserService.cs and AppointmentService.cs are tiny placeholders | Remove or implement deliberately; do not introduce repositories/services solely for architectural appearance. |

Strengths: JWT issuer/audience/signature/lifetime validation; development-only seeding; BCrypt password handling and hashed expiring reset tokens; EF email unique index; appointment transactions and PostgreSQL advisory locking; frontend interceptor only sends bearer to configured API and avoids old 401 clearing a newer session. Preserve these.

Merge gates: backend build, appointment workflow tests (including concurrency and authorization), public demo smoke tests. Pure policy extraction preserves existing rules; no build or tests executed locally for this review. Frontend findings remain open.

## Test foundation (second commit)

BS-07 partially addressed: added an xUnit project to the solution and a mandatory CI test step with TRX artifact. Initial 21 test cases cover pure appointment scheduling rules. BS-01 date/time policy now has regression coverage pending CI. Booking conflicts, authorization, password reset and PostgreSQL integration tests remain open. See BrightSmileDEntal.Tests/README.md.

## Integration test foundation (third commit)

Added five PostgreSQL-backed HTTP integration scenarios and a disposable PostgreSQL 16 service to CI. Coverage: concurrent booking outcome, rejected reschedule state preservation, role and ownership enforcement, status/cancellation/rebooking, and password reset expiry/replay/login. Tests use synthetic data and refuse non-loopback or non-test databases. CI verification pending. SMTP delivery, forced failure after partial writes, and broader endpoint coverage remain open. BS-07 remains partially addressed until these are validated.

## Appointment mutation service (fourth commit)

BS-01 partially remediated: booking, rescheduling, status updates and cancellation now run in the scoped AppointmentService, with explicit actor identity and ownership checks. A typed operation result is mapped to existing HTTP status codes and response shapes by the controller. Shared appointment query/DTO mapping moved to AppointmentReadModel. All four transaction boundaries, advisory locks, conflict checks and save/commit operations retained. Read endpoints and availability orchestration remain in controller for a later focused refactor. Existing 26-case test suite is the regression gate; no local execution. Prior integration PR CI succeeded before this change.

## Centralized request error handling (fifth commit)

BS-08 partially remediated. Registered an IExceptionHandler, API status-code pages and a ProblemDetails metadata filter. Unexpected failures and bodyless API errors receive status/code/message/traceId; model validation retains errors and adds metadata without overriding field messages. Existing explicit business errors remain unchanged, including unique-constraint conflicts. Removed duplicated generic persistence exception catches in AuthController and DentistsController; unexpected failures now use the shared handler and generic safe wording. The recoverable email delivery catch remains. Three new HTTP regression scenarios cover 401/403/404, validation, and a test-only thrown exception with CORS. Prior service-refactor CI succeeded; new CI pending. Full explicit business error envelope migration remains open.

## Initial security hardening (sixth commit)

BS-03 partially remediated: fixed-window limits per peer for login (20), register (10), forgot-password (5) and reset-password (10) per five minutes; 429 JSON and Retry-After when available. API security headers and auth no-store added. BS-04 partially remediated: reserved shared demo identities cannot issue or consume public password reset tokens. Reset validates minimum 8 characters and BCrypt's 72 UTF-8 byte limit and atomically consumes a token via conditional EF update. Added three HTTP integration cases; previous error-handling CI passed, new CI pending. Deployment behind Render/Netlify may aggregate clients under a proxy address; trusted forwarding and tuning are explicit merge gates. Limits are process-local, not distributed. Existing JWTs are not revoked on reset; localStorage/CSP, broader password-policy alignment, account-level throttling, full demo data isolation and SMTP verification remain open. No production configuration changed.

## Reporting query review (seventh commit)

ReportsController already performs a bounded date-range query using AsNoTracking and a projection; no N+1 pattern was found there. Removed unused appointment ID projection and added an EF Core migration/index on AppointmentDate, which supports the existing UTC range predicate. Two regression tests verify the migration index and SAST date boundaries, totals, monetary values and administrator authorization. No production migration has been applied. Index benefit is expected for selective ranges but requires representative EXPLAIN ANALYZE verification; broad ranges may still use sequential scans. Report grouping remains in memory and should be moved to database aggregation only if profiling warrants it. Prior security CI passed; new CI pending. Production migration application and operational rollback plan remain release gates.

## Repository hygiene (eighth commit)

Removed three empty, unreferenced service placeholders (ProfileService, ServiceService, UserService); AppointmentService remains implemented. Corrected obsolete reset-token storage comment in User.cs. BS-09 addressed for these placeholders; substantive service decomposition remains tracked under BS-01. BS-05 frontend generated files addressed in frontend draft PR #13, pending CI and Netlify preview. No production changes.

## Deployment hardening (ninth commit)

Added ASP.NET Core liveness/readiness health endpoints and three PostgreSQL HTTP regression cases. Liveness has no DB dependency, readiness checks database connectivity with cooperative timeout and returns generic status. Documented deployment settings and safe ordering for the manual CI gate, production index migration and readiness path. Render settings remain unchanged because connector does not expose these service updates. Backend previews remain disabled; browser/API smoke tests, rate-limit proxy behavior and production migration remain release gates. New CI pending.

## CI runtime maintenance (tenth commit)

Health-probe commit passed both CI workflows (37 cases). Updated setup-dotnet v4 to v5 and both upload-artifact v4 steps to v6, which run on Node 24. Kept .NET SDK selection, PostgreSQL container, test and publish commands, artifact paths and retention unchanged. New CI and warning verification pending. Added a release verification plan with migration, proxy, browser and rollback gates. No production changes.

## Shared-ingress rate limit release decision

Render ingress may present proxy rather than client IP. No trusted ingress ranges or verified sanitization contract were established for this service. Do not enable unrestricted forwarded-header trust. Use an intentional shared fixed-window budget per auth endpoint and process: login 60, registration 20, forgot-password 10, reset-password 20 per minute; no queue. This is an availability/security compromise for the single-instance demo, not a per-client or per-account brute-force defense. Legitimate requests share capacity, and an attacker can still exhaust it until the next window; monitor 429s and replace with verified proxy-aware plus account-level/distributed throttling when appropriate. A shortened window reduces the duration of shared lockouts but does not eliminate them. Integration regression verifies that changing untrusted X-Forwarded-For values does not bypass the shared forgot-password limit. No production settings changed. CI and authenticated smoke testing pending.

## Production engineering release — 3 December 2026

Both reviewed applications are deployed. Backend and frontend post-merge CI passed; the backend pre-merge suite reported 37 passing tests (zero failures/skips). Public homepage, mobile login/registration, direct route navigation and services API checks passed. Actual browser smoke tests successfully signed in, loaded role-specific dashboard data and signed out for Admin, Dentist and Patient using public demo accounts.

- [Backend PR #15](https://github.com/AriesMaster/BrightSmileDentalBackEnd/pull/15) · [CI](https://github.com/AriesMaster/BrightSmileDentalBackEnd/actions/runs/47130837935).
- [Frontend PR #13](https://github.com/AriesMaster/BrightSmileDentalFrontEnd/pull/13) · [CI](https://github.com/AriesMaster/BrightSmileDentalFrontEnd/actions/runs/47132260192).
- Extracted appointment policy and service; centralized ProblemDetails errors; atomic password reset consumption and reserved demo identity protection.
- Added PostgreSQL-backed integration tests and appointment date index. Production index and matching EF migration history verified; no fresh backup was taken for this additive migration.
- Render deploys after CI passes, with /health/ready configured. Liveness and readiness returned HTTP 200; readiness initially returned 503 then recovered.
- Frontend: removed redundant tracked root dependencies (7,644 files), consolidated authentication SCSS and fixed Netlify SPA fallback.

Remaining: production mutation and cross-role negative testing, trusted-proxy/account-level throttling (current limits are intentionally shared), JWT storage/revocation, preview CORS, SMTP verification and intermittent readiness/Kerberos library investigation. Public demo business records were not deliberately changed during smoke testing.

[Live application](https://brightsmiledentalfrontend.netlify.app/) · [Case study](https://thabo.netlify.app/brightsmile.html) · [Release verification](https://github.com/AriesMaster/BrightSmileDentalBackEnd/blob/master/docs/RELEASE-VERIFICATION.md) · [Technical debt](https://github.com/AriesMaster/BrightSmileDentalBackEnd/blob/master/docs/technical-debt-review-2026-12-03.md)
