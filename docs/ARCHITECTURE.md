# WealthLedger Architecture

Status: Canonical architecture

Last distilled: 2026-12-25

## Dependency direction

    WealthLedger.UI ────────────────┐
                                    │
    WealthLedger.Api ───────────────┤
                                    ├──> WealthLedger.Application ──> WealthLedger.Domain
    WealthLedger.Operations ────────┤
                                    ▲
                                    │
    WealthLedger.Infrastructure ────┘

Domain has no outward dependency. Application depends on Domain. Infrastructure
implements Application ports and depends on both as needed. API, Operations,
and UI are delivery mechanisms; they do not create alternate financial-rule
paths. `WealthLedger.Api` is also the single local runtime composition root.

## Project responsibilities

### WealthLedger.Domain

Owns:

- financial value objects and exact arithmetic;
- asset vocabulary;
- transaction and lot aggregates;
- invariants that can be decided from aggregate state;
- deterministic lot-allocation behavior that does not require persistence;
- domain-specific exceptions.

Must not know:

- EF Core or SQLite;
- HTTP or transport DTOs;
- user-interface frameworks;
- market-data provider protocols;
- LLM or agent libraries.

### WealthLedger.Application

Owns:

- use-case orchestration;
- repository and query ports shaped around use cases;
- transaction boundaries;
- cross-aggregate validation requiring persisted history;
- authorization/policy hooks when introduced;
- DTOs/results for callers;
- deterministic query and calculation services;
- narrow local-data operation ports and orchestration results that contain no
  filesystem, SQLite, EF, HTTP, archive, or console implementation detail.

Examples of appropriate use cases:

- record a contribution;
- record a purchase and create its lots;
- reverse a posted transaction after dependency validation;
- query positions by portfolio/account/asset;
- reconcile recorded holdings with an external statement.

Avoid a generic command bus or generic service layer. A use case may be an ordinary class with an explicit method.

### WealthLedger.Infrastructure

Owns:

- WealthLedgerDbContext;
- EF Core entity configurations and value conversions;
- SQLite migration SQL, constraints, indexes, and triggers;
- repository/query implementations;
- canonical local-data path validation and exclusive process ownership;
- SQLite integrity/compatibility inspection and explicit EF migration mechanics;
- online backup, bounded archive verification, filesystem staging, journal
  normalization, active replacement, and rollback mechanics;
- external provider implementations introduced in later milestones;
- rebuildable read-model persistence if later justified.

Persistence needs do not dictate public Domain mutation APIs. Use explicit EF configuration, private fields/constructors, and tested materialization.

### WealthLedger.Api

Owns:

- Minimal API endpoints and route grouping;
- the single ASP.NET Core loopback host and startup-mode composition;
- Razor Pages registration and fail-closed page mapping for the UI assembly;
- authentication/authorization wiring when introduced;
- request validation at the transport boundary;
- mapping between API contracts and Application requests/results;
- error-to-HTTP translation.

The API does not expose EF entities and does not contain portfolio mathematics.

Normal API/UI hosting is loopback-only. Before mapping routes, startup derives
exactly one of `Blocked`, `StorageUninitialized`, `WorkspaceUninitialized`,
`InitialBackupRequired`, or `Ready` without holding database ownership. Only a
`Ready` host then acquires the same authoritative ownership used by lifecycle
operations and retains it for the process lifetime. A failed acquisition becomes
`Blocked`. Startup never invokes EF migration APIs and exposes no browser backup
selection, restore, file-browser, migration, path override, or SQL endpoint.

### WealthLedger.Operations

Owns:

- parsing the seven accepted local lifecycle commands;
- composition of the focused Application local-data use cases;
- privacy-safe text output and stable numeric exit categories;
- cancellation wiring for the console process.

It accepts no caller-supplied SQL. Filesystem, archive, SQLite, locking, backup,
restore, and migration work remains in Infrastructure. Destructive active
replacement requires the literal `--confirm-replace-active` option and still
passes through Application orchestration and Infrastructure safety checks.

### WealthLedger.UI

`WealthLedger.UI` is the server-rendered Razor Class Library accepted by ADR-008.
It owns PageModels, Razor views, layouts, neutral Turkish-first resources, local
CSS and progressive enhancement, and exact presentation of Application results.
It references Application only: it does not reference Infrastructure, EF Core,
SQLite, Minimal API transport contracts, or endpoint implementations, and it
does not call the co-hosted JSON API over HTTP.

