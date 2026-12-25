# ADR-015: Deliver WealthLedger as an installed app with local settings, confirmed upgrades, and consented updates

- Status: Proposed
- Proposal date: 2026-12-25
- Related milestone: [M014 Installable Windows App with Guided Setup and Updates](../milestones/M014_installable_app_setup_and_updates.md)

## Context

ADR-007 and ADR-008 assume an operator with a terminal. That person passes
`Backup:Directory` on the command line, runs migrations in the console, and
restarts the host by hand. A household member without developer tools cannot do
this, so M014 delivers an installed Windows app.

An installer adds a new danger. The checked installer, Velopack, deletes its
whole install folder on uninstall. After a confirmed reinstall it also deletes
the old content of the folder. The live database is in
`%LOCALAPPDATA%\WealthLedger\data`.

An app that offers updates must also send a request to the internet. Today
nothing in WealthLedger does.

## Decision

This record is Proposed. It has no effect until the owner accepts the open gates
of M014.

**Folders.** The program is installed in its own folder,
`%LOCALAPPDATA%\WealthLedgerApp`. The database, settings, logs, and backups are
never in that folder, and that folder is never in theirs. Every program checks
this at start and refuses to run on a violation.

**Processes.** A new project, `WealthLedger.Launcher`, starts the existing
loopback host as a hidden child process and opens the existing Razor UI in the
default browser. It controls the host only through the child's private standard
input and output. It opens no port, never opens the database, and does not
reference Infrastructure. When the launcher ends, the host first finishes a
running backup, database creation, or upgrade, and then stops. The host receives
only an allow-list of environment variables.

**Settings.** A versioned per-user file outside the program folder stores the
backup folder and the two acknowledgements. The host and the Operations console
read it. Environment and command-line values win over it. The file never contains
a database path, and an explicit `Storage:DatabasePath` switches it off unless a
settings file is named as well.

**Startup modes.** Three fail-closed modes join the five of ADR-008:
`SettingsRequired`, `UpgradeRequired`, and `BackupMaintenance`. None of them
serves a ledger route. `BackupMaintenance` can be selected only by the process
that starts the host. A problem with the backup folder never blocks a healthy
ledger: the start checks a bounded number of packages and otherwise asks for a
new backup or another folder.

**Missing ledger.** The app offers no new ledger while files of an interrupted
replacement exist or the saved backup folder cannot be reached. When there are
signs of an earlier ledger, a new one needs a separate confirmation.

**Upgrade.** In `UpgradeRequired` the browser may confirm one upgrade. The host
then runs the existing Application operation with exclusive ownership, a verified
pre-migration backup, migration, and verification. Startup never migrates.

**Updates.** Only the launcher contacts GitHub Releases, and only after the user
agrees. Download and installation need a second confirmation. Automatic
installation at the next start is turned off. The host never makes an outbound
request.

**Releases.** A version tag builds a draft release from a verified commit. The
owner publishes it. M014 Gate 7 records the owner's choice on code signing.

## Refinements to ADR-007 and ADR-008

Both records stay Accepted and unedited. This record narrows only the statements
listed here.

