# WealthLedger Local Data Operations

Status: Canonical local-data operator guide

Last verified: 2026-10-31

This guide covers the local database lifecycle, backup, restore, migration,
recovery, opening cutover, and post-cutover reconciliation and retained
evidence. See `docs/PROJECT_STATE.md` for verification status.

## Safety boundary

`WealthLedger.Operations` is the only supported M004 lifecycle command surface.
It can report status, initialize a new database, migrate an existing database,
create and verify backups, stage a restore, and deliberately replace the active
database. It is not a SQL console and cannot post or edit ledger transactions.

Normal storage resolves to:

```text
<LocalApplicationData>/WealthLedger/data/wealthledger.db
```

On Windows this is normally below `%LOCALAPPDATA%`. Use `status` to obtain the
exact resolved path; do not infer it from the current directory. An advanced
`Storage:DatabasePath` override must be absolute, outside the repository and
build output, and pass the same root and reparse-point checks.

All examples below use PowerShell. Stop the API before initialization, backup
creation, migration, or active replacement. The commands enforce this with an
exclusive adjacent operation lock; stopping the API is not a substitute for
that check.

## Configure a backup destination

`Backup:Directory` is required for status protection evidence, backup creation,
pending migration, and active replacement. It must be an absolute directory
separate from the live-data directory. Choose an established destination before
entering real data.

```powershell
$wlBackupDirectory = 'E:\Encrypted WealthLedger Backups'
$wlProtectionArgs = @(
  "--Backup:Directory=$wlBackupDirectory"
  '--Backup:DestinationSeparationConfirmed=true'
  '--Backup:DestinationEncryptionConfirmed=true'
)
```

Set the two confirmations to `true` only after verifying that the destination
is separated from the primary workstation and encrypted by an established
device, volume, or service control. The application does not detect or create
that external protection. A `.wlbackup` is plaintext at the application-package
layer even when its destination protects it externally.

For an advanced live-path override, place this additional argument in a
separate array and use the same array for every API and operations invocation:

```powershell
$wlDatabasePath = 'D:\WealthLedger Data\wealthledger.db'
$wlStorageArgs = @("--Storage:DatabasePath=$wlDatabasePath")
```

The remaining examples use the default live path and therefore omit
`$wlStorageArgs`.

## Locate and initialize the database

Status does not create a database. Before initialization it prints the resolved
path and exits with the stable `NOT_FOUND` category.

```powershell
dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- status @wlProtectionArgs

dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- database initialize @wlProtectionArgs

dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- status @wlProtectionArgs
```

Initialization refuses an existing main file or SQLite journal companion. It
creates a unique stage, applies the accepted migration chain, validates it, and
only then publishes the authoritative file. It never recreates an existing
database.

After database initialization, the loopback browser first run enters
`WorkspaceUninitialized` and can create the bounded core master graph. The
legacy JSON setup action is mapped in that mode only when `Setup:Enabled=true`;
normal browser setup does not require that flag. Stop and restart after each
startup-mode completion. Automatic startup migration is not supported.

## Create and verify a backup

Stop the API, then create a new immutable generation:

```powershell
dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- backup create @wlProtectionArgs
```

Copy the exact `BackupFile` path printed by the command. Do not choose a package
only because its filename looks recent.

```powershell
$wlBackupFile = 'E:\Encrypted WealthLedger Backups\wealthledger-manual-20260901T120000000Z-example.wlbackup'

dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- backup verify --file $wlBackupFile @wlProtectionArgs
```

Every successful retry creates a different UTC-and-collision-safe filename;
existing packages are never overwritten or pruned. Each package contains
exactly `database.sqlite` and `manifest.json`. Creation uses SQLite's online
backup API, independently reopens the snapshot, runs integrity, foreign-key,
migration, bounded storage, transaction-readback, and position checks, computes
SHA-256, verifies the completed package again, and atomically publishes it.

The manifest and filename contain operational metadata only: version, UTC
times, application and schema versions, digest, verification outcomes, the
source workspace identity, and the literal encryption mode `PLAINTEXT`. They
contain no household, account, asset, transaction, note, balance, or
source-reference values.

## Understand which backups protect this database

Every database carries a random opaque workspace identity, created with the
database and preserved by backup, isolated restore, and active replacement.
A package protects a database only when its snapshot carries the same identity.

`status` reports this directly:

```text
WorkspaceIdPrefix: 3f9c1a2b
UnrelatedVerifiedBackupCount: 0
LatestBackupWorkspaceBinding: Matched
```

A valid package from a different workspace is counted under
`UnrelatedVerifiedBackupCount` and never becomes `LatestBackupFile`. If the
configured directory holds packages but none are yours, `status` says so:

```text
WARNING UNRELATED_BACKUPS_ONLY: The configured directory contains verified
packages, but none belong to this database. Create a backup of this database.
```

This matters when one directory serves more than one database, when a database
is re-initialized after a loss, and after an active replacement, which
correctly rebinds the live database to the promoted package's lineage.

Two consequences are worth knowing before you rely on it:

- Packages created before this behaviour existed carry no identity. They remain
  valid, verifiable, and restorable, but they cannot prove their origin and do
  not count as protection. **After upgrading, run `backup create` once.** The
  same applies immediately after `database migrate` upgrades an older database.
- Two machines restored from the same package share one identity. The check
  proves lineage, not that two copies still hold the same data.

Status inspects at most 256 packages in the configured active backup directory.
Move older generations to another retained encrypted archive before that bound
is reached; M004 never deletes them automatically.

## Perform an isolated restore drill

Choose a new absolute target outside the live and backup directories. The target
and all SQLite companions must not exist.

```powershell
$wlRestoreRoot = Join-Path `
  ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) `
  'WealthLedger\restore-drills'
$wlRestoreTarget = Join-Path `
  $wlRestoreRoot `
  ("restore-{0}.db" -f [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))

dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- restore stage --file $wlBackupFile --target $wlRestoreTarget @wlProtectionArgs
```

Validate the restored file after a fresh process start by temporarily treating
it as the status target:

```powershell
$wlRestoreStatusArgs = @(
  "--Storage:DatabasePath=$wlRestoreTarget"
  "--Backup:Directory=$wlBackupDirectory"
  '--Backup:DestinationSeparationConfirmed=true'
  '--Backup:DestinationEncryptionConfirmed=true'
)

dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- status @wlRestoreStatusArgs
```

Staging validates the archive before extraction, copies only the named snapshot
to a controlled sibling stage, normalizes journal state, validates digest and
representative query equivalence, and then publishes the new target. It never
writes to or overwrites the authoritative live path.

## Apply an explicit migration

Stop the API and run:

```powershell
dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- database migrate @wlProtectionArgs
```

With no pending migration this is an idempotent success and creates no backup.
With a pending migration, the command holds exclusive ownership, creates and
independently verifies a dated `pre-migration` package, repeats the live-state
check, and only then invokes EF Core. It reports starting and ending migration
identifiers and the recovery-package path. A backup or verification failure
prevents the first schema-changing command.

A database's applied migrations must be an exact prefix of the known chain. The
bounded table check then reads a fixed set of representative tables, each only
when the prefix contains the migration that introduced it; it does not probe
every table. In particular, a valid M001 database does not require the M002
`CommandReceipt` table before backup; it is reported as `MigrationRequired` and
can follow the protected M001-to-current chain.

If migration reports failure:

1. Stop all writers and do not initialize, delete, overwrite, or edit either
   generation.
2. Preserve the reported `PreMigrationBackup` and the failed live database.
3. Verify the package with `backup verify`.
4. Stage it to a new unique target with `restore stage`.
5. Validate that target after restart before deciding on active replacement.

Do not edit a historical migration or directly modify `__EFMigrationsHistory`.

### Upgrade an M010 database for market observations

Migration `011_MarketObservationPersistence` adds the market observation
tables. They start empty, nothing is copied into them from trade prices or
reconciliation observations, and no existing row changes. Until the migration
has run, this version starts in `Blocked` and serves no ledger or market route.

The pre-migration package holds the database as it was at migration 010.
`backup verify` reports it as `MigrationRequired`, and `restore stage` can stage
it. Use such a copy with the matching earlier application version, or migrate
the copy. It has none of the observations recorded after the upgrade, so
compare what each generation holds before an active replacement.

The host is `Ready` again right after the migration, because the pre-migration
package is a verified backup of the same workspace. Create a new backup once
observations have been recorded: only a later package carries them.

## Deliberately replace the active database

Use ordinary isolated staging for drills. Active replacement is reserved for a
reviewed recovery decision. Stop the API, verify the exact package, and run:

```powershell
dotnet run --project src/WealthLedger.Operations/WealthLedger.Operations.csproj -- restore replace --file $wlBackupFile --confirm-replace-active @wlProtectionArgs
```

The literal `--confirm-replace-active` token is mandatory and authorizes only
the named package and configured live target. The command:

1. acquires exclusive lifecycle ownership;
2. verifies a same-filesystem candidate;
3. creates and verifies a fresh `pre-restore` backup of the current live file;
4. checkpoints and separates current WAL/journal companions;
5. moves the current main file to a unique `superseded` sibling;
6. promotes and reopens the candidate;
7. restores the previous generation automatically if promotion validation
   fails.