PageModels map human input and Application results but do not perform accounting
arithmetic or persistence. Exact money, E8 quantity, unit price, dates,
timestamps, and stable codes pass through the shared UI value presenter. Unknown,
Not applicable, recorded Zero, and unavailable values remain distinct.

Every Razor Page declares its accepted startup mode and whether it supports
POST. A centralized convention and middleware deny undeclared or mode-
inappropriate pages. Setup mutations and the Ready pages that record, correct
or reconcile are antiforgery-protected and use Post/Redirect/Get; every other
Ready page is a read-only GET. All required assets are local, and the UI emits
the restrictive CSP and related security headers recorded by ADR-008. See
ADR-008 for the accepted topology and rejected alternatives.

### Future agent integration

A future agent integration may:

- query curated read models;
- explain portfolio state;
- propose a validated plan;
- prepare a draft command for review.

It may not write SQLite directly, post silently, or replace deterministic allocation/cost-basis logic.

## Aggregate model

    LedgerTransaction
    ├── TransactionEntry
    ├── TransactionCostComponent
    ├── CashFlowDetail
    └── PhysicalGoldTradeDetail

    AssetLot
    ├── LotEntryAllocation
    │   └── PhysicalGoldLotAllocationDetail
    └── PhysicalGoldLotDetail

LedgerTransaction protects the lifecycle and economic consistency of one event.

AssetLot protects acquisition lineage, signed allocation history, and the non-negative quantity invariant.

Asset, Household, HouseholdMember, Institution, Portfolio, and Account are master entities. Their precise aggregate grouping should follow the implemented Domain and use cases; do not invent child repositories merely because they map to tables.

## Repository boundaries

Repository ports belong in Application unless a concrete Domain service genuinely requires one. Prefer narrow capabilities, for example:

- load a transaction with its children for posting/reversal;
- determine whether an original transaction was already reversed;
- load open lots for one asset in FIFO order;
- save a transaction and related lot changes atomically;
- query derived positions;
- page current master display context or recent Posted effects;
- validate one household-safe position scope.

Do not expose IQueryable outside Infrastructure. Do not make one IRepository of T abstraction cover unrelated aggregate semantics.

Transaction posting and its associated lot changes must be committed atomically.

## Write flow

    API request or accepted page POST
        ↓
    transport validation and explicit mapping
        ↓
    Application use case
        ↓
    load required aggregates/history
        ↓
    Domain operations and validation
        ↓
    persist one atomic unit of work
        ↓
    return stable Application result

Database constraints form a second safety layer. They do not replace Domain and Application validation, and exceptions from raw SQLite should be translated at the Infrastructure/Application boundary.

M006 added no Ready-mode UI write path: its only browser writes were bounded
first-run storage creation, atomic core setup, and creation of one new immutable
verified backup generation. Each calls the existing Application operation
directly through dependency injection and acquires lifecycle ownership only for
that request. Later milestones added Ready-mode page writes for ledger
recording and reversal, evidence and reconciliation, and market observations.
They call the same Application use cases as the API, under the ownership the
`Ready` host already holds. Migration, restore, active replacement, and
arbitrary path selection remain outside the browser.

## Read flow

Derived queries may read normalized tables efficiently without rehydrating aggregates when no domain mutation occurs.

    normalized posted ledger facts
        ↓
    deterministic query/projection
        ↓
    position, cost basis, value, performance, or allocation result

M005 navigation follows the same inward boundary without creating a
materialized read model:

    API page/filter text
        ↓
    Application validation and scoped versioned cursor
        ↓
    narrow Application read port
        ↓
    bounded Infrastructure AsNoTracking projection
        ↓
    stable current-display or exact ledger-effect result

Household predicates remain in SQLite. Cursor content selects only a frozen
keyset shape; it never supplies a column name, SQL fragment, or free-form
predicate. The recent ledger projection batches effects for the bounded page
rather than resolving each transaction or master row separately.

The verified M006 UI read flow is:

    Razor PageModel
        ↓
    focused Application use case/query
        ↓
    narrow Application read port
        ↓
    bounded Infrastructure projection
        ↓
    Application result
        ↓
    exact UI presenter and encoded Razor view

Today, Ledger, transaction explanation, and Settings derive their state on each
request. They create no UI cache, session authority, browser storage, or
materialized balance. Transaction explanation composes M003 facts with current
M005 display labels in bounded queries; those labels are visibly current context,
not source-time history.

