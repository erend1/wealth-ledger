# WealthLedger Security and Operations Requirements

Status: Accepted operational requirements

Last reviewed: 2026-10-30

## Purpose

WealthLedger is intended to hold private, long-lived household financial
records. Correct Domain logic is insufficient if the live database can be
committed accidentally, exposed over a network, corrupted during backup, or
lost with one workstation.

This document defines required outcomes. The boundary sections below describe
what is implemented: a bounded local-data baseline, a loopback browser surface,
and controlled write workflows on that same loopback host. Later requirements
remain explicit rather than being implied by those sections. Verified
repository reality remains in `PROJECT_STATE.md`, and the operator procedure is
in `OPERATIONS.md`.

## Implemented M004 baseline

As verified for M004 on 2026-09-02:

- the authoritative SQLite path resolves absolutely below the per-user local
  application-data directory unless an equally validated absolute override is
  supplied;
- live databases, SQLite companions, operation locks, restore stages, and
  `.wlbackup` packages are ignored by source control;
- the API binds only to accepted loopback addresses, owns the database for its
  lifetime, validates compatibility, and never migrates at startup;
- the explicit operations CLI initializes, reports status, creates and verifies
  SQLite-consistent backups, stages restores, replaces the active database with
  rollback protection, and migrates only after a verified pre-migration backup;
- path ownership, package integrity, schema compatibility, representative
  ledger reads, and privacy-safe failures are enforced with fail-closed tests;
- application backup packages are explicitly plaintext. Operators must confirm
  external destination separation and encryption rather than treating a digest
  as confidentiality or authenticity.

Amended on 2026-09-03 under M006 authorization: local protection readiness now
requires a verified package proved to belong to the configured live database.
Packages created before this behaviour carry no lineage; they remain valid and
restorable but no longer count as protection, so one new backup is required
after upgrading. See `OPERATIONS.md` for the operator procedure.

## Implemented M006 local UI boundary

As verified for M006 on 2026-09-08, the single loopback host derives one static
startup mode before route mapping. A centralized fail-closed page convention
denies every undeclared or mode-inappropriate Razor Page:

| Startup mode | Browser surface | Mutation boundary |
|---|---|---|
| `Blocked` | `GET /blocked` | None; normal API and setup routes are not mapped |
| `StorageUninitialized` | `GET /setup`, `GET /setup/storage` | `POST /setup/storage` creates only a missing configured-safe database |
| `WorkspaceUninitialized` | `GET /setup`, `GET /setup/workspace` | `POST /setup/workspace` performs atomic core setup; the legacy JSON setup route is available only when separately enabled |
| `InitialBackupRequired` | `GET /setup`, `GET /setup/backup`, `GET /setup/complete` | `POST /setup/backup` creates and verifies one new immutable generation |
| `Ready` | Today, Ledger, Assets with market observations and dated valuation, Reconcile, read-only Settings, the opening-balance, contribution, Fund and physical-gold workflows under `/record`, and accepted normal JSON routes | Page POSTs exist only on Record, Reconcile and market observation pages and require antiforgery; JSON writes use only the accepted `Ready` routes; every setup route returns 404 |

The `Ready` row was updated on 2026-12-27, after that verification, to include
the pages added since.

Only `Ready` retains process-lifetime database ownership. Setup mutations call
the existing Application operation directly and acquire exclusive ownership for
that request only. They are POST-only, require ASP.NET Core antiforgery, use
Post/Redirect/Get, and reconstruct success or retry state from persisted
Application/M004 facts. The antiforgery cookie is not authoritative wizard
state; the UI uses no session, TempData, local storage, or browser cache as a
readiness source.

Every page and static RCL asset carries `X-Content-Type-Options: nosniff` and the
accepted restrictive Content Security Policy; pages additionally carry
`X-Frame-Options: DENY` and `Referrer-Policy: no-referrer`. Runtime assets are
local. Browser tests fail on any attempted non-loopback HTTP(S) request, and the
critical journeys pass with JavaScript disabled.