Success preserves both the verified pre-restore package and superseded database.
Failure after swap preserves the failed candidate and pre-restore package while
restoring the previous working database. M004 does not automatically delete any
of that evidence and does not claim the multi-step swap is atomic across a
process or machine crash.

If a crash interrupts replacement, do not run `database initialize`. Preserve
the live directory, adjacent `.superseded.db`/`.wlrestore` generations, lock
marker, and pre-restore packages. An unlocked stale lock marker does not block a
restart. Recover through verification and a new isolated stage from the verified
pre-restore package; never pair a main file with unrelated `-wal`, `-shm`, or
`-journal` files.

## Stable exit categories

The command exits `0` only for success or a migration no-op.

| Code | Category |
|---:|---|
| 2 | `INVALID_INPUT_OR_CONFIGURATION` |
| 3 | `UNSAFE_PATH` |
| 4 | `OWNERSHIP_BUSY` |
| 5 | `NOT_FOUND` |
| 6 | `ALREADY_EXISTS` |
| 7 | `INVALID_BACKUP` |
| 8 | `INCOMPATIBLE_BACKUP` |
| 9 | `INTEGRITY_FAILURE` |
| 10 | `IO_FAILURE` |
| 11 | `MIGRATION_FAILURE` |
| 12 | `RESTORE_FAILURE` |
| 13 | `CANCELLED` |
| 14 | `DATABASE_NOT_READY` |

Output may include resolved paths, application/schema versions, UTC times,
integrity and compatibility status, and a digest prefix. It never intentionally
prints a connection string, SQL, stack trace, request body, or ledger value.

## Backup cadence and real-data readiness

- Keep at least three recoverable copies across two media, with one copy
  separated from the workstation.
- Back up after meaningful entry sessions and before every pending migration.
- Perform and record an isolated restore drill at least quarterly and after a
  backup-format or external-encryption change.
- Do not call synchronization a backup unless version recovery has been tested.
- Verify full-disk encryption for the live device and established encryption
  plus recovery-key custody for every portable or off-device package.
- Keep setup default-off, API binding loopback-only, and all normal writes behind
  Application use cases.

M004 supplies tested local recovery mechanics. It does not make one workstation
or one plaintext package an adequate sole record of real household assets.

## Operate an M007 opening cutover

Only a `Ready` host maps `/record/opening-balance` and the opening-balance JSON
routes. Ready means the configured database is compatible and intact, core
masters are complete, and at least one independently verified backup is proved
to belong to that workspace. The M004 separation and encryption confirmations
remain operator attestations; Ready does not turn a plaintext learning backup
into adequate real-data protection.

Before an entry session:

1. stop if the host reports any mode other than Ready;
2. inspect Settings/Data safety and the exact `status` result;
3. verify the active and backup paths and their external protection;
4. retain the source statement or physical inventory record; and
5. create a fresh backup when the current generation is not an acceptable
   recovery point.

In the browser, Record opens one dedicated opening command for one Account,
Portfolio, Asset, and as-of date. Narrow Currency, Institution, Account, or
Asset creation commits only that master fact. Review is non-mutating. The final
post creates one immutable transaction and receipt; a successful refresh or
same-key retry resolves the same result. Use the receipt and transaction detail
to compare the entered quantity and lot totals with the ledger-derived position.

Never enter current market value as historical acquisition cost. Unknown cost
stays Unknown. Cash/Currency has no acquisition lot; fund/equity/gold openings
must reconcile all lots exactly, and fine-gold weight is derived from gross
weight and fineness.

If an opening is wrong, do not edit the database or restore merely to remove the
mistake. Use the opening receipt's reversal path. A downstream lot allocation
must first be reversed through its own supported workflow. After the exact
reversal posts and the scoped position returns to zero, create a separately
reviewed replacement with a new key.

After a meaningful cutover session, stop the host, create and independently
verify a new immutable backup, and perform an isolated restore drill on the
accepted cadence. M007 verification did exactly this against retained synthetic
roots outside the repository, then started a fresh Ready process over the
staged copy and read back the ledger, corrected position, receipt, and physical-
gold derivation without replacing the active database.

Posting an opening does not reconcile it. Retain the source statement or count
as an evidence record in Reconcile, record its observed quantities, and run a
reconciliation dated to the source; resolve each out-of-tolerance item through a
separately posted correction or a documented exception, never by editing
history. Completing these workflows is not a recommendation to make
WealthLedger the sole record of real household assets: `docs/ROADMAP.md`
"Real-data readiness gate" records what has been verified, and the operator
duties in `docs/SECURITY_OPERATIONS.md` still apply.