The M011 dated valuation reads several stores for one result, so it adds a
snapshot and separates loading from arithmetic:

    household or portfolio, and one date
        ↓
    Application: refuse a future date, open one read snapshot
        ↓
    scope currency → M010 as-of positions and gold lots → selected observations
        ↓
    close the snapshot
        ↓
    exact calculation without a store or a clock
        ↓
    signed lines, issue codes, completeness, and nullable sums

- `IReadSnapshot` is an Application port. Infrastructure holds one deferred
  SQLite read transaction on the scope's `DbContext`, so every store of that
  scope sees the same committed state. It takes no write lock, but in DELETE
  journal mode, which a restored database uses, another connection's commit
  waits until the snapshot ends. A nested call joins the open snapshot, so a
  later slice can value several dates, or add other reads, inside one.
- Holdings come from the M010 inventory derivation, never from a second query
  over ledger entries. Gold fine weight is summed over the lots held in the
  selected scope, and those lots must explain every gold position exactly.
- The observation store owns the selection of the latest eligible revision. The
  calculation refuses an observation of another household, a later date, or a
  series no line needs, and a second one for the same series.
- The calculation keeps each line as one exact fraction of unbounded integers
  and rounds it once, midpoint-to-even, to household minor units. The total is
  the sum of the rounded lines. `MethodCode` and `FreshnessPolicyCode` version
  the two rule sets.
- A missing or stale observation is an ordinary result with an issue code. An
  unknown scope, a future date, more than 500 lines, contradictory stored
  input, and overflow are errors without any sum.

Nothing derived is stored.

A later materialized read model is allowed only when:

- it is clearly non-authoritative;
- it can be rebuilt from source facts;
- update/rebuild semantics are tested;
- callers cannot mistake it for ledger truth.

## Cross-aggregate invariants

Some rules require persisted context and therefore cannot live entirely inside one aggregate:

- an original transaction can have at most one reversal;
- an acquisition cannot be fully reversed while later effective lot allocations depend on it;
- all lots used by a lot-tracked entry must reconcile exactly to that entry;
- account, portfolio, and transaction must belong to the same household;
- a lot and its allocated entry must reference the same asset;
- internal transfer entries must net to zero by asset.

Enforce these in Application orchestration and, where feasible, again with unique indexes, foreign keys, checks, or SQLite triggers.

## Value and identity strategy

Entity identity uses Guid. Do not introduce a separate strong-ID value type for every entity unless a demonstrated benefit outweighs mapping and API noise.

Financial semantics use strong value objects:

- CurrencyCode;
- Money;
- Quantity;
- QuantityDelta;
- UnitPrice;
- BasisPoints;
- Fineness;
- CostBasis.

Invalid-default-sensitive value objects such as CurrencyCode, Money, UnitPrice, and Fineness are reference records/classes in the reported Domain design. Zero-valid types such as Quantity, QuantityDelta, and BasisPoints may remain value types.

## Failure and concurrency

Domain-rule failures should be explicit and stable enough for Application/API translation.

SQLite writes must use transactions. M004 adds one local, adjacent,
cross-process ownership lock for the authoritative database: the API holds it
during normal write service, while initialize, backup creation, migration, and
active replacement require exclusive lifecycle ownership. The open exclusive
file handle is authoritative; an unlocked stale marker is not. This is not a
distributed lock or remote multi-writer design.

## Testing layers

Domain tests exercise value objects, aggregate transitions, transaction semantics, lot allocation, FIFO behavior, reversal creation, and invalid states.

Application tests exercise use-case orchestration and cross-aggregate rules.

Integration tests use real SQLite to verify mappings, constraints, triggers, transactions, and derived queries. Do not rely only on EF's in-memory provider for SQLite behavior.

API tests cover transport mapping and status/error behavior after the first slice exists.

UI tests cover exact formatting, stable-code/resource completeness, dependency
direction, semantic markup, input labeling, validation focus, local assets,
responsive/focus CSS, and reduced-motion/forced-color rules. API-host tests cover
startup-mode route exposure, first-run mutation safety, Ready rendering, security
headers, and privacy-safe responses and logs against isolated SQLite files.

Operations tests use unique temporary directories and real processes to verify
path independence, ownership collisions, stable CLI parsing/exits, WAL and
rollback-journal backups, hostile archives, isolated restore, active rollback,
pre-migration protection, restart/readback, and privacy-safe diagnostics.

