# Production release record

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
