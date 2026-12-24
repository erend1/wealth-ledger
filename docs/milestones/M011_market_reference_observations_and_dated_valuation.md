# M011: Market/Reference Observations and Dated Valuation

Status: In Progress

Owner: Human and agent

Last reviewed: 2026-12-24

Accepted: 2026-11-30

Implementation started: 2026-12-24

## Acceptance record and implementation gate

The human owners approved all nine recommended gates as written on 2026-11-30.
[ADR-011](../decisions/ADR-011-provider-neutral-market-reference-observations.md)
records the accepted observation schema and provider boundary. M010 is the
current verified checkpoint.

GitHub parent issue #49 tracks implementation. All four child issues (#50–#53)
were open at the start. Begin #50 after this start record merges to `main`.

## User outcome

The household can record a dated fund price, equity close, exchange rate, or
physical-gold bid/ask quote, then ask what its recorded holdings were worth on a
chosen date in its base currency. Each valued line shows the observations used.
The result identifies holdings it could not value and gives the reason.

## Current evidence

- Planning baseline is `origin/main` at `1e3caf0`. The verified M010 checkpoint
  is `875b5cc`, with ten migrations ending at `010_ReconciliationPersistence`.
  The intervening changes record the M010 checkpoint and stabilize browser
  verification. See [PROJECT_STATE](../PROJECT_STATE.md) and the
  [roadmap](../ROADMAP.md).
- `ListInventoryUseCases`, `IInventoryReadStore`, and `EfCoreInventoryReadStore`
  derive signed positions and lot custody from Posted entries and allocations
  through an inclusive execution date. `InventoryReadStoreTests`,
  `InventoryUseCaseTests`, and `InventoryApiTests` cover date cutoffs, exact zero,
  scope validation, and signed historical quantities. `AssetsUiTests` verifies
  the quantity-only presentation. Valuation needs the complete scoped fact set,
  beyond any individual inventory page.
- `CoreLedgerRows` stores household base currency and currency minor-unit
  metadata. Opening balance validation requires a known asset base currency for
  the supported asset families. `PhysicalGoldLotDetail` and inventory keep gross
  weight, fineness, and piece movement distinct. M010 evidence observations
  compare custody amounts with ledger history. They supply no pricing input.
- `Program.cs` maps normal API and UI behavior through the existing `Ready`
  boundary. `SqliteDatabaseVerifier` checks migration history and representative
  core tables. The existing command receipt tables target ledger or M010
  records. No market observation store or dated valuation contract exists.
- ADR-001, ADR-002, and ADR-003 govern derived reads, immutable ledger history,
  and exact arithmetic. ADR-004, ADR-005, ADR-009, and ADR-010 preserve lot
  lineage, custody, and acquisition cost. ADR-006 governs scoped retry identity.
  ADR-007 and ADR-008 govern local storage, recovery, and presentation. See the
  [accepted ADR index](../decisions/README.md).

## Why now

M010 provides dated holdings that can be independently checked. M011 adds the
market inputs and the dated valuation needed for the later allocation,
performance, and review work planned in M012. The scope covers manual capture
and valuation under PR-010 and the valuation portion of PR-011.

## Decisions and decision gates

The acceptance record approves the nine recommendations below as written.

### Gate 1. Observation dates and historical meaning

**Recommended.** Require an effective business date on every observation and
an explicit date on every valuation. Reject future dates using the existing
operating date and injected clock used by opening balances and evidence. Store
an optional source observation timestamp normalized to UTC when the source
supplies an instant. Validate that instant against the server clock and keep
it absent for date-only evidence. Store a separate server-recorded UTC time.
The effective date is supplied explicitly as the source business date, even
when its calendar day differs from the UTC timestamp. A valuation includes
currently recorded Posted effects through that execution date and selects
observations dated on or before it. Backfills, observation corrections, and
newly Posted backdated ledger effects can change a repeated valuation. A query
timestamp identifies when the result was derived. Historical knowledge-time
reconstruction and intraday valuation are deferred.

### Gate 2. Supported series and quote conventions

**Recommended.** Scope each series to one household. Use existing asset and
currency identities and the following fixed conventions.

| Series | Quote convention |
| --- | --- |
| Fund NAV | Asset base currency per fund unit |
| Equity close | Asset base currency per share |
| FX reference rate | Household base currency per one unit of a specified foreign currency |
| Physical-gold bid/ask | One household-wide pair in base currency per fine gram, with both sides from the same source and effective date |