Routine page and startup logs contain stable route/mode/outcome categories, not
master names, notes, references, exact financial markers, resolved paths, raw
requests, cursor payloads, SQL, connection strings, EF/SQLite internals, or stack
traces. Resolved local paths are rendered only on the accepted setup review and
data-safety screens. Error pages use localized, non-disclosing guidance.

## Implemented M007 opening-write boundary

As verified on 2026-09-11, only a process that selected `Ready` maps the M007
opening UI and JSON adapters. Razor Page handlers call the shared Application
use cases directly rather than making HTTP calls to the co-hosted API. Every UI
POST requires ASP.NET Core antiforgery; the financial post additionally uses a
server-generated idempotency key and Post/Redirect/Get receipt navigation.

The command is limited to one household/portfolio/account/asset/as-of scope.
Missing Currency, Institution, Account, or Asset references can be created only
through narrow stable-code create-and-use commands; there is no generic edit,
delete, archive, or reactivate surface. Reference creation cannot create a
holding and financial review is non-mutating.

Application preflight and the M007 SQLite posting trigger both enforce active,
household-consistent references, the accepted account/asset matrix, exact lot
allocation, and the absence of price, cash-flow, balancing, and transaction-cost
facts. The trigger is the final authority for concurrent semantic duplicates
and prior effective scope history. Transaction, entry, all lots, gold details,
allocations, receipt, and Posted transition commit in one SQLite transaction.

Receipts reconstruct their result from persisted ledger history and compare it
with the derived scoped position. A mistake uses the existing M003 reversal
command; no UI or API endpoint edits or deletes a Posted graph. Downstream lot
dependencies remain blockers, and a corrected replacement is a new command.

M007 tests and the retained synthetic operational run inspect validation,
Problem Details, captured logs, browser console/network signals, and generated
artifacts. Entered quantity, note, reference, hallmark/certificate, idempotency
key, request body, SQL, storage internals, and stack traces are absent from
routine logs and errors. Browser tests make no external request and generate no
screenshot or trace by default.

## M010 evidence storage boundary

M010 adds evidence and reconciliation as Application use cases with SQLite
storage. Ready-only loopback JSON routes (see "M010 HTTP boundary" below) and
the Reconcile pages (see "M010 pages" below) expose them.

- Retained evidence files are BLOBs inside the same SQLite database, never a
  sidecar directory. The M004 `.wlbackup` package therefore captures evidence
  and ledger in one consistent snapshot, and a real-SQLite test proves that
  create, verify and stage carry the bytes, digests, links and supersession.
  Packages stay plaintext, so retained statements and receipts are exactly as
  private as the database: destination separation and encryption remain
  operator responsibilities.
- Only PDF, PNG, JPEG, UTF-8 text and CSV files of at most 10 MiB are retained.
  The extension and the content signature must match the declared type, and
  text that opens with markup is refused, so SVG, HTML, script, executable,
  Office macro and other binary content is rejected before persistence. Only a
  sanitized last segment of the file name is kept.
- Trusted code computes the SHA-256 and length from the retained bytes. Reading
  bytes for a download recomputes both and re-applies the format rules, and
  fails closed with a stable integrity error when anything no longer matches,
  including rows written outside the Application.
- Evidence rows, retry receipts included, are insert-only in SQLite. There is
  no delete workflow. A
  retention or privacy deletion policy must first account for backup
  generations and audit links, and is not part of M010.
- Evidence errors carry stable codes and messages that never echo labels,
  references, notes, file names, digests, content or master names. Evidence
  commands and attachment carriers also hide their content from `ToString()`.
- Evidence observations, reconciliation runs, items and resolutions live in the
  same SQLite file and are insert-only. A real-SQLite test proves that create,
  verify and stage carry them, and that the staged copy re-derives the same
  ledger side. Observed and ledger quantities and resolution explanations are
  household financial facts with the same privacy as the ledger.