The Playwright xUnit suite starts real loopback host processes on ephemeral
ports and verifies the restart-delimited first run, Ready navigation and the
opening, trade, reconciliation, observation and valuation workflows in
Chromium. It includes JavaScript-disabled and keyboard-only journeys, narrow and
desktop reflow, rejects all non-loopback requests, and proves browser, process,
and synthetic-file cleanup. Browser installation is an explicit prerequisite,
not a side effect of the test run.

## Fund-trade composition (M008)

Fund trades follow the same inward dependency rule as every other slice.

- Domain owns the arithmetic: scope-aware FIFO planning over
  `ScopedLotCandidate`, ADR-009 realized-cost apportionment, the
  midpoint-to-even integer division both depend on, the price-implied amount,
  and the bounded Fund cost vocabulary.
- Application owns the workflow: previews that write nothing, the cash and
  cost equations, provenance and date rules, canonical cost ordering,
  fingerprints, and the reviewed-plan contract.
- Infrastructure owns atomicity: fund trades commit through the existing
  posting store, which re-checks the reviewed plan and the resulting cash
  position inside the same write transaction that persists the trade.
- API and UI own transport and presentation only. UI page models call
  Application directly and never call the co-hosted JSON API.

Plan freshness is deliberately an Application concern. A database trigger has
no knowledge of what a user was shown, so it cannot judge whether a plan is
stale; what the database guarantees is that quantity never goes negative and
that the posted shape matches the accepted contract.

## Physical-gold composition (M009)

Physical gold uses the same inward dependency direction while preserving facts
that cannot be represented by generic quantity alone.

- Domain owns exact gross raw-E8 quantity, immutable fineness, derived fine
  weight, signed whole-piece movement, physical activity cost rules, exact
  reversal construction, and ADR-009 realized-cost apportionment over selected
  gross allocations. Gross and pieces remain independent facts.
- Application owns reference/account compatibility, purchase economics,
  explicit sale and transfer selection, canonical fingerprints, stale-plan
  review, command replay, and completeness-aware verification. It never
  substitutes Fund FIFO for a physical selection.
- Infrastructure persists the transaction and acquisition aggregates,
  allocation piece details, optional counterparty trade detail, command
  receipt, and final posting in one SQLite transaction. The write transaction
  re-derives source-custody gross and pieces before accepting a reviewed sale
  or transfer.
- Migration 008 preflights and backfills only provable M007 history, dispatches
  Buy/Sell validation by principal asset family, protects both global and
  custody-scoped availability, and retains the corrected M008 Fund guard as a
  separate contract.
- API exposes exact versioned transport contracts and stable sanitized errors.
  Razor PageModels call Application directly; they do not loop back through the
  co-hosted JSON API. Both boundaries remain Ready-only and loopback-only.

Fund and physical-gold verification are intentionally separate read contracts:
each rejects the other asset family. Receipts rebuild from persisted facts
before any reference or custody re-evaluation, so an equivalent retry returns
the original result even when later history changed current choices. Posted
correction is always an exact immutable reversal followed, when needed, by a
separate normal reviewed command.

The real-browser layer covers the complete purchase, selected sale, custody
transfer, reversal/replacement, replay, and restart sequence with JavaScript
disabled and keyboard-only variants. The recovery layer verifies a disposable
backup independently, stages it to a separate database, and reads exact M009
facts from a fresh process; neither layer retains household data or artifacts.

## Market observation composition (M011)

Market observations are reference evidence beside the ledger, as ADR-011
accepts. The dated valuation that reads them is described under "Read flow".

- Domain owns the series, quote, source and revision shapes: which unit and
  identity each series takes, positive E8 values, a bid not above its ask, and
  a chain that stays inside one household, series and date.
- Application owns the record, replace and withdraw commands, their versioned
  fingerprints, the future-date and source-instant rules, and the history
  cursor. A receipt is looked up before any clock or current-revision check, so
  an equivalent retry returns its first revision after later ones.
- Infrastructure commits one revision and its receipt in one SQLite
  transaction and is the final authority on concurrent writers. It writes no
  ledger, lot, evidence or reconciliation row.
- API and Razor PageModels call the same use cases as peers. Both are
  Ready-only, and every response is `no-store`.

Capture is manual. No port, adapter or configuration for a market data provider
exists, and no project makes an outbound request. A later provider adapter would
translate into the same commands.
