# Release verification plan — 2026-12-03

Status: review branches only. No production changes authorized by this document.

## Verified baseline

- All four draft PRs passed their build/test checks at the previous verification: StockFlow FE #11, BE #11; BrightSmile FE #13, BE #15.
- BrightSmile health-probe commit 9dac4ea: both workflows passed, 37 automated cases, test and build artifacts produced.
- Netlify preview commits matched the frontend review heads: StockFlow 6d4ee02; BrightSmile be97ae59.
- Render current live revisions: StockFlow ecf2df9, BrightSmile a9b220f. Backend previews disabled. StockFlow tracks main and deploys after checks pass; BrightSmile tracks master and deploys on commits.

## Release gates

1. Verify the CI dependency upgrade on the latest BrightSmile backend head, including both artifact uploads and warning annotations.
2. Recheck PR heads and mergeability. Do not merge Dependabot updates together with this release.
3. Configure BrightSmile Render auto-deploy to After CI Checks Pass in its dashboard before merging. Connector cannot change this setting. Do not set a health-check path until the new endpoint is deployed.
4. Verify trusted proxy address handling for authentication rate limits. Do not trust arbitrary forwarded headers. If reliable per-client identification cannot be established, revise the limiter before release.
5. Verify desktop and mobile frontend behavior using isolated test data. Preview builds currently target production API URLs; do not create or modify production records from previews. Verify CORS and direct route refreshes. Do not broadly allow arbitrary Netlify origins.
6. Confirm recoverable backup and correct BrightSmile production database identity. Review EF migration 20261203140000_AddAppointmentDateIndex against the currently applied migration history. Test migration against isolated PostgreSQL first (CI has passed this). Apply only via controlled authorized migration runner; do not run Development seeding in production. This additive index is not required by the old API, so it may be applied ahead of the new backend deployment.
7. Release StockFlow backend, verify health and receipt history, then release StockFlow frontend and verify search, filters, paging, recruiter sign-in. Stop on failures.
8. Release BrightSmile backend only after gates 1–6. Verify deployment revision, startup logs, /health/live and /health/ready, existing public/authorized endpoints, and recruiter sign-in. Then configure /health/ready in Render and verify its status.
9. Release BrightSmile frontend after backend checks. Verify desktop/mobile login, registration, role routing, reporting, page refresh and read-only demo workflows. Confirm deployed commit IDs.
10. Roll back application deployment to previously verified revision on failure. The additive index is backward-compatible; leave it in place unless reviewed removal is necessary. Preserve existing production records and credentials. No automatic destructive database rollback.

## Deferred work

Actual query-plan/timing benchmarks, JWT storage/revocation redesign, full demo data isolation, distributed rate limits, SMTP verification, further read-service extraction and SCSS pruning are outstanding. Distinguish these from the release-blocking checks above.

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
