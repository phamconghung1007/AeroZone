# AeroZone — 30-day implementation roadmap v2.3

Proposed target, not a promise: original SDS estimated 51–59 person-days for 2–4 people, +/-30%. The 30 main work packages target an RC/demo. D-20–D-22 add work and AZ-003.5 is a checkpoint before Day 04. Calendar duration depends on the verified workload and provider gates. Do not move forward with a failing gate. Baseline changes require approval in docs/DECISIONS.md. AZ-002 complete per Codex report: commit 1913568 main, Release 0 warnings/errors, 33 tests pass; Owner approval of v2.2 and amendments D-17a/D-17b for v2.2.1 is recorded on 2026-11-30 in DECISIONS.md.

AZ-003 v2.2.1 (`499a1bc`) passed locked restore, Release build with 0 warnings and 0 errors, and NuGet vulnerability scanning. All 66 tests passed (5 unit and 61 integration, including relational metadata and MVC smoke tests). The v2.2.1 baseline generated DDL offline for 17 tables, 203 columns and 32 foreign keys. SQL Server execution and constraint enforcement tests are deferred to AZ-004/AZ-005.

AZ-003.5 completed on 2026-11-30 after the final documentation review and offline verification. Locked restore and the NuGet vulnerability scan succeeded. Release build had 0 warnings and 0 errors. All 72 tests passed (5 unit, 67 integration). EF CLI generated DDL for 19 tables, 230 columns and 34 foreign keys without a database connection. SQL Server constraint enforcement and the new authentication, OTP and booking flows are scheduled for their implementation milestones below.

AZ-004 completed on 2026-11-30. `20261130045614_InitialCreate` is applied to `AeroZoneDb` on SQL Server 2022 Developer `16.0.4325.4` (`linux/amd64`, image digest `sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f`). SQL Server verified 19 application tables, 230 columns, 34 trusted NO ACTION foreign keys, 68 trusted CHECK constraints and one EF history table. The seed fixture has 3 branches, 18 courts, 11 users, 4 customers, 3 tiers, 6 price rules, 11 settings, 3 Opening entries and 21 creation audit rows. All rows were unchanged after the final seed rerun and isolated SQL tests. Release build had 0 warnings and 0 errors, and all 82 tests passed (5 unit, 77 integration including 4 real SQL cases). AZ-005 will pin the verified image for CI and add clean-clone, Testcontainers, health and fake-provider gates.