Use positive E8 prices and rates. Accept `bid <= ask`. Same-currency conversion
is exact identity. Foreign cash and foreign-currency security marks require a
direct FX observation in the declared direction. Reject inverse input and
defer inversion, cross-rates, unit inference, multiple quote conventions per
series, and regional/product-specific gold premiums. Report unsupported asset
master shapes as unavailable. Household base cash requires no observation.

### Gate 3. Source provenance, competition, and correction

**Recommended.** Require a stable source code of up to 64 characters using
uppercase ASCII letters, digits, dashes, or underscores, a plain-text display
label of up to 120 characters, and an optional source reference of up to 128
characters for each quote-bearing revision. Record the capture method as the
stable `Manual` code and preserve supplied dates and values. Display provenance
as operator-attributed. Use one initial record and one unbranched revision
chain per household, series, and effective date.
A competing same-day quote becomes an explicit replacement after review,
with the expected current revision ID and a required reason of up to 256
characters. Preserve the previous source, quote, and dates in history. A
withdrawal uses the same revision and reason requirements, leaves quote/source
fields absent, and makes that day's slot ineligible. Selection may then use an
earlier eligible date, subject to freshness. A subsequent explicit replacement
can restore that slot. To correct a wrong series or date,
withdraw the wrong record and record the right one through two separate
commands. Display the affected identities and each command's outcome. Source
references remain provenance under ADR-006. Reason and source fields are
plain text, with no attachments or URL fetching.

### Gate 4. Freshness rule

**Recommended.** Choose the latest eligible effective date through the
valuation date, independently for each required series. Calendar-day age is
valuation date minus observation date. Ages 0 through 7 are `Fresh`; ages 8
and above are `Stale`. Expose the age, both dates, and the versioned threshold.
An FX conversion and its security price can have different observation dates.
Both legs must pass the rule. Show stale observation provenance and age while
withholding the line amount. The seven-day threshold is a product default
for this manual workflow. Market calendars and editable thresholds are deferred.

### Gate 5. Missing observations and result completeness

**Recommended.** Return quantities and stable issue codes for missing price,
missing FX, stale input, or unsupported asset/reference shape. When both legs
have problems, show both. Keep a genuine numeric zero distinct from an
unavailable amount. Return a full total only when every line can be valued.
If only some lines can be valued, return a separately labeled known subtotal
and `Partial` completeness, with the full total absent. When no nonzero
exposure can be valued and unresolved lines exist, return `Unavailable` with
both sums absent. A valid empty scope returns `Complete` with a zero total.
Unknown or cross-household scopes return a sanitized scope error. Acquisition
cost, transaction execution prices, and reconciliation observations supply no
proxy prices.

### Gate 6. Valuation scope and signed holdings

**Recommended.** Support the household or one of its portfolios, in the
household base currency. Produce one signed line per asset with a nonzero net
quantity in the selected scope. Include historical contributions from inactive
or closed masters and apply the existing execution-date reversal semantics.
Value gold from summed signed lot gross quantities multiplied by each lot's
recorded fineness, using the bid per fine gram as a signed reference mark.
Retain the observed ask for inspection. Explain that the result is an indicative
mark and excludes execution costs and lot-specific premiums. Negative exposure
keeps its sign and receives a visible historical-quantity warning. Include a
gold line when gross or fine weight is nonzero, including when gross netting
masks fine exposure. Exact zero exposure requires no quote. Cost completeness
and gold piece counts remain independent of valuation.

### Gate 7. Exact arithmetic and total reconciliation

**Recommended.** Use exact wide integer intermediates for scale-changing
multiplications. Compute each asset line from the exact net quantity,
applicable quote and direct FX rate, with one midpoint-to-even rounding at
the final household minor-unit boundary. For gold, preserve the exact weighted
fine quantity through that rounding. Sum the returned rounded line amounts and
check the result against signed 64-bit Money range. Expose a versioned method
code. Reject corrupt input, irreconcilable gold quantities, or overflow with
a sanitized unavailable response and no misleading subtotal.

### Gate 8. Provider and storage boundary

**Recommended.** Record an ADR at acceptance for the provider-neutral
observation schema, provenance/revision rules, and dependency boundary.
Application defines normalized observation commands and narrow storage/read
ports. Infrastructure implements SQLite. API and Razor pages call Application
and supply manual input. Future provider adapters, when separately accepted,
can normalize inputs to those contracts through validation. M011 introduces
no outbound provider port, connector, SDK, provider credentials, scheduler,
network access, bulk import, provider symbol mapping, or external payload
storage. Domain stays independent of provider and transport details. Keep
market facts in their own SQLite region without ledger writes or persisted
valuation totals.