| # | Statement today | Refinement |
|---|---|---|
| 1 | ADR-008, "Maintenance authority": migration stays outside browser reach and continues through the explicit console with the normal host stopped. ADR-008, "Rejected alternatives": browser-reachable migration. ADR-007: `WealthLedger.Operations` exposes migration, and HTTP administration endpoints are rejected. | The browser may confirm one upgrade of the configured database in `UpgradeRequired`. It supplies no path, migration, or SQL. No JSON route is added. The console command stays. ADR-007's rules stay in force: startup never migrates, and a migration needs exclusive ownership and a verified backup first. |
| 2 | ADR-008, "Maintenance authority": arbitrary path override stays outside browser reach. The accepted M006 Decision 4 says that the browser cannot set `Backup:Directory` or the two acknowledgements, and `SelectLocalStartupModeUseCase` enforces it. | The browser may set the backup folder and the acknowledgements, only in setup, upgrade, and maintenance modes. The page refuses network and device paths. The database path, backup-file selection, and folder browsing stay out of reach. |
| 3 | ADR-008, "Security": no external runtime request is made. | This stays true for the host and every page. The launcher may contact GitHub Releases after consent. The request contains no household data. |
| 4 | ADR-008, "Readiness modes": after first run the operator restarts into a freshly validated `Ready` process. | The restart and the fresh validation stay. The launcher performs the restart when the user continues. A host without the launcher keeps the manual restart. |
| 5 | ADR-008, "Readiness modes": exactly one of five modes. | Exactly one of eight modes. Only `Ready` serves ledger routes. |
| 6 | ADR-008, "Maintenance authority": setup modes may create the first verified backup. | `BackupMaintenance` may create later backups with the same operation. `Ready` still has no lifecycle action. |
| 7 | ADR-007: normal operation uses the default database path or an explicit, checked override. | Unchanged for the database. The checks also protect the whole install folder and keep backups away from settings and logs. |
| 8 | ADR-008, "Refinements to ADR-007", first item: a blocked host explains the failure category and the supported console command. | It still explains the category. Under the launcher it says what to do in the app or names the user guide instead of a console command. |
| 9 | ADR-008, "Ownership": the process-lifetime lease belongs to `Ready` alone, and in `Blocked` and the three setup modes each operation acquires ownership for its own duration. | The lease still belongs to `Ready` alone. The per-operation rule now also covers `SettingsRequired`, `UpgradeRequired`, and `BackupMaintenance`. |
| 10 | ADR-008, "Readiness modes", with the accepted M006 Decision 4: a missing backup folder and a pending migration both select `Blocked`. | A missing backup folder selects `SettingsRequired`, and a healthy older database selects `UpgradeRequired`. An unsafe path from the command line, a damaged database, and a newer or diverged one stay `Blocked`. |
| 11 | ADR-008, "Readiness modes", with the accepted M006 Decision 4: `Ready` requires a verified, workspace-bound package, and the newest matching one is selected. | The proof of origin is unchanged. The start, the console command `status`, and the pages that show backups examine only the 16 newest packages by file time. The newest matching one by the manifest's creation time among these is selected. Finding none selects `InitialBackupRequired`, never `Ready`. The count of unrelated packages covers only those examined. |
| 12 | ADR-007: explicit initialization in the console. | It stays, but refuses while files of an interrupted replacement exist. |

ADR-008 rejected a desktop shell. This record does not change that. The launcher
shows no application page and has no second user interface for the ledger.

## Consequences

Positive:

- A household member can install, set up, back up, upgrade, and update without a
  terminal.
- Uninstall and update cannot reach the ledger in the supported install path.
- The existing backup and migration operations are reused, not copied.
- No web page or local request to the host can start a download or replace
  program files.

Costs:

- The project maintains a Windows-only launcher, a release workflow, and a
  dependency on Velopack.
- The self-contained package does not receive .NET security updates by itself.
  The project must publish patch releases.
- Velopack's `--installto` option can delete the content of a folder that a
  person names and confirms. WealthLedger can refuse to run there but cannot
  prevent the deletion.
- GitHub sees the IP address of a computer that checks for updates.
- In setup, upgrade, and maintenance modes, a local program can post the same
  forms as the browser. Loopback is still not a login.
- Logs are now stored on disk and must stay free of private data.
- Restore, moving to another computer, and returning to an older version still
  need the console.
- A replacement of the active database is still not safe against a crash between
  its two file moves. The app now recognizes that state but does not repair it.

## Rejected alternatives

- Installing into `%LOCALAPPDATA%\WealthLedger`, or keeping data in the program
  folder.
- Inno Setup with an updater of our own. It stays the fallback if the packaging
  trial fails or the `--installto` limit is not accepted.
- A desktop shell, embedded browser, Windows service, or autostart.
- An HTTP route to stop the host, start maintenance, or install an update.
- A database path in the settings file.
- Migration at startup or in an installer hook.
- Update checks by default, silent installation, or telemetry.
- Publishing a release without the owner.

## Not decided here

Login, access keys for the loopback port, remote access, and TLS need their own
milestone and ADR. Restore from the app, scheduled backups, other platforms, and
delta updates are not part of M014.
