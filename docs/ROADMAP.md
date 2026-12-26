# WealthLedger Delivery Roadmap

Status: Canonical delivery intent

Last reviewed: 2026-12-25

## How to read this roadmap

This document records delivery order and outcome boundaries. It is not evidence
that a feature exists. `PROJECT_STATE.md`, source code, migrations, and passing
tests establish implemented reality.

A roadmap item does not authorize code changes by itself. Implementation is
governed by one bounded milestone document in `docs/milestones` and an explicit
human request or acceptance.

Statuses used here:

- **Verified**: present in source and verified by the repository's required
  checks.
- **Accepted**: the bounded milestone contract has human approval and may be
  implemented, but is not yet verified behavior.
- **Proposed**: specified for review but not yet accepted for implementation.
- **Planned**: ordered direction without a complete implementation contract.
- **Deferred**: intentionally outside the current delivery horizon.

## Delivery principles

1. Protect ledger correctness before adding analytical breadth.
2. Make writes retry-safe and facts readable before adding more write paths.
3. Establish backup and restore before importing real household history.
4. Deliver vertical user outcomes rather than horizontal framework layers.
5. Keep UI, provider, and agent integrations outside the core Domain.
6. Introduce one new architectural decision at a time and record it with an ADR
   only after acceptance.
7. Keep at most one milestone In Progress.

## Milestone sequence

