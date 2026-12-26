# M014: Installable Windows App with Guided Setup and Updates

Status: Accepted

Owner: Human and agent

Last reviewed: 2026-12-26

Accepted: 2026-12-26

Architecture record: [ADR-015](../decisions/ADR-015-installed-app-settings-upgrade-and-update-boundary.md),
Accepted

## Acceptance record and implementation gate

On 2026-12-26 the human owner accepted all thirteen open gates as recommended and
without amendment. Gate 10, the delivery order, was decided on 2026-12-25.
[ADR-015](../decisions/ADR-015-installed-app-settings-upgrade-and-update-boundary.md)
records the accepted boundary.

**Implementation has not started.** It may begin only after M011 is Verified and a
start record sets this milestone to In Progress. #96 begins with the packaging
trial. If that trial fails, #96 stops and Gate 1 returns to the owner. Choosing
Inno Setup then also reopens Gates 2 and 6.

GitHub parent issue #91 tracks the milestone, #92 tracks this contract, and #93 to
#98 are the implementation slices. Where this contract differs from a child issue,
this contract wins. "New" marks every type, file, route, or workflow that does not
exist yet. The names of new items may change in implementation; their behavior may
not.

## User outcome

A household member downloads one setup file, installs WealthLedger, and starts
it from one shortcut. The app asks where to keep backups and guides the member
to the first contribution. Later the app offers a new version, installs it
after the member agrees, and upgrades the ledger behind a verified backup. None
of these steps needs a terminal, an SDK, or an edited file.

Installing, updating, and uninstalling leave the ledger, its backups, and its
settings where they are, unchanged.

## Current evidence

The planning baseline is `39d58e6`. The verified checkpoint is M010, and M011
is In Progress. See [PROJECT_STATE](../PROJECT_STATE.md).

**Starting and configuring the app**

- There is no publish profile, installer, release workflow, launcher, or
  settings file. `.github/workflows/verify.yml` only verifies.
  `Directory.Build.props` holds a fixed `VersionPrefix` of `0.1.0`.
- `Program.cs` uses `WebApplication.CreateBuilder(args)`. The host therefore
  reads `appsettings.json` from its content root, which defaults to the current
  directory. A launcher must set the content root explicitly.
- `src/WealthLedger.Api/appsettings.json` binds `http://127.0.0.1:0`, so the
  system picks a free port at every start. `LocalHostingPolicy` refuses any
  address or allowed host that is not loopback.
- The host and `WealthLedger.Operations` each ship a file named
  `appsettings.json` with different content. Published into one folder, one
  would overwrite the other. The Operations file has no `Urls` or
  `AllowedHosts`, and the host refuses to start without them.
- The host reads unprefixed environment variables such as `Backup__Directory`.
  `OperationsProgram` reads only variables that start with `WEALTHLEDGER_`. One
  variable cannot configure both programs today.

**First run**

- `SelectLocalStartupModeUseCase` returns `Blocked` when `Backup:Directory` is
  missing. A new user without command-line options cannot get past that page.
- `/blocked` shows a `dotnet run` command, which is useless on a computer
  without the SDK and the source.
- Each setup step ends with a manual restart. The host has no way to ask for
  one.
- `/setup/backup` exists only in `InitialBackupRequired`. After setup, only the
  Operations console can create a backup, with the host stopped.
- A disconnected backup drive leaves the app without a verified backup at the
  next start. `SelectLocalStartupModeUseCase` then selects
  `InitialBackupRequired`, not `Ready`.
- `SqliteLocalDataStatusReader` fails without a status when the backup folder
  holds more than 256 packages or cannot be read. The host is then `Blocked`,
  even when the database is healthy.
- Every start fully verifies every package in the folder. Each check copies the
  package's plaintext database to the user's temporary folder. A process that is
  killed leaves that copy behind, and nothing removes it later. A killed backup
  leaves its working folder and an unfinished package in the backup folder.
- `LocalDataPathResolver` also examines the backup folder when it resolves the
  database path, and `/setup/backup` reads the full status. Both can hang on a
  drive that does not answer.
- A missing database selects `StorageUninitialized`, whatever else is in the data
  folder. `SqliteLocalDatabaseInitializer` looks only for the database name and
  its SQLite companions.
- `SqliteLocalDatabaseReplacementSession` moves the live file away and then moves
  the new one in. A crash between the two moves leaves only `.superseded.db` and
  `.wlrestore` files. [OPERATIONS](../OPERATIONS.md) says not to initialize then,
  but no code prevents it. The initializer uses the `.wlrestore` suffix as well,
  so the suffix alone does not show which operation was interrupted.

**Data and upgrade**

- `LocalDataPathResolver` places the default database at
  `%LOCALAPPDATA%\WealthLedger\data\wealthledger.db`. It refuses paths inside
  the running program's own folder, but not inside that folder's parent, and it
  accepts network paths.
- `MigrateLocalDatabaseUseCase` already takes exclusive ownership, creates and
  verifies a `pre-migration` backup, re-checks the database, migrates, and
  verifies. Only the Operations console registers it.
- `SqliteDatabaseVerifier` reports a database that is newer than the app and a
  database with a diverged history with the same value, `Incompatible`.