### Gate 9. Local delivery surfaces and bounds

**Recommended.** Add a focused market observations page and a dated valuation
page under Assets, backed by equivalent household-scoped JSON operations. A
user can select an existing series identity, enter or correct an observation,
inspect its history, and open the observations used by a valuation. Paginate
observation series history with a fixed page size of 50 and a filter-bound
cursor. Return all valuation lines for the selected scope up to 500 lines.
Above that bound, return a sanitized scope-too-large error and no truncated
total. Keep the current inventory screens and their contracts as quantity
views. Use the existing Turkish-first `Ready` Razor host and exact formatters.

## In scope

- Manual entry, dated readback, immutable replacement and withdrawal, and
  bounded history for the four supported observation series.
- One dated, deterministic household or portfolio valuation with an audit
  trail to the selected observations and explicit coverage.
- Additive SQLite migration, same-workspace recovery verification, and
  focused local JSON and Razor interactions.

## Out of scope

- Live data, imports, remote services, external requests, provider management,
  intraday/knowledge-time reconstruction, and broader reference-data editing.
- Trade pricing, spreads as costs, tax/value advice, acquisition-cost
  conversion, gain/loss, allocation, performance, goals, and dashboards.
- Changes to ledger corrections, lot selection or custody, M010 reconciliation,
  host topology, and materialized analytics.

## Required behavior

- Validate household, series, dates, quote shape, precision, and bounded
  provenance before any write. Reject a value with excess precision or outside
  E8 range, inconsistent currency or unit, unsupported kind, future date or
  observation instant, and invalid gold pairs. Escape displayed provenance.
- Apply ADR-006 to each observation mutation. A successful mutation and its
  versioned command receipt commit atomically. Equivalent retries, including
  after restart or later revisions, return the original revision identity.
  Changed payload under the same key conflicts. Concurrent first submissions
  for the same slot or concurrent writes against the same expected revision
  converge on one winner. Equivalent same-key retries share that result.
  Different-key losers get a sanitized conflict. Invalid or failed writes
  create neither revisions nor receipts.
- Derive a valuation from one consistent SQLite read snapshot containing scope,
  complete Posted position facts, applicable signed gold allocations, and
  observations. Reuse M010 fact selection and signed derivation. A concurrent
  write is either visible throughout the read or deferred to a later read.
  Order result lines by a stable asset identity. Equal inputs and method yield
  equal financial results after restart. The query itself has no side effects.
- In major units, the mark is base cash quantity, foreign cash quantity times
  its FX rate, fund/equity quantity times NAV/close times its FX factor, or the
  sum of signed gross grams times each lot's fineness fraction, times gold bid.
  Multiply the exact mark by 10 raised to the household minor-unit digits
  before rounding. Preserve exact 0 for zero exposure in a supported reference
  shape. A nonzero exposure can also round to a genuine zero.
- Fail closed when durable inputs contradict their expected shape or data
  access fails. The ordinary absence of an eligible observation is a supported
  valuation result. Restart preserves provenance, revision history, and
  replay identities.

## Invariants

- Posted history, acquisition cost, reconciliation evidence, and lot facts
  remain protected by the accepted rules. No market command posts, reverses,
  or changes a transaction or lot.
- Store prices and rates as signed 64-bit E8 integers with positive value
  constraints, Money as signed 64-bit minor units, business dates as ISO dates,
  and audit timestamps as UTC ISO-8601. Persist stable text codes.
- Restrict foreign keys and revision chains to valid identities and enforce
  household isolation. Treat non-owned and unknown scopes alike in errors.
- Keep observations and derived values out of routine logs, metrics payloads,
  URLs containing free text, browser storage, and public caches. Preserve
  loopback hosting, readiness gating, local assets, and antiforgery.

## API or UI contract

- Within `/api/households/{householdId}`, provide `POST /market-observations`
  for an initial record, `POST /market-observations/{id}/revisions` for explicit
  replacement or withdrawal, `GET /market-observations` for a required exact
  series filter and optional cursor, and `GET /market-observations/{id}` for
  an individual revision and its predecessor/successor identities. List
  revisions by descending effective date, recorded UTC time, and stable ID.
  For writes, use the existing `Idempotency-Key` convention and the route
  revision ID as the expected current revision where applicable. Return stable
  request, scope, conflict, and operational problem codes. Represent values
  with ISO business dates, UTC timestamps, and fixed-point integer units with
  explicit currencies and quote shapes. Mark responses `no-store`.
