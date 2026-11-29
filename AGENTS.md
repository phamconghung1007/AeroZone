# AeroZone — instructions for coding agents

## Scope and sources
AeroZone is a greenfield badminton court management system unless repository inspection proves otherwise. ASP.NET Core MVC/Razor, EF Core, SQL Server, SignalR; Domain/Application/Infrastructure/Web. PRN212 currently requires net8.0; .NET 8 is out of support and is demo-only. Do not silently change target framework or deploy it to commercial production.

Before each task read this file, ROADMAP.md, docs/DECISIONS.md, and relevant sections of docs/SRS.md, docs/SDS.md, docs/DATABASE_DESIGN.md, docs/PROJECT_OVERVIEW.md. SRS defines WHAT, SDS HOW, database design is physical schema target, overview is summary. Proposed v2.1 changes require approval recorded in DECISIONS.md. If conflict, stop affected implementation and report precise requirement IDs; never infer approval. Do not rewrite all docs on every task.

## Workflow
1. Inspect git status, existing code, dependencies and tests. Preserve user changes. Identify current roadmap day and acceptance criteria.
2. For a new module or risky schema/security/payment change, propose a short plan and affected requirements before implementation. Approval required for unresolved business rules, destructive actions and production changes; routine approved tasks may proceed directly.
3. Implement only current scope, small reviewable commits/PR. Never push/merge main unless explicitly requested; use feature branch or existing worktree as appropriate.
4. Run relevant build/tests; add tests for boundaries, failure, authorization and concurrency as applicable. Never claim unrun tests pass. Do not fabricate 213 legacy tests or skip tests to pass CI.
5. Summarize changes, FR/BR/UC IDs, actual commands/results, limitations, migration impacts and next steps. Update roadmap only after acceptance evidence.

## Architecture and quality
- Domain no framework dependencies; Application no EF/ASP.NET; Infrastructure implements contracts; Web composition root, no controller DbContext. Avoid needless repositories/mediator/SPA.
- Use scoped ICurrentUser, IClock/TimeProvider (Vietnam time), Result<T>, async + CancellationToken, DTOs; never trust customer/branch/price/status from client. Explicit service authorization and default-deny policies.
- Use EF Code First migrations, Fluent configs, decimal money, string enum CHECK, no hard deletes of business records. Fresh context per retry, Serializable for booking changes, rowversion and consistent lock order; idempotency with actor/operation/payload hash. Audit inside transaction; notify after commit.
- Bank webhook authentication before storage; fake provider in dev, no real transfers or secrets. Never log secrets/raw PII. Never run tests against production. Never reset DB without explicit approval. Do not create zero-value Payments or record refund before actual settlement.
- Cookie auth + BCrypt per SRS, CSRF for cookie mutations, strict CSP, no untrusted HTML, no alert/confirm; role and ownership checks on every endpoint; mobile-friendly Vietnamese UI.
- Pin SDK and package versions, local tool manifest, lock files. Run `dotnet restore`, `dotnet build`, `dotnet test` as appropriate after foundation exists; SQL concurrency tests need actual SQL Server (Testcontainers locally/CI), not EF InMemory.
- Keep tests traceable to FR/BR/UC and UAT. No broad refactors or extra dependencies without need.

## Project layout (target)
`src/AeroZone.Domain`, `src/AeroZone.Application`, `src/AeroZone.Infrastructure`, `src/AeroZone.Web`; `tests/AeroZone.UnitTests`, `tests/AeroZone.IntegrationTests`, `tests/AeroZone.E2E`; `.github/workflows`, `scripts`, `docs`. Root solution AeroZone.sln. Do not assume these already exist.