- Reconciliation errors carry stable codes and messages that never echo
  observed or ledger quantities, differences, explanations or master names.
  Reconciliation commands, observation inputs and read models hide their
  content from `ToString()`.
- Recording observations and running or resolving a reconciliation writes no
  ledger row; a real-SQLite test compares every ledger table before and after.

### M010 HTTP boundary

Only a `Ready` process maps the M010 search, inventory, evidence and
reconciliation routes. They carry the rules only an HTTP surface can:

- A retained file arrives only through the dedicated multipart upload route,
  never as base64 in JSON, and leaves only through the explicit download route.
  Metadata reads return the file name, type, length and SHA-256, never bytes.
- Downloads are `Content-Disposition: attachment` with
  `X-Content-Type-Options: nosniff`, `Cache-Control: no-store` and
  `Content-Security-Policy: default-src 'none'; sandbox`, so the browser never
  renders, runs, frames or caches a retained file.
- The upload body is read through a fixed bound of 10 MiB plus 64 KiB whether
  or not it declares a length, and JSON command bodies through 64 KiB. Larger
  bodies are refused with 413 before anything is stored. The file part's
  declared content type selects the retained format; the attachment policy
  still checks extension and content.
- Upload, evidence record and reconciliation run commands require an
  `Idempotency-Key` header, and JSON commands require a JSON content type. A
  cross-site page can set neither without a CORS preflight, which the host
  never grants, so a hostile page cannot post evidence to the loopback API.
- Query strings and bodies are strictly shaped: an unsupported parameter or
  member, a repeated single value or a malformed identity, date or code is a
  stable 400 before any query or write. Every error is a sanitized problem with
  a stable code.
- Each M010 request writes one log line with the route template, outcome,
  status, stable code, item count, size class and duration. An attachment
  whose stored bytes no longer match their digest logs as `FAILED` at Warning,
  and a client that disconnects logs as `CANCELLED`. A real-host test drives
  every M010 route template through a success and a refusal, checks a line
  for each, and proves the log holds no
  identities, idempotency keys, cursors, labels, notes, references, file
  names, digests, bytes, master names, quantities, paths, SQL or stack traces.

### M010 pages

The Ledger, Assets and Reconcile pages run in the same `Ready` host and call the
Application use cases directly, as ADR-008 accepts; they never call the JSON
routes.

- Every Reconcile POST requires antiforgery. Evidence capture, a run and a
  rerun carry a page-issued retry key, so a double submit returns the first
  result.
- The evidence form reads its request through the same 10 MiB plus 64 KiB
  bound and the same attachment policy as the upload route. A retained file
  leaves only through the evidence page's explicit download, with the same
  attachment, `nosniff`, `no-store` and sandbox headers; no page embeds,
  frames or previews it.
- Page failures are sanitized messages keyed by stable codes. They never echo
  input, cursors, SQL or paths, and host tests check that page logs hold no
  labels, notes, references, file names or digests.
- One real-Chromium journey records evidence with an in-memory synthetic file
  and reconciles it. It makes only loopback requests, deletes its one download
  at once, and leaves no screenshot, trace, download, database or backup
  behind. Its host output holds no database or backup path, label,
  reference, file name, explanation, digest or SQL.

### M010 recovery evidence

A process test records evidence with a retained PDF, links, observations, a
run and a documented exception through the HTTP API of a live `Ready` host. It
then creates and independently verifies a `.wlbackup`, stages it to a separate
target, and starts a fresh host over the staged copy. Every M010 read route,
including ledger search and position and lot inventory, returns exactly what
the live host served, and the downloaded file keeps its length, SHA-256,
attachment disposition and `nosniff` header. Once each host has exited, its
output holds no path under the test root, household text, references, file
name, digest, retry key or SQL. A real-SQLite test also proves that migrations
009 and 010 can be removed and applied again over M009 history without
changing any pre-M010 schema object, ledger row or derivation, and that the
M009 physical-gold piece guard still refuses throughout.