Retained evidence files live inside the database, so each one enlarges every
later backup generation by its size (at most 10 MiB) and is exactly as private
as the package. When a restore drill starts a fresh Ready process over the
staged copy, read back the evidence records, each retained file's SHA-256 and
the reconciliation runs as well as the ledger. An M010 process test proves
that the normal package carries all of them.

Market observations and their retry receipts also live inside the database. A
valuation is never stored: a restored copy derives it again from its ledger and
observations. In a drill, read back the observation history of a series and a
valuation for one date, and compare them with the live host. Everything except
`derivedAtUtc` must be equal. An M011 process test proves this from a
migration 010 database onward.

## Synthetic verification workflow

The process tests execute the same commands against unique temporary paths and
ephemeral state. From a clean checkout, first restore the local `dotnet-ef` tool
and the solution, build, and install the pinned Chromium that the full test run
needs, then run the checks:

```powershell
dotnet tool restore
dotnet restore WealthLedger.slnx
dotnet build WealthLedger.slnx --no-restore --verbosity minimal
pwsh tests/WealthLedger.UI.BrowserTests/bin/Debug/net10.0/playwright.ps1 install chromium

dotnet test tests/WealthLedger.Operations.Tests/WealthLedger.Operations.Tests.csproj --no-restore --filter FullyQualifiedName~OperationsCli_InitializeStatusBackupVerifyStageAndRestart --verbosity minimal

dotnet test tests/WealthLedger.Operations.Tests/WealthLedger.Operations.Tests.csproj --no-restore --filter FullyQualifiedName~OperationsCli_MigrationCreatesOneVerifiedPreMigrationGeneration --verbosity minimal

dotnet test tests/WealthLedger.Operations.Tests/WealthLedger.Operations.Tests.csproj --no-restore --filter FullyQualifiedName~OperationsCli_ReplacementRequiresConfirmationAndPreservesEvidence --verbosity minimal

dotnet test tests/WealthLedger.Infrastructure.Tests/WealthLedger.Infrastructure.Tests.csproj --no-restore --filter FullyQualifiedName~Migration_FromM001BacksUpFullChainAndPreservesData --verbosity minimal

dotnet test tests/WealthLedger.Infrastructure.Tests/WealthLedger.Infrastructure.Tests.csproj --no-restore --filter FullyQualifiedName~M010MigrationRoundTripTests --verbosity minimal

dotnet test tests/WealthLedger.Api.Tests/WealthLedger.Api.Tests.csproj --no-restore --filter FullyQualifiedName~LocalHosting_M010EvidenceAndReconciliationBackupReadsBackFromFreshProcess --verbosity minimal

dotnet test tests/WealthLedger.Infrastructure.Tests/WealthLedger.Infrastructure.Tests.csproj --no-restore --filter FullyQualifiedName~MarketObservationPersistenceMigrationTests --verbosity minimal

dotnet test tests/WealthLedger.Api.Tests/WealthLedger.Api.Tests.csproj --no-restore --filter FullyQualifiedName~LocalHosting_M011MigrationBackupAndRestoreReadBackFromFreshProcess --verbosity minimal

dotnet test WealthLedger.slnx --no-restore --verbosity minimal
dotnet format WealthLedger.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet ef migrations has-pending-model-changes --project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --startup-project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --context WealthLedgerDbContext --no-build
```

These checks cover initialize, status, consistent package creation, independent
verification, isolated staging, restore validation, verified pre-migration and
pre-restore paths, confirmed replacement, restart/readback, and preservation of
recovery evidence without using real household data. The two M010 commands add
the 008 -> 010 -> 008 -> 010 migration round trip over M009 history and the
fresh-process readback of evidence, retained files, observations and
reconciliation runs from a staged backup.

The first M011 command adds the 010 -> 011 -> 010 -> 011 migration round trip and
compares the schema of a fresh and an upgraded database. The second runs the
whole upgrade through the real operations program and host: a migration 010
database, `database migrate` with its verified pre-migration package, market
observations and valuations on the migrated host, `backup create`,
`backup verify`, `restore stage`, and a fresh host over the staged copy. It
compares every row outside the market tables before and after the migration and
the restore.

`docs/PROJECT_STATE.md` records the current verified checkpoint, its test
counts, and its migration chain; `CHANGELOG.md` and the milestone verification
records hold the evidence for earlier checkpoints. The Playwright journeys use
unique explicit database/backup roots, block external requests, and produce no
screenshot or trace by default. The retained human learning lab is not
test-owned and is never deleted automatically.