- EF Core records a running SQLite migration as a row in `__EFMigrationsLock`.
  Microsoft documents that a killed process can leave this row behind and that
  later migrations then
  [wait indefinitely](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/limitations#concurrent-migrations-protection).
  No source or test handles this today.
- EF Core's SQLite table rebuild is not one transaction. In the `release/10.0`
  source, read on 2026-12-25,
  [`SqliteMigrationsSqlGenerator`](https://github.com/dotnet/efcore/blob/release/10.0/src/EFCore.Sqlite.Core/Migrations/SqliteMigrationsSqlGenerator.cs)
  suppresses the transaction for `PRAGMA foreign_keys`, and
  [`MigrationCommandExecutor`](https://github.com/dotnet/efcore/blob/release/10.0/src/EFCore.Relational/Migrations/Internal/MigrationCommandExecutor.cs)
  commits the open transaction before such a command. A process killed there
  leaves a partly changed schema without a history row. This was read, not
  tested.
- None of the ten current migrations is exposed to that. They only create tables
  and indexes and run SQL without `suppressTransaction`.

**Installer facts, checked on 2026-12-25**

The [Velopack](https://github.com/velopack/velopack) facts come from its
documentation and from its source at the latest stable tag, `1.2.161`.

| Fact | Source |
|---|---|
| MIT licence. The library has a `net10.0` target. | Repository, `Velopack.csproj` |
| The guide covers generic C#, WPF, and Uno. It does not mention ASP.NET Core or WinForms. | [C# guide](https://docs.velopack.io/getting-started/csharp) |
| Setup installs per user, without elevation, to `%LocalAppData%\{packId}`. `--installto` chooses another folder. An update replaces the whole `current` folder. | [Windows page](https://docs.velopack.io/packaging/operating-systems/windows) |
| Uninstall deletes everything inside the install root. | `uninstall.rs` |
| Setup into a folder that is not empty asks to overwrite. After a yes, or with `--silent`, it moves the old folder aside, installs, and then **deletes the old content**. | `install.rs`, `dialogs.rs` |
| A repair install, an update, and an uninstall stop every process that runs from the install root. | `install.rs`, `apply_windows_impl.rs`, `uninstall.rs` |
| App hooks cannot cancel an install, update, or uninstall, and may not show UI. | [Hooks page](https://docs.velopack.io/integrating/hooks) |
| At app start, a downloaded update is applied automatically unless `SetAutoApplyOnStartup(false)` is set. | `VelopackApp.cs` |
| The GitHub source sends no token by default and requests up to ten releases plus each release's feed file. Its user agent is `Velopack/<library version>`. | `GithubSource.cs`, `GitBase.cs`, `HttpClientFileDownloader.cs` |
| A download is checked by SHA-256 when the feed has it, and otherwise by SHA-1. The feed comes from the same release as the package. | `UpdateManager.cs`, `GitBase.cs` |

[Inno Setup](https://jrsoftware.org/ishelp/topic_uninstalldeletesection.htm)
removes the files it installed and leaves other files alone unless told
otherwise. It asks commercial users to buy a licence and
[does not ask non-commercial users](https://jrsoftware.org/isorder.php). It is
an installer only, so updates would need a separate updater.

**Not confirmed.** No trial was run for this contract. These points stay open
until the trial that starts #96:

- that `vpk` packs a WinForms launcher together with a self-contained ASP.NET
  Core host in subfolders, and that install, start, update, and uninstall work;
- that the published host serves its static web assets and loads native SQLite;
- the language of the installer's own dialogs on a Turkish Windows;
- which options leave out the portable zip and delta packages;
- how Smart App Control treats unsigned files that an update installs;
- which paths Velopack writes to its own log.

## Why now

The owner decided on 2026-12-25 that M014 follows M011 directly. Until then
only a developer can start the app, so no other household member can use what
M002 to M011 deliver. Going before M012 also means that every later schema
change reaches users through a tested upgrade path. The settings and upgrade
work changes ADR-007 and ADR-008, so it needs an accepted record first.

## Decisions and decision gates

The owner decided Gate 10 on 2026-12-25 and accepted every other gate on 2026-12-26,
each exactly as its recommendation says. Gates 11 to 14 were missing from issue #92.

| Gate | Question | State |
|---|---|---|
| 1 | Installer | Accepted |
| 2 | Folder separation | Accepted |
| 3 | App window and launcher | Accepted |
| 4 | Local settings | Accepted |
| 5 | Database upgrade | Accepted |
| 6 | Update check and consent | Accepted |
| 7 | Code signing | Accepted: option A first, then an application for option C |
| 8 | Releases | Accepted |
| 9 | Platforms | Accepted |
| 10 | Delivery order | **Decided 2026-12-25** |
| 11 | Local access while the app runs | Accepted: no access key in M014 |
| 12 | Backups and backup-folder changes after setup | Accepted |
| 13 | Recovery and moving to another computer | Accepted: console only in M014 |
| 14 | .NET runtime and its security updates | Accepted |

### Gate 1: installer

**Recommended:** Velopack, pinned to one exact stable version in the package
reference and in `.config/dotnet-tools.json`. #96 starts with a small packaging
trial on synthetic data (see "Package and release").

**Reason:** one MIT-licensed tool gives a per-user setup without administrator
rights, a replaced program folder, and GitHub Releases as the update source.
WealthLedger would otherwise write and maintain an updater itself.

**Known limit:** WealthLedger cannot stop `--installto <folder>` on the setup
file from deleting what that folder held. A person must type that option and
then confirm the overwrite, or add `--silent`. A double-click never reaches it.
See Gate 2.

**Rejected:**

- Inno Setup with an updater of our own. Its uninstall is safer by design, and
  its script could refuse a bad folder. But the download, integrity check,
  file replacement, and restart would be our own security-relevant code. It is
  the fallback if the trial fails or the owner does not accept the known limit.
  Choosing it returns Gates 1, 2, and 6 to review.
- A zip file: no shortcut, uninstall entry, or update.
- The Microsoft Store: outside the scope of #96 and not evaluated.

### Gate 2: folder separation

**Recommended:** use the package identity `WealthLedgerApp`, never
`WealthLedger`, and these folders:

| Folder | Path | Written by | Removed by uninstall |
|---|---|---|---|
| Install root | `%LOCALAPPDATA%\WealthLedgerApp` | Velopack only | Yes, completely |
| Database | `%LOCALAPPDATA%\WealthLedger\data` | Host, Operations | No |
| Settings (new) | `%LOCALAPPDATA%\WealthLedger\settings` | Host, launcher | No |
| Logs (new) | `%LOCALAPPDATA%\WealthLedger\logs` | Launcher | No |
| Backups | Chosen by the user; no default | Host, Operations | No |

These rules apply to the resolved paths:

1. The install root must not equal, contain, or lie inside
   `%LOCALAPPDATA%\WealthLedger`, the active database folder, or the backup
   folder.
2. The backup folder must also stay apart from the settings and log folders.
   The existing rule against overlap with the database folder stays.
3. The whole install root is protected, not only `current`. This closes the gap
   named in "Current evidence": today a backup folder beside `current` is
   accepted, and uninstall would delete it.
4. The launcher checks the install root against `%LOCALAPPDATA%\WealthLedger`
   before it writes a file or starts the host. The host and Operations check
   all three rules through `LocalDataPathResolver`. A violation refuses to run
   with a plain message. The one exception is a bad backup folder from the
   settings file: the host opens `SettingsRequired`, so the user can correct it.
5. The programs recognize the install root from the package layout around their
   own files, without Velopack. A development run has no install root, and its
   current checks stay as they are.

**`--installto`:** a separate, empty custom folder works, because the rules use
the real install root and not the default path. For an overlapping folder, rule
4 refuses to run the app, but it cannot undo what Setup already deleted.
Therefore the user guide, release notes, and support text never offer the
option, and the guide says to install only by opening the setup file.

**Reason:** Velopack deletes the whole install root on uninstall and the old
content on a confirmed reinstall. Only separate folders protect the ledger.

**Rejected:** the `WealthLedger` identity, which would put the database inside
the deleted folder; keeping data in the install root, which survives updates but
not uninstall; moving the existing database, which is a risk without a benefit;
asking on uninstall whether to delete data, because hooks may not show UI.

### Gate 3: app window and launcher

**Recommended:** keep the Razor UI in the default browser. Add
`WealthLedger.Launcher` (new), a small Windows Forms program with a tray icon
and no main window. It starts the host as a hidden child process and controls it
only through that child's private standard input and output. "Launcher" under
"Required behavior" defines it.

**Reason:** ADR-008's accepted UI stays as it is. Private pipes add no HTTP
route, port, or file through which another program or web page could stop the
app or redirect it. When the launcher dies, the host's input closes. The host
then finishes a running backup, database creation, or upgrade and stops by
itself, so no hidden process keeps the database lock.

**Rejected:** a desktop shell or embedded browser, already rejected by ADR-008;
an HTTP shutdown or status route, which any local program could call; a Windows
service or autostart, which are out of scope; reading the port from log text,
which can change without notice.

### Gate 4: local settings

**Recommended:** `settings.json` (new), a versioned per-user file, holds the
backup folder and the two acknowledgements. Both programs read it. Only the host
writes it, through a page that exists only in setup, upgrade, and maintenance
modes. The update choice lives in a separate `updates.json` (new) that only the
launcher writes. Precedence, lowest first: `appsettings.json`, `settings.json`,
environment, command line.

Four rules protect against wrong or mixed data:

- **The file never holds a database path.** A damaged or replaced file cannot
  send the app to another ledger.
- **An explicit `Storage:DatabasePath` switches the file off**, unless
  `Settings:FilePath` (new) is also given. Otherwise a test, lab, or developer
  run that names a synthetic database would silently pick up the household's
  real backup folder.
- **The three backup values are one group.** If the environment or command line
  supplies `Backup:Directory`, the file's acknowledgements are ignored, because
  they describe another folder.
- **The launcher passes on only an allow-list** of Windows variables that the
  host needs, such as `SystemRoot`, `TEMP`, `USERPROFILE`, and `LOCALAPPDATA`.
  Everything else is dropped, so no inherited variable can configure the host.
  An installed app is configured only by its shipped `appsettings.json`, its
  settings file, and the launcher's arguments. A list of names to remove was
  rejected, because a missed name does harm: an inherited `Logging__` value could
  turn on SQL logging while logs are kept on disk.

**Reason:** first run without a command line needs a stored value. Two files
with one writer each avoid lost updates, and a damaged update choice cannot
block the ledger.

**Rejected:** storing settings in the database, which must be found first and
may not exist yet; the Windows registry, which is harder to inspect; changing
`appsettings.json`, which every update replaces; a default or preselected backup
folder, because the obvious choices are on the same disk. A native folder dialog
in the launcher was also rejected. It would be easier than typing a path and
would keep the browser out of this decision, but it would make #93 depend on
#94, and a host without the launcher could not finish setup.

### Gate 5: database upgrade

**Recommended:** the app offers an upgrade on its own page when the database is
older and otherwise healthy. The user confirms, and the app runs the existing
`MigrateLocalDatabaseUseCase`: exclusive ownership, verified backup, migration,
verification. Startup never migrates. A newer database is refused with its own
message. An installed user does not need the console for an upgrade; the console
command stays.

**Reason:** the operation, its backup, and its failure evidence already exist
and are tested. Only the place of confirmation changes.

**Rejected:** migration at startup, because ADR-007 forbids it and it removes
the user's decision; upgrading inside the installer or an update hook, which is
stopped after seconds and may not show UI; a console-only upgrade, which an
installed user cannot be expected to run; downgrading a schema.

### Gate 6: update check and consent

**Recommended:** only the launcher talks to GitHub. The host stays without any
outbound request. The launcher asks once, after the first successful `Ready`
start. Until the user agrees, it sends nothing. After consent it checks at most
once in 24 hours. "Check for updates" in the tray menu is consent to that one
check. A second, separate confirmation is needed to download and install a
version.

Consent is kept in three ways:

- The launcher calls `SetAutoApplyOnStartup(false)`. A test fails if an already
  downloaded package is applied at start.
- A package left behind by an interrupted attempt is never installed at a later
  start. The launcher asks again.
- Nothing is downloaded before the user chooses "Update now".

**What a request reveals:** GitHub sees the computer's IP address, the time, the
public repository name, and the Velopack library version. A download also shows
which version was requested. No request contains a household value, path, name,
file, identifier, installed-app version, or access token. The consent text says
this in plain words.

**Reason:** placing the update in the launcher means that no web page or local
request to the host can start a download or replace program files. It also keeps
the existing browser test rule: any non-loopback request from the UI fails.

**Rejected:** update pages in the host, for the reason above; checking by
default; silent download; a WealthLedger update server, which would need to be
run and trusted; delta packages in the first release, which add a second path to
test for a smaller download.

### Gate 7: code signing (owner choice)

Windows can warn about a new download even when it is signed. Microsoft states
that an
[EV certificate no longer avoids the warning](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)
and that reputation builds with downloads.

| Option | What the user sees | What it needs |
|---|---|---|
| A. Unsigned | "Windows protected your PC"; the user must choose "Run anyway". Every version starts again without reputation. Where Smart App Control is on, Windows can block the app. | Nothing |
| B. Microsoft Artifact Signing | The verified publisher name. Warnings can continue until reputation builds. | Identity check and an Azure account. Public certificates are limited to [organizations in listed countries and to individuals in the United States or Canada](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart). Microsoft lists it from 9.99 USD a month (read 2026-12-25). |
| C. SignPath Foundation | "SignPath Foundation" as the publisher. | [Its conditions](https://signpath.org/terms.html): an open source licence, a project that is **already released**, a published signing policy, and manual approval of each release. Acceptance is their decision. |
| D. Certificate from a commercial authority | The verified publisher name. Warnings can continue until reputation builds. | Identity check and key custody. No price was checked. |

**Recommended:** A for the first release, with an honest guide page, and an
application for C once that release exists. The release workflow has a signing
step that stays off until the owner chooses. The first release does not wait
for a certificate.

**Consequence of A:** Windows cannot tell the user who published the setup file.
The guide links only to the repository's Releases page and explains how to
compare the published SHA-256 value. On a computer with Smart App Control on, A
may not work at all. The owner should check that setting on the household's
computers before choosing A.

**Rejected:** a self-signed certificate, which Microsoft says behaves like no
signature; telling users to turn off a Windows protection, in any document.

### Gate 8: releases

**Recommended:** a new workflow, `release.yml` (new), runs for tags of the form
`vMAJOR.MINOR.PATCH` that point to a commit on `main`. It runs the full
verification on that commit, builds and packages, tests the packaged app, and
creates a **draft** release. The owner publishes it by hand. "Package and
release" under "Required behavior" lists the parts.

**Reason:** GitHub shows
[draft releases only to people with push access](https://docs.github.com/en/rest/releases/releases),
so the app cannot offer a draft to anyone. Publishing stays a human decision.

**Rejected:** publishing from the workflow; building on a developer's computer,
which gives no provenance; releasing every merge to `main`.

### Gate 9: platforms

**Recommended:** Windows x64 only, on Windows 11 with a standard user account.

**Reason:** one platform keeps the package, launcher, and clean-machine test
small enough to prove.

**Rejected for now:** Arm64, Linux, and macOS, which each need their own
launcher or packaging and test computers. An installation for all users is
rejected because it needs administrator rights and one ledger per user is the
accepted model. Windows 10 is not blocked on purpose, but it is not tested or
promised.

### Gate 10: delivery order (decided)

**Decided by the owner on 2026-12-25:** M014 is delivered right after M011 and
before M012. The number stays M014, because #91 to #98 already use it. The
ROADMAP records the exception, since milestone numbers otherwise express
delivery order. M014 cannot start before M011 is Verified, because at most one
milestone may be In Progress.

### Gate 11: local access while the app runs (owner choice)

Loopback is not a login. While the app runs, any program on the same computer
can read and post to the ledger through its port. This includes programs of
**another Windows account that is signed in at the same time**. That is already
true today. An installed app makes it more relevant, because it runs more often
and on shared computers.

**Recommended:** accept this for M014, state it in the user guide, and make sure
M014 does not widen it:

- the launcher opens no network port, and its single-instance signal is limited
  to the current user;
- stopping, updating, and choosing maintenance have no HTTP route;
- the settings page exists only in setup, upgrade, and maintenance modes and
  needs antiforgery;
- the settings page refuses network and device paths **before** it touches them,
  so a request cannot make Windows sign in to another computer or send a
  plaintext backup there;
- a web page in the browser stays blocked by the existing loopback host check,
  antiforgery, content security policy, and frame denial.

One exposure is new. In those modes a local program can read a form and post it
like a browser, so it could choose another local backup folder or confirm an
upgrade. It gains little, because it can already read the ledger, and an upgrade
always makes a verified backup first. The page always shows the active folder.

**Reason:** a real login affects the JSON API, cookies, and ADR-008's cookie
rule. The ROADMAP already plans it with remote access.

**Rejected for M014:** a random access key for each start. It would stop other
Windows accounts and make web-page attacks harder, but not a program running as
the same user. It needs its own threat model and API change. **If other people
sign in to the same computer, the owner should ask for this key now**, as an
extra child issue between #94 and #96.

### Gate 12: backups and backup-folder changes after setup

**Recommended:** add a tray action, "Back up or change backup folder". The
launcher stops the host cleanly and starts it once in a new maintenance mode.
That mode serves the settings page and the existing backup page, but no ledger
page. "Finish" returns to normal use. This belongs to #94, with its pages in
#93.

**Reason:** today only the console can create a backup after setup, so an
installed user would have one backup, from the first day, and no way to make
another. The child issues miss this, although #98 tests a backup. The mode
reuses the tested backup operation and keeps `Ready` free of lifecycle actions,
as ADR-008 requires.

**Rejected:** a backup button in `Ready`, which holds the database for its whole
lifetime; scheduled backups, which need their own retention decision; running
the console from the launcher, which would need a second set of texts and error
pages.

### Gate 13: recovery and moving to another computer (owner choice)

**Recommended:** keep restore in the console for M014. The package contains
`WealthLedger.Operations`, and the user guide gives exact, tested commands for
the two cases: recover from a backup, and move to a new computer.

On a new computer the guide has these steps: install; choose the backup folder;
create the storage; exit the app; run `restore replace` from the packaged
console with `--file <package>` and `--confirm-replace-active`; start the app.
The command already verifies the package, keeps the replaced database, and rolls
back on failure. #98 must prove this sequence with an empty new database as the
target.

Recovery has one more case. `restore replace` first makes a verified backup of
the current database, so it refuses when that database is damaged or missing.
For this case the guide first has the user exit the app and move the whole
`data` folder aside, never delete it. The remaining steps are the same as on a
new computer.

**Crash limit:** a replacement is two file moves, and a crash or power loss
between them is not undone automatically. The database is then missing, but both
generations are still in the `data` folder and the `pre-restore` backup is in the
backup folder. The app offers no new ledger in this state (see "A missing
ledger"). The guide uses the same steps as for a missing database, with the
`pre-restore` backup or the package that the user wanted to restore.

**Consequence:** recovery and moving are the two tasks in M014 that still need a
terminal. The user outcome does not claim otherwise.

**Rejected for M014:** restore from the browser, excluded by #95 and ADR-008. A
guided restore started from the launcher is the likely next step, and the owner
can request it as a follow-up.

### Gate 14: .NET runtime and its security updates

**Recommended:** publish self-contained, as #96 says, and accept the duty that
comes with it. A self-contained app
[does not pick up .NET security patches by itself](https://learn.microsoft.com/en-us/dotnet/core/deploying/#publish-as-self-contained).
When a .NET 10 security release affects a shipped component, the project
publishes a patch release. #96 documents this duty and records the bundled
runtime version in the release notes.

**Reason:** the user needs no separate download, and every computer runs the
tested runtime.

**Rejected:** depending on an installed runtime, which adds a second download
and a second cause of failure. Trimming, single-file, and Native AOT publishing
are rejected for now, because they add compatibility risk to Razor Pages and EF
Core only to save size.

## In scope

- `settings.json` and its page, with validation and precedence (#93).
- The new startup modes `SettingsRequired`, `UpgradeRequired`, and
  `BackupMaintenance` (#93, #94, #95).
- The launcher, its host protocol, single instance, tray menu, restart, logs,
  and failure messages (#94).
- Backup and backup-folder change after setup (#93, #94).
- A bounded backup check at start, removal of temporary copies, and protection
  against a new ledger replacing a lost one (#93).
- The guided upgrade, the refusal of a newer database, recovery from an abandoned
  migration lock, and the test that rejects non-transactional migrations (#95).
- Folder-separation rules and their tests (#93, #96).
- The packaging trial, package, release workflow, checksums, provenance, and
  third-party notices (#96).
- The consent, check, download, install, and restart flow (#97).
- Clean-machine verification, the user guide, and document updates (#98).

## Out of scope

- Remote or LAN access, login, roles, and TLS.
- A desktop shell, embedded browser, autostart, or Windows service.
- Choosing another database path in the app, or browsing folders from a page.
- Restore, active replacement, or backup-file selection from the browser.
- Scheduled backups, retention, deletion, or cloud upload.
- Silent migration, schema downgrade, and automatic rollback of the app.
- Forced updates, telemetry, crash upload, and delta packages.
- Platforms other than Windows x64, and the Microsoft Store.
- Any change to ledger, valuation, or master-data behavior.

## Required behavior

### Settings

The file has this shape. The values are examples.

```json
{
  "schemaVersion": 1,
  "backup": {
    "directory": "E:\\WealthLedger Backups",
    "destinationSeparationConfirmed": false,
    "destinationEncryptionConfirmed": false
  },
  "ledgerCreated": true
}
```

- `ledgerCreated` records earlier use, so that a lost database is not taken for a
  first start. Only the first save without a database writes false. The host sets
  it to true when it creates the database or a backup, when it replaces an
  unreadable file, and at any start that finds a database. Nothing sets it back to
  false, and a missing member counts as true.
- A failed write of `ledgerCreated` is shown to the user and does not stop the app.
  A start writes only into a settings file that it could read, and never creates
  one. Nothing is written while the file is switched off.
- Both programs find the file at the default path, or at `Settings:FilePath`.
- A write goes to a new file in the same folder, is flushed, and then replaces
  the old file. An interrupted write leaves the old or the new file, never a
  mixture.
- Saving checks, in this order: the text is a full local path; it is not a
  network (`\\server\share`) or device (`\\?\`, `\\.\`) path; the existing
  `LocalDataPathResolver` rules; the Gate 2 rules; then that the folder can be
  created and a small test file written and removed. A failed check stores
  nothing.
- A network path stays possible on the command line, as today.
- The two acknowledgements are separate, unticked questions in plain words. They
  stay optional, as ADR-008 accepted. Choosing another folder resets both. If
  the folder is on the same drive as the database, the page says so and never
  sets the separation answer itself.
- If a command-line or environment value is active, the page shows that the
  folder is set outside the app and offers no form.

| File state | Result |
|---|---|
| Missing, or valid without a folder | `SettingsRequired` |
| Valid, but the folder breaks a path rule | `SettingsRequired`, with the reason |
| Unreadable, malformed, or with unknown members | `SettingsRequired`. The page says the saved settings could not be read. Saving first keeps the old file under a new name. |
| Higher `schemaVersion` | `Blocked`. The page says to install the newer app version. The file is not changed. |

A settings problem never selects, creates, or changes a database. A missing or
damaged `updates.json` means "no consent" and never blocks the app.

### Startup modes

Today's five modes keep their meaning, except that two causes move from
`Blocked` to a new mode. The three new modes are fail-closed: every page still
declares its modes, and no ledger route exists outside `Ready`.

| Mode | When | Pages |
|---|---|---|
| `SettingsRequired` (new) | The database path is safe, and no usable backup folder is configured. This was `Blocked`. It applies with and without an existing database. | `/setup`, `/setup/settings` |
| `UpgradeRequired` (new) | The database is older, passes integrity checks, has a configured backup folder, and is not in use. This was `Blocked`. While the folder cannot be reached, the page offers no confirmation. | `/setup`, `/setup/upgrade`, `/setup/settings` |
| `BackupMaintenance` (new) | The launcher asked for it with a process argument, and the database would otherwise be `Ready`. | `/setup`, `/setup/backup`, `/setup/settings`, `/setup/complete` |

None of the three new modes holds the database lease of the `Ready` mode. Each
operation takes exclusive ownership for its own duration, as the setup modes do
today.

- An unsafe path or an invalid value from the command line or environment stays
  `Blocked`, because the page could not correct it.
- `BackupMaintenance` can be selected only by a command-line argument. The
  settings file, environment, URL, form, and cookie cannot select it.
- `/setup` and `/setup/settings` are available in every mode except `Blocked` and
  `Ready`. `/setup` leads to the next step of the current mode.
- A problem with the backup folder never blocks a healthy database. See "Backup
  check at start".
- In `BackupMaintenance`, `/setup/backup` always offers a new backup. It does not
  redirect because an older backup exists.
- After a change to a folder without a verified backup of this ledger, the next
  start selects `InitialBackupRequired`, as today. The settings page says so
  before saving. Old backups stay in the old folder.
- `/blocked` shows a console command only for a host started without the
  launcher. Under the launcher it says what to do in the app or names the guide.

### Backup check at start

- The host needs one verified backup of this ledger, not a check of all of them.
  It takes the 16 newest packages by file time. A time in the future sorts last,
  so a new backup is always among them.
- It reads the manifests of these packages and verifies them as today, starting
  with the newest creation time in the manifest. It stops at the first one that
  belongs to this ledger. That one is "the latest backup": the newest matching
  package among those examined. Times only set the order; they are never proof.
- `status` in the console and the pages that show backups use the same search. The
  number of packages in the folder is never an error. `UnrelatedVerifiedBackupCount`
  becomes `UnrelatedPackagesExamined` (new), because it no longer counts the whole
  folder.
- A folder that is missing, unreadable, or full of other packages is reported
  beside the database state and never replaces it.

| Result for a healthy, current ledger | Mode and page text |
|---|---|
| A matching backup is found | `Ready` |
| Folder missing or unreadable | `InitialBackupRequired`: reconnect the drive and check again, or choose another folder. The ledger is unchanged. |
| None of the 16 newest packages matches | `InitialBackupRequired`: no recent backup of this ledger was found; make one now. The next start finds it. |
| The check was skipped (see "Launcher", step 7) | `InitialBackupRequired`: the folder did not answer; reconnect it or choose another folder. |

- The app never deletes a backup. The guide explains how to move old ones away.
- Each verification works in its own temporary folder with a lock file that its
  process keeps open. At start the host deletes leftover working folders whose
  lock is free. This covers the verification copies in the user's temporary
  folder and the working folder of an interrupted backup in the backup folder.
- A backup writes its unfinished package inside that locked working folder too,
  and moves it to the final name only after verification. Today it is written
  beside the folder, where a cleanup could not recognize it safely.
- The cleanup deletes only the file names that it expects and then the empty
  folder. It never deletes recursively and follows no link. It never touches a
  `.wlbackup` file or anything in the `data` folder. A folder with another file or
  without the lock file stays.

### A missing ledger

When the database file does not exist, the mode is `StorageUninitialized` as
today. `/setup/storage` always shows a link to the recovery steps. What else it
offers depends on this table; the first matching row applies.

| Evidence | Page |
|---|---|
| The `data` folder holds `.superseded.db` or `.wlrestore` files, or SQLite companions without a database | No new ledger is offered. The page says that a recovery was interrupted, that nothing may be deleted, and where the steps are. |
| The saved backup folder is missing or unreadable | No new ledger is offered. Reconnect the drive and check again, or choose another folder. |
| `ledgerCreated` is true, or the backup folder holds any `.wlbackup` file | The page says that a ledger existed and shows the recovery steps first. A new, empty ledger needs a separate, unticked confirmation. Recovery uses this step after the `data` folder was moved aside. |
| None of these | The normal first start |

- The initializer applies the first row itself, under exclusive ownership. The
  console command `database initialize` therefore refuses too.
- The initializer uses its own suffix, `.wlinit` (new), for its unfinished file.
  It is protected like the existing suffixes. A crash during a first start then
  does not look like an interrupted recovery. The next creation removes a leftover
  `.wlinit` file under exclusive ownership.
- An interrupted first start of a version before M014 can leave a `.wlrestore`
  file although there was never a ledger. The first row still applies. The guide
  tells such a user to move the `data` folder aside, never to delete it, and to
  start again.
- A backup folder from the command line or environment may be missing, as today,
  because the settings file is not in use. The other rows still apply.

### Launcher

1. **First step.** `VelopackApp.Build().SetAutoApplyOnStartup(false).Run()` is
   the first statement. Hook calls do nothing and never touch data, settings,
   logs, or backups.
2. **Folder check.** It applies Gate 2, rule 4. On a violation it shows a message
   and exits without writing a file.
3. **Single instance.** A second start asks the first one to open the browser and
   exits. The signal is limited to the current user and carries no data. The
   database lease stays the final guard across sessions.
4. **Start.** It starts the packaged host from a fixed path below its own folder,
   without a console window, with an explicit content root, the Production
   environment, a loopback address, the allow-listed variables of Gate 4, and a
   new `--Launcher:Enabled=true` argument.
5. **Ready message.** With that argument the host writes its logs to standard
   error and protocol lines to standard output. After it accepts requests, it
   sends its actual address and mode. The launcher opens only an address that
   its own child sent and that is loopback.
6. **Slow start.** The host checks the database first, without touching the backup
   folder, and then the backups. It names each stage before it begins and sends
   progress lines that follow real work, not a timer. `PRAGMA integrity_check`
   reports from inside, through SQLite's progress handler. If #93 shows that this
   does not work, that check is exempt from the silence limit instead. There is no
   limit on the total time. After 10 seconds the launcher shows a small notice with
   "Cancel", which always stays available. After 60 seconds without any line, or
   after "Cancel", it stops the child. If the backup stage was running, it offers
   to start without the backup check. In any other case it shows a failure
   message.
7. **Start without the backup check.** A new argument selects it for one start. No
   page and no path check touches the saved folder; its path is only compared as
   text, and it counts as unreadable. `/setup` leads to `/setup/settings`. The
   backup, upgrade, and storage pages lead there too and read no status. This start
   can never select `Ready`.
8. **Stop.** The launcher sends "stop" on standard input. A closed input means
   the same, so a crashed launcher also stops the host. The host finishes current
   requests and releases the database. After 30 seconds the launcher ends the
   process, except during a protected operation.
9. **Protected operation.** The host sends "busy" and "idle" around database
   creation, backup, and upgrade. While busy, Exit and Update wait and explain
   why, and a closed input does not end the operation. The launcher never ends
   the process in this state.
10. **Restart.** After a finished setup step the page offers one button. It posts
    to `/setup/restart` (new), the host sends "restart" and stops, and the
    launcher starts it again on the same port. The page continues by itself with
    a small local script, or through a link without JavaScript. If the port is
    taken, the launcher uses a free one and opens a new tab.
11. **Crash.** If the host ends unexpectedly, the launcher says so and offers to
    start it again. It never restarts without the user's choice.
12. **Tray menu.** Open; status and version; back up or change backup folder;
    check for updates; update settings; exit. All text is Turkish and comes from
    resource files.
13. **Logs.** Host log lines go to the log folder, in at most five files of 1 MiB
    each. The privacy rules of OPS-010 apply unchanged, because these logs are
    now kept on disk. They hold no path, name, value, or request content.

A host started without the argument behaves as it does today, including the
manual restart text. Development, tests, and `/safe-lab` do not need the
launcher.

### Database upgrade

`/setup/upgrade` explains in plain words that the ledger will be upgraded, that a
backup is made first, and where it will be kept. The user must tick a
confirmation, which is never preselected.

- The upgrade calls the existing use case. It does not take a path, a migration
  name, or SQL from the browser.
- After confirmation, closing the tab or losing the connection does not cancel
  it. The page can be reloaded and shows the current state.
- On success the page names the verified backup, and the app restarts.
- A database from before migration 005 has no workspace identity. Its
  `pre-migration` backup cannot count as protection afterwards, so the restart
  leads to `InitialBackupRequired`. The page says so in advance.

| Situation | Required result |
|---|---|
| Database older than the app | `UpgradeRequired`. Nothing changes until the user confirms. |
| Database newer than the app | `Blocked`, with a new, separate reason: this ledger was opened by a newer version; install that version. No write, backup, or upgrade offer. |
| Diverged or unknown history | `Blocked`, as today. |
| No reachable backup folder, or a full disk during backup | Stop before the first schema change. The database is unchanged. |
| Failure during migration | Report the failure and the verified backup. Never delete, retry, or restore automatically. The next start reads the real state again. |
| Process ended, or power lost, during migration | At the next start the database is healthy at some known migration, or it is `Blocked`. If healthy and older, the upgrade is offered again with a **new** backup. The first backup is kept. |
| An upgrade after an interrupted one fails | The page names the backup that the **first** interrupted attempt made before it changed anything, with its time, from the upgrade record. It says that entries made after that time are lost. A later backup can contain a partly changed schema. If the record is missing or unreadable, the page lists the `pre-migration` packages with their times, says that it cannot tell which one is right, and never guesses. The guide has the console steps. |
| Abandoned `__EFMigrationsLock` row | Clear it only while holding exclusive ownership, only after the new backup is verified, and only as part of a confirmed upgrade. An upgrade never waits without a limit. |
| Update installed, upgrade not yet done | The new app starts in `UpgradeRequired`. The user can upgrade or exit. The old database stays valid for its old app version. |
| Second host or console at the same time | One proceeds and the other reports busy, as today. |

**Upgrade record (new).** After the backup is verified and before the first schema
change, the operation writes the backup's file name and time to a small file
beside the database and flushes it. If that write fails, the upgrade stops there.
A later attempt adds its own entry and keeps the first. A successful upgrade or a
replacement of the database removes the record. The console command writes it too,
because it uses the same operation.

The verifier reports "newer" (new) when the known migration chain is an exact
prefix of the applied one. It is an extra reason beside `Incompatible`, not a
new value of `LocalDatabaseCompatibility`. The backup and migration code tests
for `Incompatible` by name, so a new value would pass those checks and let the
app work on a ledger it does not understand.

A new test generates the commands of every migration and fails when one is
marked to run outside a transaction. An EF Core table rebuild therefore cannot
reach a release unnoticed. A later milestone that needs a rebuild must first
decide how an interrupted one is recovered, and change this rule in its own
contract.

### App update

1. The launcher learns of a newer stable release. Pre-releases and older versions
   are ignored. This works in every startup mode, also in `Blocked`, so a ledger
   that needs a newer app can get one.
2. It shows the version and release notes as plain text with a length limit, and
   says whether the ledger will need an upgrade. It does not render HTML or open
   links by itself.
3. "Later" downloads nothing. "Update now" downloads the full package.
4. The package must match a SHA-256 value from the feed. A feed without one is
   refused, although Velopack would accept SHA-1.
5. The launcher stops the host cleanly and waits until it has ended. If the host
   is busy or does not stop, the update does not start.
6. Velopack replaces the program folder and starts the new launcher. If the
   ledger needs an upgrade, the app opens in `UpgradeRequired`.

| Interruption | Required result |
|---|---|
| Offline, rate limit, or server error | A short message for a manual check, and silence for an automatic one. The app keeps working. |
| Interrupted or damaged download | Nothing is installed. The partial file is not used. |
| Stopped before files are replaced | The old version starts. The launcher asks again. |
| Stopped while files are replaced | The app may not start. The guide says to run the setup file again. Data, settings, and backups are untouched. |
| Stopped after files are replaced | The new version starts. See the upgrade table. |

### Return to an older version

Exactly one path is supported, and it uses the guide and the console:

1. Exit the app. With the console of the **newer** version, restore the
   `pre-migration` backup. The older console cannot do this: `restore replace`
   must first back up the current ledger, and it refuses one that is newer than
   it knows.
2. Do not start the newer app again. Run the setup file of the older version that
   the newer version's release notes name.
3. If the older app says that the settings come from a newer version, move
   `settings.json` aside and choose the backup folder again. M014 has only
   settings version 1, so this can happen only with a later release.
4. The older app will offer the newer version again. Choose "Later".

Entries made after the upgrade are lost, so the guide advises waiting for a fixed,
higher version first. Any other installation of an older version is not supported.
Setup does not prevent it, but the older app then refuses the newer ledger and
changes nothing.

### Package and release

**Packaging trial, the first task of #96.** On a temporary Windows runner with
synthetic data only: pack the launcher, host, and Operations console; install;
start; update to a second version; uninstall. Check every point under "Not
confirmed". Record what `--installto` does to an existing folder with synthetic
files, with and without `--silent`. If the trial fails, #96 stops and Gate 1
returns to the owner.

**Layout.** The launcher is in the root of the package, the host in `host`, and
the console in `ops`, because the two `appsettings.json` files must not meet. All
three carry the same version.

**Version.** The tag is the only source. The build passes it as `Version`, so
that `status`, backup manifests, the tray, and the package agree.

**Release workflow.** `release.yml` (new) has these jobs:

- *verify* calls `verify.yml` for the tagged commit. This needs one change
  there: a `workflow_call` trigger. The job has read permission only.
- *package* builds, packs, and runs the packaged-app tests, with read permission
  only.
- *draft* signs if Gate 7 asks for it, creates the attestation, and creates the
  draft release. Only this job has write permissions. It runs in a protected
  environment (new) that needs the owner's approval and would hold any signing
  credential.
- Third-party actions are pinned to a commit. A manual dry run does everything
  except the draft job.

If signing is turned on, it must happen before the package and its checksums are
final. The job split is then adjusted so that signing still runs only in the
protected environment.

**Draft content.** The setup file, the full update package, the feed file,
`SHA256SUMS.txt`, and a build provenance attestation. The release notes hold the
changes, the bundled .NET version, the signing state, and the name of the last
migration in this version. The workflow writes that name from the migration
chain, and the build puts the same name into the launcher. The launcher compares
the two, so the upgrade notice is also right for a user who skipped versions. If
the name is missing, the launcher says that an upgrade may be needed. The notes
also name the last published version that can open the ledger as it was before the
upgrade. No portable zip is published.

**Notices.** The package contains the project licence and the licences of the
bundled third-party components.

### Uninstall and reinstall

Windows "Installed apps" removes the program folder and shortcuts. The guide
says that the ledger, settings, logs, and backups remain, where they are, and how
to delete them on purpose. A later install opens the same ledger with the same
settings.

## Invariants

- The ledger stays the only source of financial facts. M014 adds no financial
  data, table, or calculation.
- No install, update, uninstall, repair, launcher, or settings action deletes,
  moves, or overwrites a database or backup, or changes the saved backup folder
  without a confirmed save. The one exception outside our control is the
  `--installto` limit in Gate 1.
- The app never deletes a backup package or a file that recovery may need.
- No new ledger is offered while recovery files exist.
- Startup never creates or migrates a database.
- A schema change needs a confirmation and a verified backup made for that
  attempt.
- Only one process owns the database. The launcher never opens it.
- The app binds only to loopback. The launcher opens no port.
- The host makes no outbound request. The launcher makes one only with consent.
- No request contains household data.
- A state change uses POST, antiforgery, and redirect. GET changes nothing.
- The browser cannot choose a database path, a backup file, a migration, or SQL.
- Critical setup and upgrade actions work without JavaScript.
- `WealthLedger.UI` references Application only. The launcher references
  Application and Velopack, and never Infrastructure. Domain is unchanged.
- Tests, screenshots, logs, and release files hold only synthetic data.

## API or UI contract

No JSON route is added, removed, or changed.

| Route | Modes | Effect |
|---|---|---|
| `GET /setup/settings` (new) | `SettingsRequired`, the three existing setup modes, `UpgradeRequired`, `BackupMaintenance` | Shows the current folder and where it was set |
| `POST /setup/settings` (new) | Same | Validates and saves the backup group |
| `GET /setup/upgrade` (new) | `UpgradeRequired` | Explains and shows state |
| `POST /setup/upgrade` (new) | `UpgradeRequired` | Runs the confirmed upgrade |
| `POST /setup/restart` (new) | Same as `/setup/settings`; only under the launcher | Asks the launcher for a restart |
| `GET`, `POST /setup/storage` (existing) | `StorageUninitialized` | Adds the recovery link and the rules of "A missing ledger" |
| `GET /setup` (existing) | Also the three new modes | Leads to the next step |
| `GET`, `POST /setup/backup`, `GET /setup/complete` (existing) | Also `BackupMaintenance` | As today |
| `GET /settings/data-safety` (existing) | `Ready` | Also shows the app version and where the backup folder was set |

Every new route returns 404 in `Ready` and in any mode not listed. After a
settings save, the new value takes effect with the next process.

The Operations console keeps its seven commands, exit codes, and options. It
additionally reads `settings.json`, so an installed user need not repeat the
backup options. Its list of accepted configuration keys gains only
`Settings:FilePath`. Two commands change. `status` uses the bounded search of
"Backup check at start", so it no longer fails because of the number of packages,
and one of its lines is renamed. `database initialize` refuses when recovery files
exist.

## Persistence impact

**Database:** none. M014 adds no table and no EF Core migration.

**New files:** `settings.json`, `updates.json`, bounded logs, and, during an
upgrade, the upgrade record. All are outside the database, the backup package, and
the repository. The settings file contains a
private path, so it is never logged, packaged, or uploaded. A `.wlbackup`
package does not contain settings; after moving to a new computer the user
chooses the folder again.

**Compatibility:** an existing database, backup folder, and command line keep
working. An existing user without a settings file or backup options sees
`SettingsRequired` once. Every schema from `001_CoreLedger` onward can be
upgraded.

## Acceptance criteria

Folder separation

1. The package identity gives an install root that does not equal, contain, or
   lie inside the data, settings, or log folder. A test reads the identity that
   the release workflow really uses.
2. The launcher, host, and Operations refuse to run when the real install root
   overlaps the data, settings, or log folder. The refused launcher writes no
   file.
3. A backup folder anywhere in the install root is refused, on the page and on
   the command line.
4. Install to a separate folder with `--installto` works. The effect of
   `--installto` on an existing folder is recorded from the trial, and no user
   document offers the option.
5. After install, repair, update, and uninstall, the synthetic database, backups,
   and settings are byte-for-byte unchanged when no upgrade was confirmed.

Settings and first run

6. A new user reaches `Ready` and records a first contribution from the shortcut,
   without a terminal, an edited file, or a manual restart.
7. Every row of the settings table has its stated result, and none creates,
   selects, or changes a database.
8. Explicit command-line values win. With an explicit `Storage:DatabasePath` and
   no `Settings:FilePath`, neither program reads the default settings file.
9. Network and device paths from the page are refused without any file-system or
   network access.
10. The acknowledgements are never preselected and are reset when the folder
    changes.
11. When the backup folder is on the same drive as the database, the page says so
    and leaves the separation question unticked.

Backup check and missing ledger

12. With 257 packages in the folder, a healthy ledger starts in `Ready` when a
    recent package matches. It starts in `InitialBackupRequired`, with the
    settings page, when none of the 16 newest matches. `status` in the console
    reports the database state and the same result. A backup made now is found
    even when other packages have file times in the future.
13. A missing, unreadable, or silent backup folder never gives `Blocked` for a
    healthy ledger. The user can reach `/setup/settings` and choose another
    folder, also when the saved folder never answers.
14. A large, slow folder that keeps making progress is not stopped, however long
    it takes, and neither is an integrity check longer than 60 seconds. A host
    that sends no line for 60 seconds is stopped, and the start without the backup
    check never selects `Ready`.
15. After a forced stop during verification or backup, the next start removes the
    plaintext working copy and the unfinished package. It removes no working copy
    that another process is using, no finished package, no unexpected file, and no
    file in the `data` folder.
16. Every row of "A missing ledger" is proved on the page and, for recovery files,
    in the console. This includes a replacement stopped between its two moves and
    an unplugged backup drive. No row creates a database without the user's
    choice, and the recovery link is always present.
17. A first start that was interrupted while it created the database can be
    repeated.

Launcher

18. A second start opens the running app, and only one host exists.
19. After Exit, after a killed launcher, and after a killed host, the database can
    be opened again. When the launcher is killed during a protected operation, the
    host finishes the operation first and then stops.
20. Exit and Update wait during a backup, database creation, and upgrade.
21. A host that fails at every start is started once for each choice of the user
    and never again by itself.
22. The launcher opens no listening port, and the host binds only to loopback.
23. "Back up or change backup folder" creates a new verified backup after setup
    and returns to `Ready`.
24. Under the launcher, `/blocked` names an action in the app or the guide and
    shows no console command. Without the launcher it still shows the command.
25. Stored logs contain no path, name, value, request content, or SQL, and stay
    within their limit. This holds when the launcher itself was started with
    hostile `Logging__`, `AllowedHosts`, `Storage__`, and `Urls` variables, and
    none of them changes how the host runs.
26. An architecture test proves that the launcher never references
    Infrastructure, directly or through another project, and that UI references
    Application only.

Upgrade

27. An unconfirmed upgrade changes nothing. A confirmed one keeps a verified
    backup and leaves equal ledger facts.
28. Upgrade succeeds from every migration prefix from `001` and from every
    published release.
29. Every row of the upgrade table is proved, including a process ended during
    migration and an abandoned migration lock.
30. A test rejects any migration with a command that runs outside a transaction,
    and a deliberate example proves that the test detects one.
31. A synthetic ledger with a partly changed schema and no history row is
    recovered from the backup that the interrupted attempt made before it changed
    anything. The page names that file after a restart and after a second failed
    attempt. Without the record it lists the packages and names none as right.
32. A newer database is refused with its own message and is byte-for-byte
    unchanged.
33. The one supported way back to an older version works from the guide.

Release and update

34. A version tag on `main` gives a verified draft release. A dry run creates no
    release. No workflow publishes one.
35. The provenance attestation of the setup file and the update package is
    verified against this repository, and a changed file fails that check.
36. The installed package contains the project licence and a notice for every
    bundled third-party component. The build fails when one is missing.
37. The packaged app starts without using an installed SDK or runtime, with its
    styles, static files, and SQLite working.
38. Without consent, no request leaves the launcher. The host never sends one.
39. Recorded requests contain only the values listed in Gate 6.
40. A downloaded package is never applied without a confirmation in the same run.
41. Every row of the update table is proved, with and without a ledger upgrade.
42. The final app shows the signing behavior that the owner chose in Gate 7, and
    the guide describes it correctly.

Whole path

43. On a clean Windows computer with a standard account, someone without
    developer tools completes install, setup, first contribution, backup, update,
    ledger upgrade, and uninstall by using only the guide. "Clean machine" says
    how the older ledger for the upgrade is prepared; that preparation is not part
    of the guide.
44. The guide's console steps recover a ledger that is healthy but unwanted,
    damaged, or missing, including after a replacement that crashed between its
    two moves, and move a ledger to a new, empty installation.

## Test scenarios

### Domain

None. Domain behavior does not change.

### Application

- Mode selection for each new and changed case, in every order of competing
  causes: unsafe path, no folder, unreadable folder, skipped backup check, busy,
  older, newer, damaged, no backup, and each kind of evidence for a lost ledger.
- `BackupMaintenance` only from a command-line argument and only when `Ready`
  would otherwise be selected.
- Upgrade without request cancellation, and results after a lost response.

### Infrastructure

- Settings: precedence, group rule, missing, empty, malformed, unknown member,
  duplicate member, higher version, too large, read-only, locked by another
  process, and a stop at each step of the write.
- Paths: case differences, trailing separators, `..`, short 8.3 names, junctions
  and symbolic links, network and device forms, drive roots, spaces, and Turkish
  letters such as `ı`, `İ`, and `ş` in user and folder names.
- A OneDrive folder. The resolver refuses reparse points, and a synchronized
  folder may be one. The result must be a clear message, not a failure later.
- Real SQLite: every migration prefix, a full disk, a removed backup drive, a stop
  before and after each migration step, an abandoned lock row, a second process,
  and equal facts before and after.
- A newer history and a diverged history give different messages, and backup,
  migration, and replacement refuse both.
- Return to an older version: newer console restore first, then the older app.
- Replacement of an empty, newly created database by a verified package.
- Backup check: 0, 1, 16, 17, 256, and 257 packages; packages of another ledger;
  damaged packages; wrong and future file times; an unreadable folder; and a large
  folder on slow storage.
- A backup folder that never answers: every page and path check of the start
  without the backup check, and saving another folder.
- An integrity check that is slower than the silence limit.
- `ledgerCreated`: missing, false with a database present, a failed write, and a
  settings file that is switched off.
- The upgrade record: a failed write, a stop before and after it, a second attempt,
  and a missing or damaged record.
- Leftover working folders: free lock, held lock, no lock file, an unexpected file,
  an unfinished package, and a link in place of a folder.
- A replacement stopped before, between, and after its two moves, and a creation
  stopped before its move.
- The commands of every migration, checked for suppressed transactions, and a
  half-finished table rebuild as a prepared failure.

### API or UI

- Route exposure for all eight modes, wrong methods, missing antiforgery, and 404
  in `Ready`.
- No form when a value is set outside the app.
- Browser journey: first run with automatic restarts, with and without
  JavaScript, by keyboard, and at narrow width; the upgrade; backup after setup.
- Pages and logs hold no private path except where the user must check it.
- The existing rule that any non-loopback browser request fails stays in force.

### Launcher and package

- A launcher started with hostile configuration variables.
- A fake host that is slow but makes progress, is silent, sends malformed lines,
  reports a non-loopback address, ends early, or ignores "stop".
- A killed launcher, sleep and resume, Windows sign-out, a taken port, and two
  Windows sessions.
- A fake update source: consent off, a single manual check, offline, rate limit,
  redirect, wrong SHA-256, only SHA-1, interrupted download, older version,
  pre-release, very long notes, and notes with markup.
- A pending downloaded package at start is not applied.
- The installed package: install, repair, update, uninstall, reinstall, and both
  `--installto` cases, always on synthetic data and a temporary Windows profile.

### Clean machine

A standard account, a Turkish user name with spaces, no internet, and the Windows
warning of the chosen signing option. The computer or virtual machine has never
held real household data.

**Update with a ledger upgrade.** M014 adds no migration, so two M014 versions
have the same schema, and an ordinary update never needs an upgrade. The tester
therefore prepares a synthetic ledger with an older schema:

1. A test tool applies the migration chain up to an earlier migration that already
   has the workspace identity, and adds synthetic facts. The tests of criterion 28
   need the same tool.
2. After the ordinary path is done with the first version, the tester exits the
   app and puts this ledger in place of the synthetic one.
3. The app opens in `UpgradeRequired`. From here the reader uses only the guide:
   update to the second version, then confirm the upgrade there.

The update source is fixed when the package is built. These tests use packages
built with a test source, so nothing must be published for them. The first later
milestone that adds a migration repeats the test with that real change.

## Verification commands

```powershell
dotnet tool restore
dotnet restore WealthLedger.slnx --verbosity minimal
dotnet build WealthLedger.slnx --no-restore --verbosity minimal
pwsh tests/WealthLedger.UI.BrowserTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test WealthLedger.slnx --no-restore --verbosity minimal
dotnet format WealthLedger.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet ef migrations has-pending-model-changes --project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --startup-project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --context WealthLedgerDbContext --no-build
```

The EF check stays, to prove that M014 changed no model. #96 adds the exact
publish, pack, and packaged-app test commands. Tests that install the package run
only on a temporary CI runner or a disposable virtual machine, never on a
computer that holds a real ledger, because they install, kill, and uninstall
under the real per-user folders. Manual runs of the host or console follow
`/safe-lab`.

## Documentation updates

- `docs/USER_GUIDE.md` (new): install, the Windows warning, first run, daily use,
  backup, update, recovery, moving, uninstall, and who can read the app while it
  runs. Canonical documents are English. A Turkish edition for the household
  would need the owner's exception to that rule.
- `docs/OPERATIONS.md`: settings file, precedence, packaged console, upgrade in
  the app, abandoned lock, and recovery. The text on the limit of 256 packages and
  on `UnrelatedVerifiedBackupCount` changes. "Deliberately replace the active
  database" gains the steps after a crash: move the `data` folder aside, then
  create and replace.
- `docs/SECURITY_OPERATIONS.md`: OPS-001, OPS-003, OPS-004, OPS-005, OPS-009, and
  OPS-010, the mode table, and the update request.
- `docs/ARCHITECTURE.md`: the launcher, the three modes, and the process boundary.
- `docs/UX_MVP.md`: first run, upgrade, maintenance, and update.
- `docs/PRODUCT_REQUIREMENTS.md`: a requirement for install and update, because
  none exists.
- `AGENTS.md`: `WealthLedger.Launcher` in the list of expected projects.
- `README.md`: a link to Releases and the user guide.
- `docs/ROADMAP.md`, `docs/decisions/README.md`, and the sentence on milestone
  numbers in `docs/milestones/README.md`: the acceptance PR.
- `docs/PROJECT_STATE.md` and `CHANGELOG.md`: the steward, after verification.

## Suggested commit boundaries

| Issue | Pull request title |
|---|---|
| #93 | `feat(setup): save local settings and choose the backup folder` |
| #94 | `feat(launcher): start, open, back up, and stop from one shortcut` |
| #95 | `feat(setup): upgrade the database safely from the app` |
| #96 | `feat(release): build the installer and draft releases` |
| #97 | `feat(launcher): offer app updates after consent` |
| #98 | `test(release): verify the installed app on a clean machine` |

The order stays #93, #94, #95, #96, #97, #98. Inside #93, the folder-separation
rules come first. Inside #96, the packaging trial comes first and can end the
issue.

These points differ from the issue texts:

- **#93** gains the rules for overrides and mixed values, the refusal of network
  paths, and the settings page in the maintenance and upgrade modes. A damaged
  file leads to a page that can replace it, not only to an error page. It also
  gains the bounded backup check, the removal of temporary copies, and the
  protection of a missing ledger. If that is too much for one pull request, these
  three become a separate child issue before #94.
- **#94** gains "Back up or change backup folder", stored logs, progress during a
  slow start, the start without the backup check, and the allow-list of
  variables. It uses a ready message instead of a health route.
- **#95** gains the abandoned-lock case, separates "newer" from "diverged",
  proves the way back to an older version, rejects non-transactional migrations,
  and records the backup of each upgrade attempt.
- **#96** gains the packaging trial, separate `host` and `ops` folders,
  third-party notices, a verified attestation, and the runtime patch duty. It
  needs a `workflow_call` trigger in `verify.yml`. There is no default backup folder to compare with.
- **#97** puts all update behavior in the launcher, not in host pages, and
  requires SHA-256.
- **#98** gains restore into an empty installation and recovery from a damaged
  database. Its guide needs console commands for recovery and moving. Its update
  with a database upgrade uses a prepared older ledger.

## Risks and rollback

| Risk | Control | Recovery |
|---|---|---|
| Uninstall or reinstall deletes the ledger | Separate identity and folders; start-up refusal; tests | Restore from a backup outside the program folder |
| `--installto` on a folder with data | Not offered anywhere; owner accepts the limit in Gate 1 | Backups in another folder |
| Upgrade fails or is interrupted | Confirmation, verified backup, no automatic retry | Offered again at the next start, or console restore |
| A lost ledger looks like a first start | Rules of "A missing ledger"; the initializer refuses beside recovery files | The recovery steps of the guide |
| The backup folder keeps the app from starting | Bounded check, progress, and a start without the check | Choose another folder |
| Plaintext copies stay behind after a forced stop | Removed at the next start | Not applicable |
| A migration stops halfway | A test rejects commands outside a transaction | Restore the backup made before the attempt |
| Settings point to the wrong place | No database path in the file; fail closed; atomic write | Choose the folder again |
| A test or lab uses real settings | An explicit database path switches the file off | Not applicable |
| A malicious or broken release | Draft and human publishing, protected environment, pinned actions, SHA-256, attestation | Withdraw the release and publish a higher version. Checksums from the same account do not protect against a stolen account; only a check against a separate signing identity would. |
| Velopack changes or is abandoned | Exact version; only the launcher and workflow use it | Users install a later setup file by hand; Inno Setup is the fallback |
| Bundled runtime becomes outdated | Patch-release duty in Gate 14 | Publish a patch release |
| Another account reads the running app | Stated in the guide; no new route in `Ready` | Exit the app; request the access key of Gate 11 |

**Rolling back the program:** withdraw the release and publish a fixed, higher
version. **Rolling back a ledger upgrade:** use "Return to an older version". It is
the only supported path, and #95 proves it.