## M011 market observation storage boundary

M011 adds manual market observations as Application use cases with SQLite
storage. Ready-only loopback JSON routes and pages (see "M011 HTTP boundary" and
"M011 pages" below) expose them, and nothing contacts a market data provider.

- Observations and their retry receipts live in the same SQLite file as the
  ledger, so the `.wlbackup` package carries them. A real-SQLite test proves
  that create, verify and stage keep every revision, and that a retry against
  the staged copy finds its original receipt. Packages stay plaintext.
- Both tables are insert-only in SQLite. A correction or withdrawal is a new
  revision; there is no delete workflow.
- Database verification reads a representative observation wherever migration
  011 is applied, also when the ledger is empty, and fails closed on a stored
  revision it cannot read.
- Source labels, references and reasons are operator text and can contain
  private material. Observation errors carry stable codes and messages that
  never echo them or a quote, and commands and read models hide their content
  from `ToString()`.
- Observation commands write no ledger, evidence or reconciliation row. A
  real-SQLite test compares every other table before and after each command.

### M011 HTTP boundary

Only a `Ready` process maps the market observation and dated valuation routes.

- Every response of these routes is `Cache-Control: no-store`, errors included.
  The header is applied as the response starts, so a problem written by the
  exception handler keeps it.
- Both writes require an `Idempotency-Key` header and a JSON content type, and
  read their body through the same 64 KiB bound as the M010 commands. As there,
  a cross-site page can set neither without a CORS preflight, which the host
  never grants.
- Query strings and bodies are strictly shaped, and a source instant without an
  offset is refused. URLs carry only identities, codes, dates and cursors;
  source text and reasons travel in the body.
- Another household's observation or portfolio gets the same answer as an
  unknown one.
- Stored data that cannot be read or trusted returns a stable operational code
  and no sum or line. The problem never names the table, code or SQL behind it.
- Each request writes the same kind of log line as M010, under its own `M011`
  name. A stored-data failure logs as `FAILED` at Warning. A real-host test
  drives every route template through a success and a refusal, and proves the
  log holds no identities, retry keys, cursors, quotes, sources, reasons,
  quantities, amounts, paths, SQL or stack traces.
- The host also silences Entity Framework's own connection, query and save
  error lines for every route, because they repeat the raw exception, a stored
  value or the database path. Tests damage the database and prove that only the
  sanitized `FAILED` line remains.

### M011 pages

The observation and valuation pages run in the same `Ready` host and call the
Application use cases directly, never the JSON routes.

- Every response of these pages is `no-store`, including refusals and the 404
  of another startup mode.
- Every POST requires antiforgery and carries a page-issued retry key. Replacing
  and withdrawing each have their own key.
- URLs carry only identities, series codes, dates and cursors. Source text,
  reasons and prices travel in the form body.
- Source text is encoded wherever it is shown. Failures are sanitized messages
  keyed by stable codes, and host tests check that page logs hold no source
  text, reason or price.
- Two real-Chromium journeys record, correct and value observations. They make
  only loopback requests and leave no screenshot, trace, database or backup
  behind, and the one with JavaScript finds local and session storage empty.
  Their host output holds no database or backup path, source text, reason,
  checked price or total, or SQL.

### M011 recovery evidence

A process test starts from a synthetic database at migration 010 that holds
cash, foreign cash, fund, equity and gold positions, a purchase commission, a
reversed sale and a reconciled statement with a retained file. The test first
checks that no table is empty. It uses the real operations program and host
throughout:

1. `database migrate` creates one pre-migration package first. The package
   verifies as `MigrationRequired`, and its staged copy holds the original rows
   and no market table.
2. The migrated host records all four series, a replacement and a withdrawal,
   and derives complete, partial and unavailable valuations.
