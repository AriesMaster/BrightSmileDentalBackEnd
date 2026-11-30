# Technical debt register

Initial source audit: 2026-11-30. Priorities are provisional, not incident severity. No runtime defect is established by these observations.

## BD-01 — Appointment controller responsibilities
- Status: Open; confirmed maintainability concern. Priority: High.
- Evidence: [AppointmentsController.cs](../BrightSmileDEntal/Controllers/AppointmentsController.cs), 885 lines; handles authorization, scheduling rules, persistence and response mapping. [AppointmentService.cs](../BrightSmileDEntal/Services/AppointmentService.cs) is an empty class.
- Impact: Changes to scheduling rules are harder to isolate and test.
- Proposed action: Characterize existing behavior with tests, then extract cohesive scheduling operations into a service; retain HTTP concerns in controller. Preserve transaction boundaries, advisory locks and authorization.
- Acceptance: Existing API contracts and role rules unchanged; booking conflict, cancellation and availability regression tests pass; empty placeholder resolved.

## Review backlog (unverified)
Review security, exception handling, test coverage, concurrency and dependency boundaries before assigning additional debt IDs.

## Workflow
Record evidence, priority, owner (unassigned until planned), status, acceptance criteria and resolving PR. Review before implementation; close only after regression verification.