AZ-005 was accepted on 2026-12-03. The approved implementation commit `fd49224cd18b6594ca1a18f60015bc6a60a39e6a` passed [GitHub Actions run 46374370783](https://github.com/phamconghung1007/AeroZone/actions/runs/46374370783) (job `verify`, 141698314650). Remote CI passed 101 tests, including all 5 real SQL Server tests, with 0 failed and 0 skipped. Application line coverage was 100% (31/31 executable lines at AZ-005). Release build reported 0 warnings and 0 errors, EF reported no pending model changes, and the NuGet audit detected no vulnerabilities. Local verification confirmed healthy Compose endpoints and controlled exit code 2 for fake Email and SMS in Production. The SQL Server development database retained its container, volume, data fingerprint, migration history and read-only runtime permissions. The annotated tag `v0.1.0` points to the approved implementation commit.

AZ-006 final local verification passed on 2026-12-03. Release build had 0 warnings and 0 errors. Offline passed 117 tests. Full passed 128 tests, including 11 real SQL Server tests, with 0 failed and 0 skipped. Application line coverage reached 96.43% (54/56). EF detected no pending model change and the NuGet audit found no advisories. Trusted HTTPS on `localhost:18443` served local login and logout for all four demo roles, including Customer verified email and phone. The owner confirmed access in Codex Web Preview, Edge and Chrome. A Customer cookie remained valid after restarting only Web with its dedicated development key volume. Tests exercised Google OIDC with a trusted simulated provider. The real Google integration awaits owner configuration and an existing linked Customer. SQL development retains the existing schema and narrowly scoped authentication grants. Registration, OTP, recovery, account linking and password change remain AZ-007 scope. Remote CI verification is pending.

| Day / Issue | Work package | Requirements / acceptance gate |
|---|---|---|
| 01 AZ-001 **Completed 2026-11-30** | Create private GitHub repo, clone, commit docs, open Codex local, review decisions and environment | Docs present, approved scope recorded, git clean; no features |
| 02 AZ-002 **Completed** | Solution 4 layers + 3 test projects, SDK/package pinning, DI, Result, IClock, ICurrentUser | Commit `1913568`, Release 0 warnings/errors, 33 tests passed; C-01/02 |
| 02.5 AZ-002.5 **Completed 2026-11-30** | Finalize 19 decisions and reconcile SRS/SDS/schema; docs-only update | Owner adoption, doc diff review, 7 docs synced; no code changes; prerequisite for AZ-003 (not an extra numbered day) |
| 03 AZ-003 **Completed 2026-11-30** | Entities, enums, EF Core 8.0.30, Fluent mapping, design-time context | DB §7 and DC-01..11 verified offline, including D-17a/D-17b, MVC smoke and design-time DDL. SQL Server tests deferred to AZ-004/AZ-005. |
| 03.5 AZ-003.5 **Completed 2026-11-30** | v2.3 docs, 19-table schema, entities/enums/EF mapping and offline DDL | Final documentation review, 72 tests, locked restore, Release warnaserror and NuGet audit passed. InitialCreate remains in AZ-004. |
| 04 AZ-004 **Completed 2026-11-30** | InitialCreate for 19 tables, isolated SQL Server Docker on 127.0.0.1:14330, seed/verify CLI | Migration, physical schema, fixture idempotency, read-only runtime permissions and 4 real SQL tests passed; FR-SYS-04 |
| 05 AZ-005 **Completed 2026-12-03** | CI, Docker Compose, health, Testcontainers, fake Email/SMS and secrets setup | FR-SYS-05 and D-21/R6. Remote CI passed, including 5 real SQL Server tests. Annotated tag `v0.1.0` points to `fd49224`. |
| 06 AZ-006 **Remote CI pending** | Username/email/phone login, Google OIDC, BCrypt, cookies and logout | Local and simulated Google gates passed; FR-AUTH-01/02/05/11–13. Real Google provider verification awaits configuration. |
| 07 AZ-007 | Email/phone/Google first signup, OTP/resend, linking, recovery, password change and RBAC | Verify scope, expiry, committed failure counts, resend failure and concurrent send/resend/verify/consume on SQL Server, both linking proofs, stamp and owner rules; UC-03/36–39, FR-AUTH-03/04/06–10/14–17 |
| 08 AZ-008 | Branch, court, user admin CRUD and scope | FR-BC/USR, cross-branch denial, audit |
| 09 AZ-009 | Tier, settings and Customer Profile, verify/add/change email or phone | Contact reauth, duplicate prevention, verified timestamp, owner/branch denial and audit; FR-CUS-03, FR-POR-08 |
| 10 AZ-010 | Price rule sets, coverage editor, audit | FR-PRC, BR-10, atomic replace; v0.2.0 |
| 11 AZ-011 | Pure time, overlap/gap, pricing rules | BR-01..05/07..11 boundary tests before booking UI |
| 12 AZ-012 | Availability/Create booking service, sequence, price and contact snapshots | FR-BKG, FR-POR-01, FR-BKG-10; validate contact at service, preserve snapshots, pricing example SRS 6.3 |
| 13 AZ-013 | Serializable retry, booking idempotency, customer pending limit | BR-06 real SQL, 50/1000 same-slot tests and multi-court limit |
| 14 AZ-014 | Schedule API and 36-slot CSS grid | FR-SCH, role filter, keyboard and tablet |
| 15 AZ-015 | Counter booking form, preview, offcanvas, contact details and quick add | UC-12 end-to-end, walk-in customer without required phone; v0.3.0 |
| 16 AZ-016 | State machine, deposit, check-in, rowversion | BR-12, FR-LIF, matrix including reschedule exception |
| 17 AZ-017 | Final settlement, zero payment case, loyalty/adjustment | BR-13/15/16/17; simultaneous points no loss |
| 18 AZ-018 | Cancel/refund workflow, print invoice | BR-14, FR-INV, no refund ledger before payout |
| 19 AZ-019 | Walk-in, fixed 4 weeks, cancel fixed | BR-18/19, duplicate request safe |
| 20 AZ-020 | SignalR, workers, audit UI, race tests | BR-22/23, FR-SYS, notification after commit; v0.4.0 |
| 21 AZ-021 | Customer mobile availability grid, contiguous slots, price preview and Next | FR-POR-01, BR-28; Next retains draft without creating Booking, IDOR coverage |
| 22 AZ-022 | Full online form, phone autofill/required, update checkbox, SMS OTP, draft and server confirmation | UC-24/40, FR-POR-11/12, BR-28/29; atomic booking/profile/stamp/consume, scope/deadline |
| 23 AZ-023 | PayRef/VietQR or counter confirmation and booking result; fake bank provider/config | FR-BNK-01..03/14, FR-POR-13; QR vectors and payment-state continuity |
| 24 AZ-024 | Webhook inbox, reconcile service, adapter if verified | FR-BNK-04..10, replay 20 times, crash/retry, webhook vs worker |
| 25 AZ-025 | Reconciliation UI, polling, partial/excess/late | FR-BNK-11..16, scope, fake end-to-end; v0.5.0 |
| 26 AZ-026 | Reports/KPI/top customers | FR-RPT-01..07/09, independent SQL reconciliation |
| 27 AZ-027 | Chart.js, CSV, points portal, responsive polish | FR-RPT-08, FR-POR-07, CSV injection tests |
| 28 AZ-028 | UAT/E2E authentication, OTP, booking and existing modules, security/load/regression | UAT-01..38 assessed (UAT-21 conditional real API), browser/mobile, NFR and bug list |
| 29 AZ-029 | Staging HTTPS, backup/restore, approved real bank/Google/Email/SMS gates | Verify OAuth redirect/consent, sender registration, fees/quotas/credentials/provider terms; no public .NET 8 commercial deployment |
| 30 AZ-030 | Fix regressions, final verify, runbook, release | RC tag v1.0.0-rc.1; v1.0 only if DoD and approved deployment target |

## Daily operating procedure
Issue -> FR/BR/UC -> owner-selected checkout -> Codex plan/implement -> tests -> review diff -> owner approval -> commit -> push or fast-forward main -> verify clean/sync -> update progress. PR optional for solo; no force push. Do not mark work complete from code generation alone. Track actual dates, commit SHA/PR link if any, test evidence, blockers in GitHub Issues; roadmap stays the plan.

## Release gates
M0 clean clone; M1 4 roles + CRUD; M2 real SQL anti-overlap; M3 financial correctness; M4 fake payment full path (real provider separate gate); M5 all Must requirements, UAT, security scan, actual restore, actual bank test for real gate, fake demo evidence, documented setup. Missing real provider or unsupported runtime means demo/RC only. S/C optional features can defer by explicit decision; do not silently cut Must. Keep RTM updated from actual code/test names.