| ID | Status | Outcome | Important dependency or gate |
|---|---|---|---|
| M001 | Verified | Core immutable ledger, fixed-point persistence, setup, contribution, fund purchase, lot creation, and one position query | Existing checkpoint in `PROJECT_STATE.md` |
| M002 | Verified | Retry-safe transaction submission and resolvable transaction readback | ADR-006; verified 2026-08-27 |
| M003 | Verified | [Posted reversal and correction workflow](milestones/M003_posted_reversal_and_correction.md) through Application, SQLite, and HTTP | Accepted 2026-08-28; verified 2026-08-31 |
| M004 | Verified | [Safe local data operations](milestones/M004_safe_local_data_operations.md): explicit data location, source-control exclusions, backup, restore verification, migration safety, and local exposure policy | Ten decision gates accepted 2026-09-01 and recorded by ADR-007; verified 2026-09-02 |
| M005 | Verified | [Master-data and ledger navigation](milestones/M005_master_data_and_ledger_navigation.md) with stable human-oriented pages, a recent Posted feed, and valid position scopes | Ten decision gates accepted and implementation verified 2026-09-02 |
| M006 | Verified | [Local UI shell and guided first run](milestones/M006_ui_shell_and_guided_first_run.md) with fail-closed startup modes, exact value presentation, and browser verification | Eleven decision gates accepted 2026-09-03 and recorded by ADR-008, Decision 4 as amended; verified 2026-09-08 |
| M007 | Verified | [Controlled opening-balance cutover](milestones/M007_opening_balance_cutover.md) for cash, foreign currency, funds, equities, and physical-gold lots | Fifteen decisions accepted 2026-09-10; implementation, 676-test suite, browser, backup, and restore evidence verified 2026-09-11 |
| M008 | Verified | [Complete investment-fund lifecycle](milestones/M008_complete_investment_fund_lifecycle.md), including the recurring contribution UI, exact purchase costs, sale, scope-aware FIFO allocation, and completeness-aware realized cost | Eighteen decisions and ADR-009 accepted 2026-09-12 with four amendments; verified 2026-09-15 |
| M009 | Verified | [Complete physical-gold lifecycle](milestones/M009_complete_physical_gold_lifecycle.md), including exact gross weight, fineness, pieces, making-charge treatment, selected-lot sale, custody transfer, and correction | All twenty decisions and ADR-010 accepted 2026-09-14; migration 008, 930-test suite, browser, and recovery evidence verified 2026-09-16 |
| M010 | Verified | [Searchable inventory, evidence, and reconciliation](milestones/M010_searchable_inventory_evidence_reconciliation.md) with broad ledger search, derived current/as-of positions and lot custody, retained evidence, and deterministic dated reconciliation | All twenty-two decisions accepted 2026-10-02; migrations 009 and 010, 1379-test suite, browser, and recovery evidence verified 2026-10-31 |
| M011 | In Progress | [Market/reference observations and dated valuation](milestones/M011_market_reference_observations_and_dated_valuation.md) with freshness and source provenance | Nine gates accepted 2026-11-30 in M011 and ADR-011. Implementation started 2026-12-24 under #49 |
| M014 | Accepted | [Installable Windows app with guided setup and updates](milestones/M014_installable_app_setup_and_updates.md) from one setup file, with confirmed ledger upgrades | Delivered after M011 and before M012 by owner decision on 2026-12-25. Fourteen gates accepted by 2026-12-26 with ADR-015; start waits for M011 Verified |
| M012 | Proposed | [Goals, allocation policy, performance, and monthly review](milestones/M012_goals_allocation_policy_and_performance_review.md): versioned intent, deterministic comparison, gain and return, and completed reviews | Thirty-eight open gates proposed 2026-12-25 with ADR-012 and ADR-013. Acceptance waits for the M011 valuation contract (#51); start waits for M014 Verified |
| M013 | Planned | Decision journal and governed read models for agent-assisted analysis | Stable deterministic analytical contracts |

Milestone identifiers express delivery order, not database migration numbers,
with one exception: on 2026-12-25 the owner placed M014 after M011 and before
M012. The order of the rows above is the delivery order.
One milestone may produce no migration, and a migration name must describe its
own schema change.

## Current verified milestone and next candidate

[`M003_posted_reversal_and_correction.md`](milestones/M003_posted_reversal_and_correction.md)
was accepted on 2026-08-28 and verified on 2026-08-31.

M003 provides generic reversal eligibility preview, retry-safe exact reversal
submission, same-lot inverse allocation, bidirectional transaction readback,
and neutralized acquisition-dependency semantics. Equivalent concurrent
same-key submissions converge on the winning receipt and reversal identity;
different-key races create one reversal and return the winning identity as a
sanitized conflict. Corrected replacement remains a separate normal submission
without a structured replacement relationship.

[`M004_safe_local_data_operations.md`](milestones/M004_safe_local_data_operations.md)
was accepted on 2026-09-01 and verified on 2026-09-02. Its fail-closed local
operating model now covers the authoritative path, seven-command operations
surface, exclusive process ownership, consistent versioned backup and
verification, isolated and confirmed active restore, protected explicit
migration, loopback exposure, and the plaintext-package/external-encryption
boundary recorded by ADR-007.

[`M005_master_data_and_ledger_navigation.md`](milestones/M005_master_data_and_ledger_navigation.md)
was accepted and verified on 2026-09-02. It provides bounded master/reference
pages, a cursor-based recent Posted transaction feed with current display
context, and the distinction between a genuine zero position and an unknown or
cross-household scope. The production SQLite plan uses the dedicated posting-
time navigation index. Broad transaction search, position/lot inventory, and
reconciliation remain in M010.

[`M006_ui_shell_and_guided_first_run.md`](milestones/M006_ui_shell_and_guided_first_run.md)
was verified on 2026-09-08. It provides a Turkish-first, server-rendered Razor
Pages UI in the existing single loopback host, a fail-closed
blocked/setup/ready startup model, a bounded first-run wizard, exact
fixed-point presentation, and a small Today/Ledger/Settings shell. It
deliberately leaves opening positions and ordinary transaction-entry forms to
their ordered milestones.

Pre-implementation reconciliation on 2026-09-03 found that its Decision 4
readiness gate could not be satisfied by the verified M004 status contract,
which accepted any valid package in the configured backup directory as
protection. The human owner accepted the amended decision and authorized the
workspace-binding correction ahead of the UI; migration 005 and the bound
readiness contract are implemented and verified.

All eleven decisions were accepted on 2026-09-03 and ADR-008 records the
resulting architecture. Verification includes focused accessibility/privacy
coverage, three real-Chromium critical journeys, the complete 580-test suite,
no formatting or EF model drift, and the disposable M004 recovery smoke.

[`M007_opening_balance_cutover.md`](milestones/M007_opening_balance_cutover.md)
was accepted on 2026-09-10 and verified on 2026-09-11. It provides one-scope
cash/foreign-currency, fund, equity, and physical-gold opening commands; narrow
create-and-use reference data; exact Known/Unknown/NotApplicable cost and lot
semantics; review, atomic retry-safe posting, persisted receipt/position
verification, and bounded M003 reversal/replacement UI. Migration 006 enforces
opening shape, exact allocations, semantic uniqueness, and no-prior-effective-
history at the Draft-to-Posted boundary. Verification includes 676 tests, three
real-Chromium journeys, no formatter or EF-model drift, and a retained synthetic
backup/restore drill.

M008 was verified and merged through PR #12 on 2026-09-15, including resolution
of every prerequisite finding recorded during M009 planning. M009 was accepted
on 2026-09-14 after the human owners approved all twenty Recommended decisions
without amendment and was verified on 2026-09-16. ADR-010 records
allocation-level physical-gold piece movement and extends ADR-009 cumulative
realized-cost apportionment to physical gold. Migration 008, the 930-test
suite, three real-Chromium journeys, and the disposable recovery drill prove
the complete lifecycle.

[`M010_searchable_inventory_evidence_reconciliation.md`](milestones/M010_searchable_inventory_evidence_reconciliation.md)
was accepted on 2026-10-02 after the human owners approved all twenty-two
Recommended decisions without amendment. The accepted contract keeps inventory
fully derived from Posted ledger/allocation history, adds filter-bound broad
search and current/as-of queries, retains optional bounded immutable evidence
attachments inside SQLite, and defines deterministic reconciliation with
explicit tolerance, staleness, correction links, and documented exceptions.
M010 was verified on 2026-10-31. Migrations 009 and 010, the 1379-test suite, a
real-Chromium journey over Ledger, Assets, and Reconcile, and a fresh-process
recovery drill prove it, within the limits its verification record states; it is
the current verified checkpoint. [M011 market/reference observations and dated
valuation](milestones/M011_market_reference_observations_and_dated_valuation.md)
was accepted on 2026-11-30 after the human owners approved all nine gates
without amendment. M011 went In Progress on 2026-12-24 under GitHub parent
issue #49.

[M014 installable Windows app with guided setup and
updates](milestones/M014_installable_app_setup_and_updates.md) was accepted on
2026-12-26 with ADR-015, as recommended and without amendment, under GitHub parent
issue #91. Implementation has not started and waits until M011 is Verified.

[M012 goals, allocation policy, performance, and monthly
review](milestones/M012_goals_allocation_policy_and_performance_review.md) was
proposed on 2026-12-25 under GitHub issue #63. All thirty-eight gates and the two
proposed ADRs are open, and nothing in it may be implemented. Acceptance waits
until the M011 valuation contract is on `main`. The milestone can start only after
M014, the installable Windows app (parent issue #91), is Verified: on 2026-12-25 the
owner placed M014 after M011 and before M012.

No later roadmap item should be implemented merely because it appears in this
file.

## Real-data readiness gate

Do not treat WealthLedger as the sole record of real household assets until all
of the following are verified:

- duplicate submissions cannot create duplicate transactions — verified by
  M002 and preserved through M009 browser, replay, and concurrency paths;
- every posted transaction can be read back and inspected — verified for the
  currently supported contribution, opening-balance, Fund trade, physical-gold
  purchase, selected sale, custody transfer, and reversal workflows through
  M009;
- posted mistakes can be reversed through the supported workflow — verified by
  M003 and exposed with dependency-aware UI for M007 openings, M008 Fund
  trades, and M009 physical-gold activity;
- the live database is outside the repository and ignored by source control —
  verified by M004;
- backup and restore have a user-visible, tested workflow — verified locally by
  M004 and extended by M006, which requires a verified package proved to belong
  to the current workspace before the shell reports protection. M007 repeated
  backup creation, independent verification, isolated staging, and fresh-process
  readback after its synthetic cutover; off-device protection and recurring
  drills remain operator duties;
- setup is default-off and normal startup cannot initialize or migrate —
  verified by M004 and preserved by M006. The JSON setup endpoint remains
  default-off and is mapped only in `WorkspaceUninitialized`. M006 additionally
  allows the browser to create a missing configured-safe database, and only
  that: it cannot migrate, restore, replace, select a package, or change an
  unsafe path, and a `Ready` host maps no setup route at all;
- logs, errors, exports, and screenshots do not expose avoidable private data —
  verified by M006 for rendered pages, error pages, and captured logs across
  every startup mode, and by M007 for opening forms, conflicts, receipts,
  reversals, API errors, and captured logs. Governed exports do not exist yet,
  and screenshots taken by an operator remain an operator duty. M008 and M009
  extend the same privacy checks across their APIs, forms, receipts, conflicts,
  browser journeys, and recovery diagnostics, and M010 across evidence and
  reconciliation routes, pages, captured logs, and its recovery drill;
- the user can reconcile an imported or entered position with independent
  evidence — verified by M010 through retained evidence, exact observations,
  dated runs, explicit resolution, staleness, and recovery readback.

Every clause above is now verified for synthetic data. That makes the software
eligible; it does not itself make WealthLedger the sole record of real assets.
Relying on it for real household data remains the owner's decision, and the
operator duties and real-data readiness items in `SECURITY_OPERATIONS.md` still
apply.

This gate does not block development with synthetic test data.

## First usable product slice

The first user-operable release spans M002 through M009. It now supports this
complete path:

1. Create or select protected local storage.
2. Initialize master data through a guided setup.
3. Verify a backup destination.
4. Record opening cash, foreign-currency, fund, equity, and physical-gold
   positions.
5. Record a contribution.
6. Record a Fund or physical-gold purchase with all relevant costs.
7. Record a Fund sale or explicitly selected physical-gold sale and move exact
   gold lots and pieces between custody scopes without creating an acquisition.
8. Inspect the persisted transaction, lot, custody, cost, and receipt evidence.
9. Correct a mistake through reversal and a separately reviewed replacement.
10. Close the application and recover the same state after restart.

Analytics that cannot yet satisfy this path must not delay it.

## Decision gates

The following choices require explicit acceptance before their dependent
milestone becomes Accepted:

| Decision | Needed by | Expected record |
|---|---|---|
| Dedicated idempotency identity versus reusing ExternalReference | M002 | Resolved by ADR-006 |
| Separate reversal/replacement commands, required reason, structured replacement-link boundary, neutralized lot dependencies, and preview contract | M003 | Resolved by accepted M003 on 2026-08-28; new ADR only if a durable replacement relationship or another cross-cutting rule changes |
| Local database directory, operations surface, backup/restore format, local exposure, migration, and encryption-at-rest policy | M004 | Resolved by accepted M004 on 2026-09-01 and ADR-007 |
| Master projection fields, current-label semantics, cursor contract, recent-ledger boundary, and invalid position-scope behavior | M005 | Resolved by accepted M005 on 2026-09-02; no ADR was required |
| UI framework, single-host topology, readiness modes, direct Application boundary, exact presentation, and browser verification | M006 | Resolved by accepted M006 on 2026-09-03 and ADR-008 |
| Opening reference scope, semantic duplicate/history rules, lot/cost/gold/date semantics, verification, contracts, and correction | M007 | Resolved by all fifteen accepted M007 decisions on 2026-09-10; no new ADR was required |
| Completed Fund-trade scope, cash/cost equations, price reconciliation, custody-aware FIFO, stale-plan protection, compatibility, and correction UI | M008 | Resolved by all eighteen accepted M008 decisions on 2026-09-12, including the amended price formula, post-time cash check, and provenance precedence |
| Physical-gold gross/piece movement, selected physical lots, custody transfer, making-charge treatment, realized cost, correction, and asset-family guard isolation | M009 | Resolved by all twenty accepted M009 decisions and ADR-010 on 2026-09-14; predecessor gate closed by M008 verification on 2026-09-15 |
| Search filter/cursor semantics, derived current/as-of inventory, evidence attachment retention, reconciliation tolerance/staleness/resolution, privacy, and recovery boundary | M010 | Resolved by all twenty-two accepted M010 decisions on 2026-10-02; no new ADR required at acceptance |
| Remote or home-server access, authentication, authorization, and transport security | after M006 | New milestone and ADR; ADR-008 keeps normal operation loopback-only |
| Market/reference observation schema, dated valuation, and provider boundary | M011 | Resolved by the nine accepted M011 gates and [ADR-011](decisions/ADR-011-provider-neutral-market-reference-observations.md) on 2026-11-30. M011 is In Progress |
| Partial lot-cost apportionment, Unknown completeness, currency grouping, and correction behavior | M008/M009/M012 | Resolved by ADR-009, accepted 2026-09-12; ADR-010 extends the accepted cumulative method to physical gold, while broader analytics remain deferred to M012 |
| Installer and folder separation, launcher, local settings, in-app ledger upgrade, update consent, code signing, and release publishing | M014 | Resolved by the fourteen M014 gates and [ADR-015](decisions/ADR-015-installed-app-settings-upgrade-and-update-boundary.md), accepted 2026-12-26. Implementation has not started |
| Goal, reserve, and allocation policy semantics; gain, attribution, and return method; completed-review storage; and the missing withdrawal, income, fee, and tax workflows | M012 | Open. Thirty-eight recommendations in the [proposed M012 contract](milestones/M012_goals_allocation_policy_and_performance_review.md), with proposed [ADR-012](decisions/ADR-012-versioned-household-intent.md) and [ADR-013](decisions/ADR-013-gain-attribution-and-return.md) |
| Agent read-contract and human approval boundary | M013 | ADR |

## Deferred capabilities

The following are not current roadmap commitments:

- automatic order execution;
- cloud multi-tenancy;
- social or shared portfolio features;
- real-time streaming market feeds;
- autonomous agent posting;
- microservices, messaging infrastructure, or distributed caching;
- tax filing or legally authoritative reporting.

They require a demonstrated product need and a new accepted milestone.

## Roadmap change protocol

When priorities change:

1. Preserve the verified checkpoint in `PROJECT_STATE.md`.
2. Edit this roadmap to reflect the newly accepted delivery order.
3. Create or revise only Proposed milestone documents; do not rewrite Verified
   milestone history.
4. Record an ADR only when a cross-cutting architectural decision is accepted.
5. Move a milestone to Verified only after code, tests, migrations, operational
   checks, and documentation agree.