- Provide `GET /valuations?asOf=YYYY-MM-DD` under the same household prefix,
  with optional `portfolioId`. Return the scope, computation context, method
  and freshness policy, signed quantities, nullable per-line minor-unit marks,
  selected quote and FX identities/dates/sources/ages, issue codes, and explicit
  completeness and nullable totals as applicable. Mark responses `no-store`.
- Razor pages call the same Application use cases directly. Use existing
  reference navigation and localized formatting. Mutations use antiforgery
  and Post/Redirect/Get. Valuation and observation detail are usable with the
  keyboard and without JavaScript at narrow and desktop widths. Apply
  `no-store` to the new pages. Today and the quantity views retain their
  current scope.

## Persistence impact

Add one named migration after `010_ReconciliationPersistence` for the market
observation region, with explicit EF mappings and current model snapshot.
Existing databases start with an empty market history. The migration leaves
trade prices and reconciliation observations in their original regions.
Use an observation-specific receipt relation and reuse ADR-006 behavior and
the M010 receipt pattern with stable operation codes. The existing ledger and
M010 receipt schemas stay intact. Persist restrictive links to household,
applicable assets/currencies, predecessor revisions, and receipt result revisions.

Enforce one root per normalized household/series/date and one successor per
revision. Use SQLite constraints and guards for quote shape, same-slot
supersession, immutability, and revision branching, and test uniqueness with
nullable fields in each series shape. Index eligible selection by household,
series, and effective date, and history by stable keyset order. Check plans
against synthetic data with multiple dates, series, and revisions. Extend
migration-aware verification with representative reads of the market region so
both pre-M011 and M011 snapshots are checked against their own schema versions.
Use the existing explicit migration and `.wlbackup` workflow. No package format
change or new startup migration behavior is required.

## Acceptance criteria

1. A Ready user can record and inspect all four supported quote shapes, with
   exact E8 round trips, effective dates, optional source timestamps, UTC record
   times, and provenance. Bad inputs and out-of-scope identities are refused.
2. Same-slot revisions, withdrawals, same-key retries, and races preserve a
   single auditable chain and one receipt per successful command. Earlier
   quotes remain inspectable and attempts to mutate them through SQLite fail.
3. Dated valuations reproduce M010 quantities for the selected household or
   portfolio, including dated reversals and signed historical effects. Cash,
   direct FX, NAV, equity close, and gold bid with per-lot fineness reconcile
   to the reported line amounts and household minor-unit total.
4. Selection excludes later dates and makes day 7/day 8, stale FX, missing
   inputs, withdrawn quotes, unknown scopes, genuine zero, and partial or
   unavailable totals distinguishable in API and UI. Backfills and revisions
   change repeated results only as the declared effective-date rules allow.
5. Arithmetic is deterministic at midpoint and overflow boundaries. Read
   results use a consistent snapshot. Reads and observation writes leave Posted
   ledger, lot, and M010 evidence facts unchanged. Existing contract tests pass.
6. The loopback, Ready-only browser journey records an observation, inspects a
   correction, and reads complete and incomplete valuations with provenance.
   Maintenance modes expose none of these operations. Logging, caching, and
   outbound-request checks pass on synthetic data.
7. A disposable database upgrades from migration 010 and a fresh database
   initializes through the new chain. A verified backup restores to an isolated
   target and a fresh process reproduces valuation values, revision history,
   and replay results. EF model drift and the required repository checks pass.

## Test scenarios

Run the existing Domain suite as regression coverage. The new financial
invariants and normalized quote shapes are covered in Application.

### Application

- Inclusive dates, operating-day and UTC boundaries, date-only source input,
  backfill, revision selection, withdrawal fallback, and restored slots.
- Wrong units and FX direction, isolation across assets and FX currencies,
  stale price with fresh FX and the reverse, simultaneous missing legs, and no
  inferred substitute. Exercise complete, partial, unavailable, and empty cases.
- Cash identity, currency minor-unit digits 0/2/8, foreign security plus direct
  FX with no intermediate rounding, half-even ties of both signs, extreme
  values and overflow, signed and mixed-fineness gold, and unaffected Unknown
  cost. Derive holding scenarios from synthetic ledger history.

