# AeroZone — instructions for coding agents (v2.3)

## Scope and sources
AeroZone is a greenfield badminton court management system unless repository inspection proves otherwise. ASP.NET Core MVC/Razor, EF Core, SQL Server, SignalR; Domain/Application/Infrastructure/Web. PRN212 currently requires net8.0; .NET 8 is out of support and is demo-only. Do not silently change target framework or deploy it to commercial production.

Before each task read this file, ROADMAP.md, docs/DECISIONS.md and the relevant sections of docs/SRS.md, docs/SDS.md, docs/DATABASE_DESIGN.md and docs/PROJECT_OVERVIEW.md. SRS defines requirements, SDS defines design and DATABASE_DESIGN v2.3 is the physical contract for exactly 19 tables. DECISIONS R1–R7, D-17a/D-17b and D-20–D-22 are normative. The owner approved D-20–D-22 on 2026-11-30 in the AZ-003.5 request. Verify approval and reconcile the seven documents before schema changes. Stop the affected work and report precise requirement IDs when the rules conflict.

## Workflow
1. Inspect git status, existing code, dependencies and tests. Preserve user changes. Identify current roadmap day and acceptance criteria.
2. For a new module or risky schema/security/payment change, propose a short plan and affected requirements before implementation. Approval required for unresolved business rules, destructive actions and production changes; routine approved tasks may proceed directly.
3. Implement only current scope, small reviewable commits. Solo workflow: use existing worktree/feature branch, review and tests, commit and fast-forward main only with explicit owner request; never force push, no mandatory PR. Check original main clean and synchronized before merge.
4. Run relevant build/tests; add tests for boundaries, failure, authorization and concurrency as applicable. Never claim unrun tests pass. Do not fabricate 213 legacy tests or skip tests to pass CI.
5. Summarize changes, FR/BR/UC IDs, actual commands/results, limitations, migration impacts and next steps. Update roadmap only after acceptance evidence.

## Architecture and quality
- Domain no framework dependencies; Application no EF/ASP.NET; Infrastructure implements contracts. D-17a permits the official Data Protection EF package and necessary persistence dependencies in Infrastructure only for its single AppDbContext and the official key entity. MVC, HttpContext, authentication handlers, authorization middleware and other Web-specific implementations stay out of Infrastructure. Web is the composition root; controllers do not use DbContext. Avoid needless repositories/mediator/SPA.
- Use scoped ICurrentUser, IClock/TimeProvider (Vietnam time), Result<T>, async + CancellationToken, DTOs; never trust customer/branch/price/status from client. Explicit service authorization and default-deny policies.
- Use EF Code First migrations, Fluent configs, decimal money, string enum CHECK, no hard deletes of business records. Fresh context per retry, Serializable for booking changes, rowversion, transaction sp_getapplock and lock order in DATABASE_DESIGN §5; scoped actor/operation/key/payload hash receipt in AuditLogs. Audit inside transaction; notify after commit.
- Bank webhook authentication before storage; fake provider in dev, no real transfers or secrets. Never log secrets/raw PII. Never run tests against production or existing Windows SQL Server; dev Docker SQL uses 14330 after port check. Never reset DB without explicit approval. Do not create zero-value Payments or record refund before actual settlement.
- Cookie auth + BCrypt per SRS, CSRF for cookie mutations, strict CSP, no untrusted HTML, no alert/confirm; role and ownership checks on every endpoint; mobile-friendly Vietnamese UI.
- Apply D-20–D-22 at the roadmap milestones. Operations accounts use username/password. Customer login also supports verified email/phone and Google subject. Require both proofs for account linking, at least one verified contact and a usable sign-in method for registered customers. OTP is scoped, HMAC-protected, rate-limited and consumed atomically. Keep fake OTP providers to Development/tests. Keep contact snapshots on bookings and commit a verified booking phone update, OTP consumption and SecurityStamp with the booking.
- Pin SDK and package versions, local tool manifest, lock files. Run `dotnet restore`, `dotnet build`, `dotnet test` as appropriate after foundation exists; SQL concurrency tests need actual SQL Server (Testcontainers locally/CI), not EF InMemory.
- Keep tests traceable to FR/BR/UC and UAT. No broad refactors or extra dependencies without need.

## Project layout (target)
`src/AeroZone.Domain`, `src/AeroZone.Application`, `src/AeroZone.Infrastructure`, `src/AeroZone.Web`; `tests/AeroZone.UnitTests`, `tests/AeroZone.IntegrationTests`, `tests/AeroZone.E2E`; `.github/workflows`, `scripts`, `docs`. Root solution AeroZone.sln. AZ-003 was accepted at 499a1bc. AZ-003.5 covers only the v2.3 documents, 19-table EF mapping and offline checks. AZ-004 starts InitialCreate/seed after review. Preserve both bigint identity keys, D-17a and D-17b. Runtime database-backed key persistence belongs to a later approved milestone.