3. `backup create`, `backup verify` and `restore stage` produce an isolated
   copy, and a fresh host over it serves the same revisions, valuations,
   inventory, evidence and reconciliation run. Every retry returns its original
   revision and writes nothing, and a changed payload or a stale revision is
   still refused.

Every row outside the market tables and the migration history, including
posted, cost, lot, evidence, reconciliation and receipt rows, is equal before
the migration, after it, after the observations and after the restore. The
restored copy still refuses to update an observation or a posted entry. Neither
program's output holds household text, sources, reasons, retry keys, the
checked quotes and amounts, or SQL, and the host prints no path under the test
root. The operations commands print the database and package paths by design.

## Remaining operational boundaries

The application does not implement application-managed encryption, authentication,
authorization, remote access, a remote/off-site provider, automatic scheduling
or retention deletion, or governed exports. Full-disk/destination
encryption, recovery-key custody, physical separation, cadence, and restore
drills remain operator responsibilities. Real household data must not rely on
the repository, a single workstation, or one untested package as its only
protection.

## Initial threat model

The first operating model must consider:

- accidental Git commit of live data or backups;
- loss, theft, or compromise of the workstation;
- a damaged database or failed migration;
- an incomplete copy while SQLite WAL activity is present;
- accidental duplicate submission;
- unintended LAN or internet exposure;
- setup or administrative endpoints remaining enabled;
- sensitive data in logs, screenshots, crash reports, exports, or agent prompts;
- a malicious or mistaken direct write that bypasses Application invariants;
- loss of the only decryption key or backup credential.

The initial model does not assume hostile cloud multi-tenancy. Such a deployment
requires a separate security design and milestone.

## Operational requirements

### OPS-001: Explicit live-data directory

Normal operation must resolve the live database to an explicit per-user data
directory outside the source repository and build output. Startup must display
or diagnostically expose the resolved path without logging private contents.

Relative repository-root storage may remain available only for tests or an
explicit development profile.

M004 satisfies this requirement for normal API and operations composition.
Tests use explicit, unique synthetic roots and never relax normal path policy.

### OPS-002: Source-control protection

Repository ignore rules must cover at least:

```text
*.db
*.db-wal
*.db-shm
*.sqlite
*.sqlite-wal
*.sqlite-shm
```

Backup and export extensions chosen later must also be ignored. A verification
test or documented check should prove that a representative live-data file is
not tracked.

Ignore rules reduce mistakes; they do not replace placing live data outside the
repository.

M004 also ignores rollback journals, `.sqlite3` companions, `.wlbackup`,
`.wlrestore`, and `.wloperation.lock` artifacts and verifies the patterns with
repository-protection checks.

### OPS-003: Local exposure policy

The initial API/UI host must bind only to the intended local interface unless a
different deployment is explicitly accepted. Development launch settings must
not become the security boundary.

Remote access, reverse proxies, shared-machine use, and multi-user access
require an accepted authentication, authorization, and transport-security
design.

M004 implements loopback-only validation for tracked settings, environment
overrides, and process startup. M006 serves its UI from that same host and does
not relax the policy. A wildcard, LAN, reverse-proxy, or home-server deployment
remains unsupported: loopback binding is not authentication, and remote access
requires a new accepted threat model, authentication/authorization design,
transport policy, milestone, and ADR.

### OPS-004: Setup and migration control

One-time setup remains disabled during normal operation. Database migration is
an explicit, observable operation with a pre-migration backup and a documented
failure path. A normal application restart must not silently recreate master
data or discard a failed database.

M004 implements explicit initialization and migration commands. M006 permits
only create-only database initialization from the browser when startup has
already classified the configured path as `StorageUninitialized`; it cannot
migrate, restore, replace, select, or override storage. `Ready` startup acquires
ownership and validates readiness but neither creates nor migrates the database.

### OPS-005: Consistent backup