### Infrastructure

- Fresh initialization and migration 010 upgrade, schema/model agreement, exact
  integer/date/text mappings, migration-aware verifier checks, and no backfill.
- Direct SQLite attempts to violate kind/shape, household/date/series matching,
  immutable history, uniqueness, and foreign keys. Prove command and receipt
  atomicity, same-key and different-key concurrent writes with separate
  contexts, read snapshot consistency, and bounded index-backed lookup.
- Exercise verified pre-migration backup, migration, post-migration backup,
  isolated staging, and fresh-process readback and retries. Recheck ledger and
  reconciliation facts before and after migration and restore.

### API or UI

- Confirm exact JSON mapping, input limits, unsupported queries, cursor binding,
  replay/conflict mapping, cross-household isolation, and scope-too-large
  coverage with no partial total. Assert `Ready` gating, no-store responses,
  and sanitized diagnostics even on failures.
- Render Turkish-first missing/stale/partial and signed states, provenance as
  escaped text, exact units, and correction outcomes. Exercise the critical
  browser flow with local assets, keyboard controls, JavaScript disabled,
  narrow width, and the existing inventory regressions.

## Verification commands

Before implementation, establish the host-test baseline on a runner where
ASP.NET Core can access its test key ring and configured logging sinks. After
implementation, run the focused Application, Infrastructure, API, UI,
Operations, and browser scenarios above before the full checks. Name focused
filters as the suites are added. Build the browser test project and install
pinned Chromium as documented in the root README. Run the migration and
recovery drill using isolated paths and the existing commands in
[OPERATIONS.md](../OPERATIONS.md). Record the base and final commit, migration
IDs, test counts, and the criterion-to-test mapping in this milestone on
verification.

```powershell
dotnet tool restore
dotnet restore WealthLedger.slnx --verbosity minimal
dotnet build tests/WealthLedger.UI.BrowserTests/WealthLedger.UI.BrowserTests.csproj --no-restore --verbosity minimal
pwsh tests/WealthLedger.UI.BrowserTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test WealthLedger.slnx --no-restore --verbosity minimal
dotnet format WealthLedger.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet ef migrations has-pending-model-changes --project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --startup-project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --context WealthLedgerDbContext --no-build
```

## Documentation updates

- The acceptance record, ADR-011, ADR index, and delivery status record the
  approved scope.
- At verification, update `PROJECT_STATE.md` and the M011 roadmap entry. Record
  schema and indexing in `DATABASE_DESIGN.md`, composition in `ARCHITECTURE.md`,
  date and provenance in `DATA_CAPTURE.md`, and usage and transport examples
  in `UX_MVP.md` and the root `README.md`. Record the recovery proof and update
  `OPERATIONS.md` and `SECURITY_OPERATIONS.md` for the new data region.

## Suggested commit boundaries

1. `docs(m011): record accepted observation and provider boundary`
2. `feat(market-reference): persist and read immutable observations`
3. `feat(valuation): derive dated values from posted holdings and observations`
4. `feat(api): expose bounded market observation and valuation contracts`
5. `feat(ui): add local observation and dated valuation pages`
6. `test(m011): verify browser flow and disposable backup recovery`
7. `docs(state): record the verified M011 checkpoint`

Keep focused tests with their behavior changes. Start the implementation
sequence only after the owner records acceptance.

## Risks and rollback

- A quote-unit or FX-direction error can multiply a result incorrectly. Fixed
  series conventions, explicit units, provenance, and decimal-boundary tests
  make each factor checkable. Old but eligible observations are visible with
  their actual ages. The result documents the freshness and gold-mark limits.
- Historical reruns can differ after an eligible backfill or correction. Keep
  the immutable observations and their identities traceable. Each result
  declares its effective-date semantics and computation context.
- Bad migration constraints or a slow lookup can block Ready or valuation.
  Prove the 010 upgrade, verification of both schema versions, and keyset and
  as-of lookup plans before adoption. Stop the host for migration, verify a
  pre-migration backup, and follow the accepted isolated-stage and restore path
  with the matching prior application binary if recovery is needed. Preserve
  the superseded file and assess any writes made after the backup before an
  active replacement. Destructive schema downgrade is outside this plan.
- Manual source text can contain private material. Keep examples synthetic,
  bound and escape display text, and exclude it from diagnostics and backup
  manifests. The protected SQLite snapshot retains observation history.
