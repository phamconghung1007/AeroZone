# AeroZone — 30-day implementation roadmap v2.2.1

Proposed target, not a promise: original SDS estimated 51–59 person-days for 2–4 people, +/-30%. 30 days with Codex is an aggressive RC/demo goal; a solo developer may need more. Days are work packages, not calendar dates. Do not move forward with a failing gate. Baseline changes require approval in docs/DECISIONS.md. AZ-002 complete per Codex report: commit 1913568 main, Release 0 warnings/errors, 33 tests pass; Owner approval of v2.2 and amendments D-17a/D-17b for v2.2.1 is recorded on 2026-11-30 in DECISIONS.md.

AZ-003 passed locked restore, Release build with 0 warnings and 0 errors, and NuGet vulnerability scanning. All 66 tests passed (5 unit and 61 integration, including relational metadata and MVC smoke tests). EF generated DDL offline for 17 tables, 203 columns and 32 foreign keys. SQL Server execution and constraint enforcement tests are deferred to AZ-004/AZ-005.

| Day / Issue | Work package | Requirements / acceptance gate |
|---|---|---|
| 01 AZ-001 **Completed 2026-11-30** | Create private GitHub repo, clone, commit docs, open Codex local, review decisions and environment | Docs present, approved scope recorded, git clean; no features |
| 02 AZ-002 | Solution 4 layers + 3 test projects, SDK/package pinning, DI, Result, IClock, ICurrentUser | Build, architecture tests; C-01/02 |
| 02.5 AZ-002.5 **Completed 2026-11-30** | Finalize 19 decisions and reconcile SRS/SDS/schema; docs-only update | Owner adoption, doc diff review, 7 docs synced; no code changes; prerequisite for AZ-003 (not an extra numbered day) |
| 03 AZ-003 **Completed 2026-11-30** | Entities, enums, EF Core 8.0.30, Fluent mapping, design-time context | DB §7 and DC-01..11 verified offline, including D-17a/D-17b, MVC smoke and design-time DDL. SQL Server tests deferred to AZ-004/AZ-005. |
| 04 AZ-004 | Initial migration, SQL Docker localhost:14330, seed/verify CLI foundation | SQL migration clean, seed twice no duplicates, 3x6/11 accounts; FR-SYS-04 |
| 05 AZ-005 | CI, Docker Compose, health, dev setup, test DB | clean clone restore/build/test; FR-SYS-05; tag v0.1.0 |
| 06 AZ-006 | Login/logout, BCrypt, cookies, role landing | FR-AUTH-01/02/05/12 pass |
| 07 AZ-007 | Register, password change, lockout, security stamp, RBAC | FR-AUTH-03/04/06/08, IDOR/CSRF tests |
| 08 AZ-008 | Branch, court, user admin CRUD and scope | FR-BC/USR, cross-branch denial, audit |
| 09 AZ-009 | Tier, customers, settings | FR-TIER/SET/CUS, uniqueness, validation |
| 10 AZ-010 | Price rule sets, coverage editor, audit | FR-PRC, BR-10, atomic replace; v0.2.0 |
| 11 AZ-011 | Pure time, overlap/gap, pricing rules | BR-01..05/07..11 boundary tests before booking UI |
| 12 AZ-012 | Availability/Create booking, code sequence, snapshot | FR-BKG, FR-POR-01; pricing example SRS 6.3 |
| 13 AZ-013 | Serializable retry, booking idempotency, customer pending limit | BR-06 real SQL, 50/1000 same-slot tests and multi-court limit |
| 14 AZ-014 | Schedule API and 36-slot CSS grid | FR-SCH, role filter, keyboard and tablet |
| 15 AZ-015 | Counter booking form, preview, offcanvas, customer quick add | UC-12 end-to-end; v0.3.0 |
| 16 AZ-016 | State machine, deposit, check-in, rowversion | BR-12, FR-LIF, matrix including reschedule exception |
| 17 AZ-017 | Final settlement, zero payment case, loyalty/adjustment | BR-13/15/16/17; simultaneous points no loss |
| 18 AZ-018 | Cancel/refund workflow, print invoice | BR-14, FR-INV, no refund ledger before payout |
| 19 AZ-019 | Walk-in, fixed 4 weeks, cancel fixed | BR-18/19, duplicate request safe |
| 20 AZ-020 | SignalR, workers, audit UI, race tests | BR-22/23, FR-SYS, notification after commit; v0.4.0 |
| 21 AZ-021 | Public pages and mobile search | FR-POR-01, public prices, responsive |
| 22 AZ-022 | Online booking, own orders, cancel/reschedule | FR-POR, UC-21, IDOR, deadline |
| 23 AZ-023 | PayRef/VietQR, fake provider, bank config | FR-BNK-01..03/14, QR vectors |
| 24 AZ-024 | Webhook inbox, reconcile service, adapter if verified | FR-BNK-04..10, replay 20 times, crash/retry, webhook vs worker |
| 25 AZ-025 | Reconciliation UI, polling, partial/excess/late | FR-BNK-11..16, scope, fake end-to-end; v0.5.0 |
| 26 AZ-026 | Reports/KPI/top customers | FR-RPT-01..07/09, independent SQL reconciliation |
| 27 AZ-027 | Chart.js, CSV, points portal, responsive polish | FR-RPT-08, FR-POR-07, CSV injection tests |
| 28 AZ-028 | UAT, Playwright, security/load/regression | UAT-01..30 assessed (UAT-21 conditional real API), NFR measurements, bug list |
| 29 AZ-029 | Staging HTTPS, backup/restore, provider test if available | NFR-REL/PAY; no public .NET 8 commercial deployment |
| 30 AZ-030 | Fix regressions, final verify, runbook, release | RC tag v1.0.0-rc.1; v1.0 only if DoD and approved deployment target |

## Daily operating procedure
Issue -> FR/BR/UC -> worktree/small branch -> Codex plan/implement -> tests -> review diff -> owner approval -> commit -> fast-forward main -> push -> verify clean/sync -> update progress. PR optional for solo; no force push. Do not mark work complete from code generation alone. Track actual dates, commit SHA/PR link if any, test evidence, blockers in GitHub Issues; roadmap stays the plan.

## Release gates
M0 clean clone; M1 4 roles + CRUD; M2 real SQL anti-overlap; M3 financial correctness; M4 fake payment full path (real provider separate gate); M5 all Must requirements, UAT, security scan, actual restore, actual bank test for real gate, fake demo evidence, documented setup. Missing real provider or unsupported runtime means demo/RC only. S/C optional features can defer by explicit decision; do not silently cut Must. Keep RTM updated from actual code/test names.