A backup operation must use a SQLite-safe mechanism such as the supported
backup API or an equivalently tested process. It must not assume that copying
only the main file is consistent while WAL activity is possible.

Each backup records or exposes:

- creation timestamp;
- source database identity or schema version;
- application version when available;
- integrity-check result;
- destination;
- encryption state;
- verification status.

M004 uses SQLite's online backup API, verifies a standalone snapshot before and
after packaging, and publishes a new immutable generation atomically. The
versioned manifest records operational metadata only.

M006 reuses that exact Application operation for the required initial backup.
The browser cannot choose a file or destination, and a failed verification
publishes no final-looking package. Completion requires a verified generation
whose workspace binding is `Matched`; the M004 separation/encryption
acknowledgements remain operator attestations rather than a shell-readiness gate.

As of 2026-09-03 both branches of the source-identity requirement are
satisfied. Every database carries a random opaque workspace identity, and each
package records the identity of the database it was taken from. Verification
requires the recorded value to agree with the identity inside the snapshot, so
the manifest — which lies outside the snapshot digest — cannot claim a lineage
its snapshot does not have.

A package is protection for a live database only when that identity matches.
This closes a gap in the original M004 implementation, where any valid package
in the configured directory satisfied the protection check regardless of which
database it came from. The identity is random and opaque; it carries no
household, account, asset, transaction, or other private value.

### OPS-006: Restore verification

Restore always targets an explicit path and never overwrites the only working
copy without a recoverable pre-restore backup. The workflow must:

1. validate the backup package;
2. restore to an isolated target;
3. open it with foreign keys enabled;
4. run SQLite integrity and application compatibility checks;
5. prove representative ledger queries;
6. require explicit confirmation before replacing the active database.

A backup is not trusted until this workflow has succeeded at least once.

M004 implements both isolated staging and confirmed active replacement. Active
replacement first creates a verified pre-restore generation, stages on the same
filesystem, preserves the superseded database, and rolls back a failed
promotion check.

### OPS-007: Multiple recoverable copies

The operating guide should recommend at least three recoverable copies across
two storage media with one copy separated from the primary workstation. The
exact destination may be encrypted removable storage, an encrypted backup
service, or another accepted medium.

Synchronization is not automatically a backup. Deletion or corruption that
replicates immediately must not erase every recoverable version.

`OPERATIONS.md` carries this recommendation and requires operators to confirm
destination separation. The application does not provision, upload, schedule, or
prune copies.

### OPS-008: Encryption decision

Before real data is broadly used, the household must make an explicit decision
about:

- full-disk encryption reliance;
- database or backup encryption;
- key and recovery-material custody;
- consequences of forgotten credentials;
- whether any external backup provider can read plaintext.

Do not introduce custom cryptography. Use established platform or library
mechanisms only after a concrete design is accepted and tested.

The accepted M004 decision is `PLAINTEXT` at the application-package layer,
with explicit operator confirmation of established external encryption and
recovery-key custody. Application-managed database or package encryption is
deferred; a SHA-256 digest provides corruption detection, not authenticity or
confidentiality.

### OPS-009: Secrets and configuration

Connection strings containing secrets, provider credentials, encryption keys,
and backup credentials must use supported configuration or secret storage and
must not be committed. Production-like values do not belong in screenshots,
tests, or canonical docs.

M004 adds no secrets. Its paths and protection acknowledgements use ordinary
configuration overrides and all test values are synthetic.

### OPS-010: Privacy-safe diagnostics

Routine logs may include correlation identity, endpoint, duration, outcome, and
stable error category. They must avoid household names, account identifiers,
notes, certificate references, external references, exact balances, request
bodies, and SQL parameter values unless an explicit diagnostic export is
requested and protected.

Problem Details returned by the API must not expose SQLite, EF Core, filesystem,
or stack-trace internals.

M004 operations and API-startup failures map implementation details to bounded,
stable categories. Process tests inspect standard output and error for private
values, SQL, connection strings, paths supplied as private markers, and stack
traces.

M006 extends those inspections across all blocked/setup/Ready pages, malformed
transaction identities and cursors, static assets, and captured host logs. Its
real-browser tests also inspect console and failed-request signals and generate
no screenshots or traces.

M007 extends the same rule across opening reference creation, validation,
review, posting, receipts, semantic conflicts, gold detail, and reversal. Stable
errors may identify the existing or blocking transaction needed for correction,
but do not echo submitted source text or persistence internals.

### OPS-011: Governed exports

An export states its schema/version, effective time, included regions, and
whether private fields are redacted. Exporting does not mutate the ledger.
Machine-readable exports use stable identifiers and exact decimal strings or
integer representations without binary floating-point loss.

Governed exports are not implemented.

### OPS-012: Direct-write prohibition

Routine tools, UI, importers, scripts, and agents write only through Application
use cases. Direct SQL is restricted to migrations, verified recovery, or
explicit diagnostics and must not silently create posted facts.

M004's seven-command surface accepts no SQL and changes no posted ledger fact.
Application owns the operation-oriented use cases while Infrastructure confines
the necessary SQLite, EF migration, archive, lock, and filesystem mechanics.

M006 PageModels also call only focused Application use cases/query services.
`WealthLedger.UI` references neither Infrastructure nor API transport types and
never self-calls the co-hosted JSON API.

M007 follows the same adapter boundary. UI, JSON API, automated browser clients,
and future approved agents may submit an opening only through the opening
Application commands. Persisted position and lot arithmetic are never delegated to a client
or LLM.

## Backup cadence recommendation

Until usage evidence supports a different policy:

- create a backup after meaningful data-entry sessions;
- create a pre-migration backup before every schema upgrade;
- retain multiple dated generations rather than one overwritten file;
- perform a scheduled restore drill at least quarterly and after changing the
  backup format or encryption method;
- record the last successful backup and restore verification in the UI.

Cadence is an operational recommendation, not an authoritative ledger fact.

## Incident response

If corruption, duplicate posting, or suspected exposure occurs:

1. Stop writes and preserve the active database, WAL, SHM, logs, and relevant
   backups without editing them.
2. Work on copies in an isolated location.
3. Identify the last verified backup and the last known valid transaction.
4. Use deterministic queries and integrity checks to measure impact.
5. Correct ledger facts through supported reversal/correction workflows when
   the database remains structurally valid.
6. Restore only after validation and preserve the superseded copy for audit.
7. Rotate exposed credentials or keys and document the incident separately from
   transaction notes.

## Real-data operations checklist

Before entering real household balances:

- [ ] Live data resolves outside the repository.
- [ ] SQLite and backup files are ignored by Git.
- [ ] Local binding and remote-access behavior are understood.
- [ ] Setup is disabled after initialization.
- [ ] A dated backup succeeds through the supported workflow.
- [ ] A restore drill succeeds to an isolated target.
- [ ] Encryption and recovery-key custody are explicitly decided.
- [ ] Logs and error responses are inspected for sensitive fields.
- [ ] Duplicate-request behavior and correction behavior are verified.
- [ ] M007 is Verified and every proposed opening has retained independent
      source evidence; current market value is not used as historical cost.
- [ ] Each entered position is reconciled independently against retained
      source evidence through a Reconcile run, and every out-of-tolerance item
      is corrected through a Posted transaction or documented as an exception.
      A run is audit data, never a ledger fact.
- [ ] The household understands which copy is authoritative and which copies
      are backups or exports.

## Required verification for the operations milestone

The implementation milestone must include focused tests or repeatable checks
for path resolution, source-control ignore behavior, local exposure, consistent
backup under SQLite use, integrity validation, restore into isolation, schema
compatibility, migration backup behavior, and privacy-safe failure reporting.
