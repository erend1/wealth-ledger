# M013: Decision Journal and Governed Agent Read Contract

Status: Proposed

Owner: Human and agent

Last reviewed: 2026-12-25

## Proposal record and acceptance gate

This is a proposal. The owners have accepted none of its gates, and it
authorizes no implementation. GitHub issue #77 tracks its acceptance under
parent issue #76. [ADR-014](../decisions/ADR-014-governed-agent-read-and-human-approval.md)
drafts the cross-cutting part and is also Proposed.

**Not ready for acceptance until M012 is Verified.** M013 exposes M012 results
and copies one M012 storage rule. The M012 contract is itself only Proposed, so
"Dependencies on M011 and M012" lists every assumption made here. The planner
must recheck that list against merged source before asking for acceptance.

Three labels mark names that are not in source today:

- **new**: M013 would add it.
- **planned by M011**: named by the accepted M011 contract or its issues, not
  merged at this baseline.
- **assumed from M012**: named by M012 issues #63-#75 and by the Proposed M012
  contract, read as a draft at `ad0879d` on branch `docs/m012-contract`. No
  accepted contract fixes it.

Every stable code, field, table, route, page and file suffix that a gate or a
section headed "(new)" proposes is new. Any other name without a label exists at
the baseline below.

## User outcome

A household member can write down a decision at the time it is made: the
question, the alternatives, the assumptions, the expected result, and the
valuation they were looking at. Doing nothing counts as a decision. Later they
can link the transactions that carried it out and record what happened, while the
original text stays as it was written.

When the household wants outside analysis, a person can choose which figures
leave the ledger, read the exact file first, and release it knowingly. The
analyst or agent gets deterministic figures with their dates, methods and gaps.
It gets no access to the application and no way to change anything.

## Current evidence

- The planning baseline is `origin/main` at `9a8985b`. The verified checkpoint
  is M010 at `875b5cc`, with ten migrations ending at
  `010_ReconciliationPersistence`. M011 is In Progress and M012 is Planned. See
  [PROJECT_STATE](../PROJECT_STATE.md) and the [roadmap](../ROADMAP.md).
- No decision journal, export, analysis package or agent contract exists in
  source. `DATABASE_DESIGN.md` lists "analysis and agent-decision history" as a
  deferred region.
- "Decision journal" in `DATA_CAPTURE.md` lists the facts an entry may capture,
  including a reason for no action. It says an agent suggestion is labeled as
  generated analysis and stays unposted until a human submits a validated
  command.
- PR-014 asks for the journal. PR-016 asks for stable read contracts for agents
  and says an agent write must be a reviewable command that a human confirms.
  PR-015 asks for human-readable and machine-readable export. OPS-011 defines
  what a governed export states, OPS-010 restricts diagnostics, and OPS-012
  limits every writer to Application use cases.
- M010 supplies the patterns this contract reuses:
  - insert-only audit rows with update and delete triggers
    (`EvidenceRecord`, `ReconciliationRun`);
  - region-specific receipts (`EvidenceCommandReceipt`), and a retry key stored
    on the result row itself (`ReconciliationRun`);
  - text rules that refuse bidirectional controls and broken Unicode
    (`EvidenceText`);
  - filter-bound cursors (`LedgerSearchCursorCodec`), bounded request bodies
    (`BoundedJsonBody`, 64 KiB) and query parsing (`BoundedQueryReader`), and one
    privacy-safe log line per request (`M010RequestLogFilter`).
- `OperatingDate` in Application is the one conversion from an instant to the
  host's business date.
- `HouseholdMember` exists, but setup creates at most one optional member and no
  workflow adds another. The host has no authentication.
- `ListPositionInventoryUseCase` and `ListLotInventoryUseCase` read through
  `IInventoryReadStore`, which opens no transaction. Two calls can therefore see
  different ledger states. Their results carry no method code.
  `ReconciliationRunSummary` carries a method and version, and
  `RealizedLotCostCalculator.MethodCode` embeds its version in the code.
- The explicit SQLite transactions in source all belong to write paths.
- `SqliteDatabaseVerifier` reads representative tables of the core, receipt and
  workspace-identity migrations. It does not read the M010 tables at this
  baseline.
- The JSON routes and the Razor pages share one loopback address in `Ready`.
  That address includes the routes that post financial transactions.

## Why now

The owner decided on 2026-12-25 that M014, the installable Windows app (issue
#91), is delivered right after M011 and before M012. The order is therefore M011,
M014, M012, M013. Milestone numbers do not show it.

M013 comes last because it depends on M011 and M012. A decision entry is
useful when it can point to a dated valuation (M011) and to the goal and policy
that applied (M012). An analysis package is useful when its figures are already
deterministic. If the package came first, an agent would have to compute
allocation and return itself, which `AGENTS.md` forbids.

It closes PR-014, the read half of PR-016, and part of PR-015.

## Dependencies on M011 and M012

M013 cannot be accepted until each row is checked against verified source. The
last column says what changes in this contract if the assumption fails. "Gate"
means a gate of the Proposed M012 contract, which uses the numbers of #63.

| # | Assumed result | Source of the assumption | Used by | If it differs |
|---|---|---|---|---|
| D1 | A dated valuation for the household or one portfolio returns as-of date, method and freshness codes, completeness, currency, nullable total and known subtotal, issue codes and observation identities, and refuses more than 500 lines | Planned by M011 (contract Gates 4-9, #51) | J4, A3, A8 | J4 and the valuation region are rewritten to the merged shape |
| D2 | That valuation can run inside a transaction or snapshot opened by its caller | Not stated by the M011 contract. The unmerged #51 branch, read on 2026-12-25 at `b28a594`, provides it as `IReadSnapshot`, which joins a transaction its caller already opened | J4, consistent package | The slice that needs it first adds the seam, with no change to results |
| D3 | A completed monthly review is stored as an immutable record with a stable ID, a review date and a completion time | Assumed from M012 (gates 27 and 29, #71) | J5 | If reviews are only derived, the review reference is dropped |
| D4 | Stored review figures are labeled "as reviewed", and no calculation reads them | Assumed from M012 (gate 28, ADR-012) | J4 | J4 must get the same answer, so it is reopened |
| D5 | Goal versions and policy versions are immutable, with stable IDs and effective dates | Assumed from M012 (gates 4-6, #64, #65) | J5, A3 | The reference type for the missing identity is dropped |
| D6 | Allocation, liquid reserve and goal progress are Application read results with method code, governing version IDs, coverage and reason codes | Assumed from M012 (gates 7-9, 13 and 14, #66). Allocation and reserve cover the household only | A3, A8 | The region is marked unavailable or its slice is split |
| D7 | Realized and unrealized gain, the change explanation, and money-weighted and time-weighted return are separate Application results with method codes and explicit unavailability | Assumed from M012 (gates 12-26, #67-#69). They cover the household only, and #69 may be deferred whole | A3, A8 | A missing measure is not offered. It is never computed by M013 |
| D8 | Goal names, rationale, policy guidance and review notes are separate from amounts in those results | Assumed from M012 (#64, #65, #71) | A4 | The composer needs a projection that leaves the text out |
| D9 | M012 proposes no allocation, and a review holds one note but no choices, assumptions or outcomes | Assumed from M012 (gates 34 and 37) | J2, A2 | The boundary between review and journal is redrawn |
| D10 | A `/plan` area and its navigation entry exist | Assumed from M012 (#73) | Journal pages | M013 adds an entry that leads to the journal only |
| D11 | `no-store` and the privacy-safe request log are general rather than M010-specific | Partly planned by M011 and assumed from M012 (#72) | Routes, pages | M013 adds journal equivalents |
| D12 | One consistent read-snapshot port serves several reads | `IReadSnapshot` on the unmerged #51 branch (see D2); #66 assumes it is reusable | Package composer | M013 adds the port |
| D13 | ADR-012 and ADR-013 are accepted | Assumed from M012 | ADR-014 | ADR-014 is renumbered or its references change |
| D14 | Period results, the reserve and goal progress state which activity the product cannot record: withdrawals, income, and standalone fees and taxes | Assumed from M012 (gate 21) | A8 | The package states the limitation itself, or drops it if the workflows exist by then |

M013 needs no M014 result, so M014 has no row above. M014 is merged first,
though, and its contract (#92) is not accepted. Three statements here must be
checked against what it delivers:

- how a database is upgraded and returned to its backup ("Persistence impact" and
  "Risks and rollback");
- whether the product makes any outbound request, because #92 proposes an update
  check that the user must agree to ("Domain and ledger impact"); and
- which operating-system account runs the installed app (A9).

## Decisions and decision gates

Every gate below is open. "Recommended" is the planner's proposal and "Blocks"
names the child issue that cannot be written safely without an answer. The
sections after the gates describe the recommended answers. A different answer
changes those sections, ADR-014 and the affected issues before acceptance.

These gates matter most, because they are costly to reverse or decide what leaves
the household's control: A1, A4, A5, A9, J4 and J11. Two pairs must be answered
together: A2 with J7, and J4 with M012 gates 27 and 28.

### Agent boundary gates

#### A1. How an analyst or agent gets the figures

**Recommended.** A JSON file that a person previews and downloads from the local
UI. One versioned Application contract defines its content.

**Reason.** The file works with any model, hosted or local. The agent never
connects to the host, and the moment of release is a natural place for review
and consent. It needs no outbound request from the host. The cost is
a manual step for each refresh.

**Rejected.**

- *Read endpoints for agents.* The loopback host has no authentication, and the
  same address serves the posting routes. The host cannot tell an agent from a
  person, so read-only access could not be enforced.
- *A local MCP adapter.* It adds a dependency and a process, and it would have
  to call those same endpoints because the host owns the database. The model
  would choose what to read, so nobody would review each disclosure.

Either can be added later over the same contract, with its own ADR and with
authentication first.

**Blocks** #82, #83.

#### A2. Whether M013 ships any proposal feature

**Recommended.** No. M013 has no proposal import, draft command or approval
queue. A person may record an agent's suggestion in the journal, marked as
containing generated text. Any transaction goes through the existing review and
post forms, with nothing prefilled from the journal. ADR-014 fixes the rule that
a later agent write must follow.

**Reason.** PR-016 limits agent writes but does not require one. An approval
queue needs storage, expiry, stale-plan checks and a way to tell people from
agents, and the read side has no users yet. The M013 "approval boundary" is
therefore a rule and a label, not a feature.

**Rejected.** A machine-readable proposal that the UI turns into a prefilled
form. It is convenient, but a prefilled form invites approval without thought,
and the application would have to parse untrusted agent output.

**Blocks** #83, #84.

#### A3. Regions, default selection and bounds

**Recommended.** Offer nine regions. Preselect only the summaries.

| Region | Preselected | Content | Bound |
|---|---|---|---|
| Valuation | Yes | M011 dated valuation lines and totals | 500 lines, from M011 |
| Allocation and reserve | Yes | M012 weights, ranges and reserve | One result |
| Goal progress | Yes | M012 progress per goal in effect | 50 goals |
| Performance | Yes | M012 gain, change explanation and both returns for one stated period | One period |
| Positions | No | Signed quantity per portfolio, account and asset | 2,000 rows |
| Lots | No | Remaining quantity, original cost and its status, custody, pieces and fineness | 2,000 lots |
| Transactions | No | Posted effects and costs in a required date range | 2,000 transactions |
| Reconciliation | No | Latest run of each evidence record that has not been superseded | 200 runs, 2,000 items |
| Decision history | No | Journal entries in a required date range | 200 decisions |

The whole file is limited to 2 MiB. A selection over any bound is refused with a
stable code that names the region. Nothing is truncated.

One as-of date governs the package. It cannot be in the future, and no selected
date range may end after it. The performance period ends on it.

A package always covers the whole household. M012 defines allocation, reserve and
performance for the household only (D6, D7), so a portfolio package would have
gaps that are easy to misread. A portfolio scope can be added later as a minor
version.

**Reason.** Summaries answer most allocation questions with the least detail. A
silently shortened list looks complete, so refusal is safer. The 500-line limit
comes from M011. The other numbers are estimates that nobody has measured: #82
must check them against synthetic data and report before they become fixed. The
size limit is also practical, because a file of several megabytes is more than
many models can read at once.

**Rejected.** Selecting everything by default, which discloses the most when the
person thinks the least. Truncating with a warning, which a reader can miss.

**Blocks** #82.

#### A4. Excluded fields, identifiers and journal text

**Recommended.** Build the package from an allow-list.

- *Included:* exact amounts, quantities, dates, existing entity GUIDs, asset
  codes and types, account and institution types, stable codes, and the
  constrained M011 source code.
- *Never included:* the household and its members; names of any master record;
  portfolio, account and institution codes; external references; transaction and
  lot notes; hallmarks and certificate references; evidence labels, references,
  notes, file names, digests and files; reconciliation explanations; quote source
  labels, references and revision reasons; goal names, purposes and rationale;
  policy guidance; monthly review notes; and all local paths.
- *Opt-in:* journal text only, off by default, and only when the decision
  history region is selected.

Without the opt-in, decision history holds structured facts only: IDs, dates,
disposition, origin, outcome codes, references and transaction links. The
question is journal text, so it is left out too.

The preview may show local names beside identifiers to help the reader. They sit
outside the file content and are labeled as not released.

**Reason.** OPS-011 asks for stable identifiers, and a GUID means nothing
outside the database. Household-chosen portfolio and account codes can contain a
person's or a bank's name, so types and GUIDs replace them. The cost is that two
packages can be linked to each other through their GUIDs, and that asset codes
reveal which instruments are held.

**Rejected.**

- *Package-local aliases instead of GUIDs.* More private, but a figure could no
  longer be traced to its ledger facts.
- *A percentages-only profile.* It would hide the size of the household's
  wealth. It is a sensible later addition for hosted models and is deferred, not
  refused. The owners may prefer to require it now.

**Blocks** #82.

#### A5. Consent when a package goes to a hosted model

**Recommended.** Ask on every release. The person chooses `LOCAL_ONLY` or
`HOSTED_SERVICE`, with nothing preselected. The hosted choice needs a separate
acknowledgement that household financial data leaves this machine and cannot be
recalled. Consent covers one release. There is no "remember my choice".

**Reason.** No household data leaves the machine through the application today.
Uploading a package ends that for everyone in the household and cannot be undone.

**Rejected.** Standing consent per destination, because the content changes with
every release. Refusing hosted use altogether, because the application cannot
enforce it once a file exists, and a rule it cannot keep would hide the risk.

**Limit.** The destination is what the person declares. WealthLedger cannot
check it, control the service, or prove who clicked, because the host has no
authentication. The wording must not claim otherwise.

**Blocks** #83.

#### A6. What the release record keeps, and for how long

**Recommended.** Keep an immutable record of each release, with no expiry. It
holds identity, UTC time, contract version, as-of date, scope, regions and date
ranges, the journal-text choice, destination, acknowledgement, content
fingerprint, file SHA-256 and byte length. Allow one optional destination label of up to 64 characters, such as the
name of a service. Do not store the content.

**Reason.** The record answers what was disclosed, when and where, and it can
prove whether a given file is the released one. If a provider has an incident,
the household needs to know which provider it was, and the destination code alone
cannot say. Storing content would copy derived figures into the database and
into every plaintext backup.

**Rejected.** Storing the file, for the reason above. Deleting old records,
because disclosure history matters most later. Logging what the agent read,
which a file cannot report.

**Cost.** If the file is lost, later backdated entries can make its exact
figures impossible to rebuild.

**Limit.** The preview shows the exact content, so a person can copy it from the
page without a release, as they can copy any other page. The record covers
released files only, and the page says so.

**Blocks** #83.

#### A7. Untrusted text and prompt injection

**Recommended.** Leave free text out by default. Keep opted-in journal text in
fields whose names mark it as untrusted. Render journal text in pages as escaped
plain text, without links or Markdown. Give agent output no authority anywhere.

**Reason.** Marking text does not stop a model from obeying it. The real
protections are leaving the text out and having no path from agent output to a
write. There is a loop to watch: agent text saved in the journal can reach the
next model through a later package, so the origin code travels with the text.

**Rejected.** Filtering or rewriting suspicious text. It fails silently and would
alter a record that is meant to be exact.

**Blocks** #81, #82, #83.

#### A8. Provenance, number format and contract versioning

**Recommended.**

- Each derived region carries its as-of date or period, method code and version,
  completeness, issue codes and input dates. A line repeats a field only where it
  differs from its region.
- M013 assigns method codes to position and lot inventory, which have none
  today: `POSITION_QUANTITY_AS_OF` and `LOT_CUSTODY_AS_OF`, both version 1 (new).
- Money, quantities, prices, weights in grams and returns are exact decimal
  strings with an explicit currency or unit. Basis points, parts per million,
  counts and ages are JSON integers.
- The package names its format and a `major.minor` version, starting at `1.0`.
  Additive changes raise the minor. A removal, a rename or a change of meaning
  raises the major.
- Unknown, unavailable, not included, not applicable and zero are five
  different states.
- A region repeats the known limits of its source as stable codes. In particular
  it says that withdrawals, income, and standalone fees and taxes cannot be
  recorded (D14), because a reader who does not know this will misjudge the
  reserve and every return.

**Reason.** Common JSON parsers lose precision on integers above 2^53, which raw
E8 values can exceed, and scaled integers are easy to misread. OPS-011 allows
decimal strings.

**Rejected.** Raw E8 and minor-unit integers, as the JSON API uses. That API
serves programs that know the scales. JSON numbers with a decimal point, which
most parsers read as binary floating point.

**Blocks** #82.

#### A9. Agents that run on the household's own machine

**Recommended.** State an operator duty: an analysis agent must not run with
shell, file or network access under the operating-system account that holds the
live database, whether or not the host is running. Give it the released file
somewhere else. Record in ADR-014 that WealthLedger does not enforce this.

**Reason.** "No agent path posts" is true of what M013 builds. A local process
is a different matter:

- The JSON routes accept any local caller.
- Antiforgery protects against hostile web pages, not local programs. A program
  can fetch a form with its token and submit it.
- The database is a plaintext file that any process of that account can read,
  even with the host stopped.

The journal routes in #80 do not change this, because the pages already expose
the same data and actions to a local process.

**Rejected as a sufficient fix.** Turning the JSON write routes off by default.
It would stop accidents but not a capable agent, for the reasons above. The
owners may still want it as separate hardening work. A real boundary needs
authentication or a separate operating-system account.

**Blocks** the documentation in #83.

### Decision journal gates

#### J1. How an entry is corrected

**Recommended.** A decision has a stable identity and one unbranched chain of
immutable revisions. Each revision is complete. A correction names the expected
current revision and gives a reason.

**Reason.** Links and outcome reviews gather over years and must survive a
correction, so they attach to the decision. M011's observation chain is the
closer model.

**Rejected.** Editing in place, which lets hindsight replace the original.
M010's evidence pattern, where a replacement is a new record that starts without
the old links.

**Blocks** #78.

#### J2. Whether a changed mind is a correction

**Recommended.** No. A revision corrects the record. A changed mind, or a
proposal that is later decided, is a new entry with an optional
`FollowsDecisionId` to an earlier decision of the same household. Several
entries may follow one. The link is fixed when the entry is recorded.

**Reason.** Otherwise hindsight can pass for the original reasoning. The database
cannot detect intent, so pages show the recorded time and reason of every
revision.

**Rejected.** One entry that changes over time, for the reason above. A follow
link that can be corrected by revision: it would allow cycles. The cost is that
a wrong follow link stays, as in J9.

**Blocks** #78, #81.

#### J3. Which dispositions exist

**Recommended.** `PROPOSED`, `ACTION` and `NO_ACTION`.

**Reason.** PR-014 covers proposed actions, and `DATA_CAPTURE.md` covers a
reason for no action. `PROPOSED` is a state of a note. It is never a submitted
command or an approval.

**Rejected.** A fourth state such as "executed". Transaction links show that, and
a stored state could disagree with them.

**Blocks** #78.

#### J4. Whether a decision keeps a copy of the valuation it used

**Recommended.** Yes, as an optional valuation context on a revision: the query
inputs plus a frozen headline. The headline is completeness, currency, the
nullable total or known subtotal, the method and freshness codes, and the
capture time. The server derives it. The caller sends back the headline it
reviewed, and a mismatch stores nothing.

A corrective revision says what happens to the context:

- **keep** the predecessor's headline and its original capture time unchanged;
- **replace** it with a new capture; or
- **remove** it.

The page preselects "keep".

The copy is labeled as a non-authoritative snapshot, and no calculation reads
it. This must get the same answer as M012's stored monthly review (D3, D4). One
difference is deliberate: a review is derived again whenever it is opened, while a
decision derives a fresh valuation only on request, because it records a moment
and is never "stale".

**Reason.** M011 derives valuations on request and gives them no stored identity.
A backfilled quote or a backdated posting changes a repeated result, so inputs
alone cannot show what the author saw. "Keep" matters because a spelling
correction made months later would otherwise replace the original figure with
today's.

**Rejected.**

- *Inputs only.* It cannot answer "what did we see then?".
- *All valuation lines.* It would create a second store of holdings.
- *The selected observation identities as well.* They would explain which quote
  changed. This is reasonable, but it grows with the holdings and is deferred.

**Cost.** The headline cannot say which quote or posting changed, and two changes
that cancel out go unnoticed.

**Blocks** #79.

#### J5. Whether other references need a copy

**Recommended.** No. A revision refers by identity to evidence records,
reconciliation runs, goal versions, policy versions and completed monthly
reviews. Each must belong to the household and have been available on the
decision date:

| Reference | Date that must not be after the decision date |
|---|---|
| Evidence record | Its effective date |
| Reconciliation run | The operating date of its run time |
| Goal or policy version (assumed from M012) | Its effective date |
| Completed monthly review (assumed from M012) | The operating date of its completion time |

Superseded evidence and stale runs may still be referenced, and pages mark them.

**Reason.** These targets are immutable. A run or a review made after the
decision cannot have informed it, but a paper statement may be recorded in the
ledger later than it was read, so evidence uses its own date.

**Rejected.** Copying their content, which duplicates private facts without
adding evidence.

**Blocks** #78.

#### J6. Who the author is, without authentication

**Recommended.** An optional household member as the stated decision owner.
Pages, routes and docs never call it verified. A new choice of member must be
active, as `RecordContributionUseCase` requires. A correction may keep a member
who has since become inactive.

**Reason.** A workspace can have no member at all, so the field cannot be
required. Without authentication the application cannot know who typed.

**Rejected.** A free-text author name, which adds personal data. Requiring a
member, which would block some households.

**Blocks** #78, #80.

#### J7. How generated text is marked

**Recommended.** Each revision and each outcome review carries an origin code:
`HUMAN` or `HUMAN_WITH_GENERATED_TEXT`. The person declares it. If A2 is
accepted as written, do **not** reserve a third code. Check the origin in the
insert trigger rather than in a column check, so that a later milestone can add
a code by replacing a trigger.

**Reason.** A person can paste generated text today, before any agent access
exists, and PRODUCT_REQUIREMENTS asks that such prose be distinguishable. A code
that nothing may write is dead state. Its only benefit was to avoid rebuilding a
guarded SQLite table later, and the trigger gives that benefit without it.

**Rejected.** Reserving `AGENT_GENERATED` in the database and refusing it in the
use cases, which is what #78 and #80 describe today. It is workable, and it is
the better answer if the owners expect agent submission soon.

**Limit.** The code is a declaration. The application cannot detect generated
text.

**Blocks** #78, #81.

#### J8. How outcomes are recorded

**Recommended.** Append-only outcome reviews. Each names the revision it
assessed and one code: `AS_EXPECTED`, `PARTLY_AS_EXPECTED`, `NOT_AS_EXPECTED` or
`INCONCLUSIVE`. A review can be corrected by one superseding review that names it
and gives a reason. Any disposition can be reviewed, including `NO_ACTION`.

**Reason.** Codes allow filtering without implying a computed result. A decision
to do nothing also has an outcome.

**Rejected.** A numeric score, which looks like a measurement. An outcome field
on the entry, which would change the original.

**Blocks** #79.

#### J9. Whether a wrong transaction link can be removed

**Recommended.** No, as for M010 evidence links. The page asks for confirmation
before linking, and a mistake is explained in an outcome review.

**Reason.** It keeps one simple insert-only rule.

**Rejected.** An append-only withdrawal row. It would keep a wrong link from
misleading later readers. It is the main alternative if the owners expect
linking mistakes to be common, and it can be added later as its own table.

**Blocks** #79.

#### J10. Which transactions can be linked

**Recommended.** Posted transactions of the same household, while the current
disposition is `ACTION`. The transaction may be dated before the decision, and
pages show both dates. A `REVERSAL` transaction cannot be linked. If a linked
transaction is later reversed, the page shows that from the ledger, and a
replacement transaction needs its own link. Once a link exists, a revision
cannot change the disposition.

**Reason.** Reasons are sometimes written down late, and a date rule would only
push people to enter a false date. A reversal corrects a record and does not
carry out a decision.

**Rejected.** Requiring the transaction to follow the decision, for the reason
above. Automatic linking, because only a person knows why something was done.

**Blocks** #79.

#### J11. Whether entries can be deleted

**Recommended.** Not in M013. The page warns before recording that the text
cannot be edited or deleted, that a correction keeps the old text, and that
backups hold it in plaintext.

**Reason.** Deletion that ignores backup generations would promise a privacy it
does not deliver. M010 took the same position for evidence.

**Rejected.** Redaction of single fields, which has the same backup problem and
breaks the insert-only rule.

**Blocks** #78, #81.

#### J12. Whether the journal has free-text search

**Recommended.** No. Filter by decision date range, disposition, due state and
exact transaction.

**Reason.** A search term in a GET URL puts private text into browser history,
and the list is short enough to scan.

**Rejected.** Search through POST. It works, but nobody has asked for it yet.

**Blocks** #78, #80.

#### J13. Size limits

**Recommended.**

| Item | Limit |
|---|---|
| Question, alternative label, alternative reason, correction reason | 256 UTF-16 units each |
| Selected action or reason for no action, assumptions, expected outcome, expected portfolio role, risk limits, outcome text, lesson | 2,000 each |
| All free text in one command | 8,000 |
| Alternatives per revision | 10 |
| References per revision | 20 |
| Revisions per decision | 50 |
| Transaction links per decision | 100 |
| Outcome reviews per decision, superseded ones included | 100 |

**Reason.** JSON can escape every UTF-16 unit as six bytes, so 8,000 units need
at most 48,000 bytes and fit the existing 64 KiB body bound with room for the
rest. The counts are product defaults that keep one decision a bounded read.

**Rejected.** Raising the body limit for the journal, which would weaken a shared
bound for one feature.

**Blocks** #78, #79.

#### J14. Whether outcome reviews also keep a valuation copy

**Recommended.** Defer. The reviewer can open the M011 valuation for the review
date.

**Reason.** Adding it later is one new table. It would also invite reading the
difference between two headlines as the result of the decision, which it is not.

**Rejected.** Shipping it now for symmetry with J4.

**Blocks** #79.

## In scope

- A decision journal with immutable revisions, alternatives, references, an
  optional valuation context, transaction links and outcome reviews.
- Journal use cases, Ready-only JSON routes and Ready-only Razor pages.
- One versioned, read-only analysis package composed from existing deterministic
  results.
- A page flow to select, preview, release and later list packages, with an
  immutable release record.
- Additive SQLite migrations, recovery proof and canonical documentation.

The work is delivered as #78 (journal storage), #79 (context, links and
outcomes), #80 (routes), #81 (pages), #82 (package), #83 (release) and #84
(verification). #80 and #81 may be done in either order.

## Out of scope

- Any agent write, proposal import, approval queue, draft command or prefilled
  transaction form.
- Packages for one portfolio.
- Model calls, API keys, outbound requests, agent endpoints and MCP servers.
- New analytics, and any second calculation of an existing figure.
- Gain or performance attributed to a decision.
- Deletion, redaction, attachments, drafts, reminders and free-text search in the
  journal.
- A full export of the ledger (the rest of PR-015), a percentages-only profile
  and scheduled releases.
- Authentication, remote access, household-member management, and changes to
  Today or to the M012 monthly review.

## Required behavior

### Recording and correcting a decision

- A new entry requires a decision date, a disposition, a question and an origin.
  `ACTION` and `PROPOSED` require the selected action. `NO_ACTION` requires the
  reason. Every other field is optional and reads back as absent, never as an
  empty string.
- The decision date cannot be after the operating date. The optional review date
  is on or after the decision date.
- A command looks up its receipt before it reads the clock or the current
  revision. An equivalent retry therefore returns the original result, even on a
  later day or after later revisions.
- A revision that names a stale current revision is refused, and the refusal
  carries the current revision identity. Of two concurrent revisions, one wins.
- A revision may correct any field except the household and the followed
  decision. Its references and dates are checked again as for a new entry.
- Text uses the rules of `EvidenceText`: trimmed, no unsafe control or
  bidirectional characters, no broken Unicode. Limits are those of J13. No text
  is silently shortened.

### Valuation context

- The as-of date is on or before the decision date of its revision.
- Capture derives the valuation inside the same SQLite write transaction that
  stores the revision (D2), then compares it with the headline the caller
  reviewed. A difference is a conflict that stores nothing and returns no
  figures in the error.
- Partial and Unavailable results are stored with their nulls. A null never
  becomes zero. A scope that M011 refuses as too large cannot be captured, and
  the entry can still be recorded without a context.
- "Keep" copies the predecessor's stored headline and capture time without
  deriving anything. It is refused if the corrected decision date is now earlier
  than the as-of date.
- Detail can derive the same query again on request. It shows the stored and the
  fresh result separately and changes neither.
- A late entry shows what the ledger says at capture, not what was known on the
  decision date. Pages therefore show both the decision date and the capture
  time.

### Links, outcomes and due state

- Repeating a link is a no-op. The cap and the disposition are checked inside the
  write transaction, so a race between a link and a disposition change has one
  consistent result.
- An outcome review names the current revision at the time of writing. Its date is
  on or after that revision's decision date and not in the future. A revision
  recorded after a review is marked as such on the page.
- Due state is derived and never stored. The due date is the next review date of
  the latest effective review, or the current revision's review date when no
  review exists. A latest review without a next date means nothing is due.
  "Latest" orders by review date, then recorded time, then identity.
- A decision is due when its due date is on or before the operating date. The
  list evaluates this against one date, carries that date in the cursor, and so
  pages consistently across midnight.
- A follow-up entry does not clear the due state of the earlier one.

### Composing a package

- The composer reads all selected regions from one consistent read-only SQLite
  snapshot. A concurrent posting appears in every region or in none.
- Later facts do not leak into an earlier as-of date. Reconciliation includes runs
  whose evidence date is on or before it. Decision history leaves out outcome
  reviews dated after it and links to transactions executed after it. As in M011,
  facts recorded later but dated earlier are included.
- It reuses the derivations behind the existing use cases. It contains no
  financial arithmetic of its own beyond exact unit conversion to decimal text.
- A region that was not selected is listed as not included. A region that cannot
  be derived is listed as unavailable with its reason codes, and the rest of the
  package is still valid. Corrupt stored data fails the whole package.
- Equal ledger state, selection and method versions give an identical content
  fingerprint after a restart. The fingerprint covers all content except the
  package identity and generation time.
- Apart from those two values, nothing in the content depends on when it is
  generated. Regions carry no derivation time, and due state is evaluated at the
  package's as-of date.
- Composing writes nothing.

### Releasing a package

- Select and preview are GETs that write nothing. Their URLs hold dates, region
  codes and the journal-text choice only.
- The preview shows the exact JSON that would be released. The package identity
  and generation time are shown as placeholders, because release assigns them.
- Release is an antiforgery-protected POST with a page-issued retry key, the
  previewed fingerprint, the destination and, for a hosted service, the
  acknowledgement. The server composes again. If the fingerprint differs, it
  stores nothing and asks for a new review.
- On success it commits the release record and redirects to that record, as
  ADR-008 requires for every state-changing form. No package file is sent before
  the commit.
- The record page offers the download. The server composes the file again with the
  stored identity and time, and sends it only when its SHA-256 equals the stored
  one. If the ledger has changed since, it refuses and points to a new release.
  An old consent is therefore never used for different content.
- The server looks up the retry key before it composes. A repeated submit returns
  the same record, even if the ledger has changed since. The same key with a
  different selection, fingerprint, destination or label is a conflict.
- History says that a record proves approval and release by the application. It
  does not prove that the file was downloaded, sent or read.

### Failure and privacy

- A failed command leaves neither rows nor a receipt. Validation errors preserve
  the user's input on the page.
- Errors carry stable codes. They never echo journal text, member names, amounts,
  fingerprints, keys, SQL or paths. Commands and read models that carry such data
  hide it from `ToString()`.
- An unknown identity and one of another household give the same error.

## Invariants

- The ledger stays the only source of truth. No M013 write inserts, updates or
  deletes a ledger, lot, evidence, reconciliation, market, goal, policy or
  monthly-review row.
- No valuation, allocation, performance or reconciliation code reads the journal
  or a release record.
- Posted transactions stay immutable. A decision never posts, reverses,
  allocates, drafts or prefills one.
- Journal and release rows are insert-only. Corrections add rows.
- A model never does authoritative arithmetic. Every figure in a package comes
  from deterministic code and names its method, date and completeness.
- Unknown is not zero, and unavailable is not empty.
- No binary floating point touches a financial value.
- No project references an LLM, agent or MCP library. M013 adds no outbound
  request, and an update check from M014 would never carry journal or package
  content.
- Nothing in M013 changes loopback hosting, readiness modes, or the rule that
  only `Ready` maps these pages and routes.

## API or UI contract

### JSON routes (new)

All sit under `/api/households/{householdId}/decisions` in a `Ready` host.

| Route | Purpose |
|---|---|
| `GET /` | Current revisions, newest decision first |
| `POST /` | Record a decision |
| `GET /{decisionId}` | Current revision, history, links and reviews |
| `GET /{decisionId}/revisions/{revisionId}` | One revision exactly as recorded |
| `POST /{decisionId}/revisions` | Record a corrective revision |
| `POST /{decisionId}/transaction-links` | Link Posted transactions |
| `POST /{decisionId}/reviews` | Record or correct an outcome review |

- List filters are `decidedFrom`, `decidedTo`, `disposition`, `due` and
  `transactionId`. `pageSize` is 1 to 100 with a default of 50, and `cursor` is
  opaque and bound to the household and filters. Order is decision date, recorded
  time and identity, all descending.
- Record, revise and review require exactly one `Idempotency-Key`. Links are
  idempotent by nature. POST bodies are JSON within the existing 64 KiB bound.
- Detail and revision reads accept `includeFreshValuation=true`, which derives the
  stored query again. The default is false.
- List items hold the question, dates, disposition, origin, due state and counts.
  Other text appears only in detail and revision reads.
- The follow-up entries of a decision are returned as a count and the first 50.
- Amounts are minor units with a currency, as in the existing API. The snapshot
  and a fresh valuation are separate objects.
- Unknown parameters and members are refused. There is no PUT, PATCH or DELETE.
- Every response, errors included, is `no-store`. Each request writes one log
  line with route template, outcome, status, stable code, item count and duration.
- The analysis package has **no** JSON route (A1).

### Pages (new)

- `/plan/decisions` lists entries, with pages to record, read, revise, link and
  review. `/settings/analysis-packages` selects, previews, releases and lists
  packages. Pages call Application use cases directly, as ADR-008 requires.
- Pages are Turkish-first and work without JavaScript, including adding an
  alternative. They use antiforgery, Post/Redirect/Get, page-issued retry keys
  and `no-store`.
- Before recording, a review step shows the full entry, the exact headline that
  will be frozen, and the J11 warning. It also warns against entering passwords
  or account numbers.
- Decision-time content is separate from later links and reviews. Recorded time
  stands beside the decision date. Origin is shown in words, not by colour alone.
- `NO_ACTION` is a complete state with no missing-transaction warning. `ACTION`
  without links is stated as a neutral fact.
- The transaction picker uses the existing bounded ledger search.

### Analysis package (new)

The new `docs/AGENT_READ_CONTRACT.md` is the reference for readers. This
synthetic outline shows the shape, not every field:

```json
{
  "format": "wealthledger.analysis-package",
  "contractVersion": "1.0",
  "packageId": "00000000-0000-0000-0000-000000000001",
  "generatedAtUtc": "2030-02-01T09:00:00Z",
  "asOf": "2030-01-31",
  "scope": { "kind": "HOUSEHOLD" },
  "baseCurrency": "TRY",
  "redaction": { "profile": "MINIMIZED", "journalTextIncluded": false },
  "regions": {
    "valuation": {
      "state": "INCLUDED",
      "asOf": "2030-01-31",
      "method": { "code": "EXAMPLE_VALUATION", "version": 1 },
      "completeness": "PARTIAL",
      "issues": ["EXAMPLE_MISSING_PRICE"],
      "limits": ["EXAMPLE_WITHDRAWALS_NOT_RECORDABLE"],
      "total": null,
      "knownSubtotal": { "amount": "1000.00", "currency": "TRY" }
    },
    "lots": { "state": "NOT_INCLUDED" },
    "performance": { "state": "UNAVAILABLE", "issues": ["EXAMPLE_REASON"] }
  }
}
```

- The file is UTF-8 without a byte-order mark, with a fixed member order.
- Opted-in text sits in members whose names start with `untrusted`, beside the
  origin code.
- The content fingerprint and file SHA-256 are in the release record, not in the
  file.
- The download uses the suffix `.wlanalysis.json` and a name built from the as-of
  date and part of the package identity. It is sent as an attachment with
  `nosniff`, `no-store` and the restrictive content policy that evidence
  downloads use.

## Persistence impact

Three additive migrations follow the last M012 migration, one each in #78, #79
and #83. Their numbers depend on the milestones delivered before M013. All tables
below are new, and their final names may change in review.

| Slice | Tables | Purpose |
|---|---|---|
| #78 | `Decision`, `DecisionRevision`, `DecisionAlternative`, `DecisionReference`, `DecisionCommandReceipt` | Identity, revisions with their children, and ADR-006 receipts |
| #79 | `DecisionValuationContext`, `DecisionTransactionLink`, `DecisionOutcomeReview` | Frozen headline, links and outcomes |
| #83 | `AnalysisRelease` | One row per release, with its retry key |

- All foreign keys are restrictive. `DecisionReference` has one typed, nullable
  column per target and a check that exactly one is set, so each target keeps a
  real foreign key.
- Insert guards enforce household consistency, one successor per revision and per
  review, link status and disposition, origin codes, and dates that SQLite can
  compare. Rules that need the host's time zone stay in Application.
- A command writes its receipt last. The receipt insert requires a complete
  revision, and no alternative, reference or valuation context can be added once
  the receipt exists.
- Update and delete triggers cover every new table.
- One receipt table serves record, revise and review, with one operation code
  each. The version 1 fingerprint includes the valuation choice as an explicitly
  absent member from #78 onward. #79 can then fill it without a version 2. If the
  final shape needs a different form, the fingerprint version is raised and
  version 1 stays replayable, as ADR-006 requires.
- `AnalysisRelease` stores its own retry key, unique per household, as
  `ReconciliationRun` does.
- Indexes serve the list order, the exact transaction filter and release history.
  The due filter derives its result from one household's decisions. Query-plan
  tests must show no scan of the whole table.
- `SqliteDatabaseVerifier` gains representative reads of the new tables, keyed by
  the migration that adds them.
- Existing databases start with an empty journal. `.wlbackup` packages carry the
  new tables without a format change, in plaintext.
- Nothing stores a current balance, a valuation line, a due state or package
  content.

## Acceptance criteria

1. A user can record a decision of each disposition with alternatives,
   references and an origin, and read it back exactly after a restart.
2. A correction adds a revision. Every earlier revision, including its valuation
   context, stays readable exactly as recorded. Direct SQL cannot change or
   delete a journal row or branch a chain.
3. Equivalent retries return the original identities, also after a later
   revision and on a later day. A changed payload under the same key conflicts,
   and concurrent writers get one winner.
4. A captured headline equals what the user reviewed or nothing is stored. A
   later backfill or backdated posting changes the fresh result and not the
   snapshot. A corrective revision that keeps its context keeps the figure and
   the capture time.
5. Only Posted, non-reversal transactions of the household can be linked, only
   while the disposition is `ACTION`. Later reversals are visible.
6. Outcome reviews never change a revision, and due state follows the stated rule
   at day boundaries.
7. Every journal use case is reachable through one documented route and one page
   path, in `Ready` only.
8. A package contains exactly the selected regions. Every figure equals its
   source use case and names its method, date, completeness and known limits.
   Unknown, unavailable, not included, not applicable and zero stay distinct.
9. All regions of a package reflect one ledger state, and equal state gives an
   equal fingerprint.
10. No excluded field appears in a package. Journal text appears only after
    opt-in and only in fields marked untrusted.
11. A selection over a bound is refused and never truncated.
12. No package file is sent without a committed release record and an explicit
    destination. A hosted destination also needs the acknowledgement. Changed
    content is refused until it is reviewed again.
13. Release history shows what was released, when and for which declared
    destination, and does not claim that the file was read.
14. Composing and releasing change no row except the new release record. No
    journal command changes a ledger row, and no agent path can post.
15. Journal text, member names, amounts, identities, keys and fingerprints are
    absent from logs, problem responses, URLs and browser storage, except that
    URLs carry entity identities as existing routes do. No journal or package
    feature makes an outbound request.
16. Pages work by keyboard, without JavaScript and at narrow width, and hostile
    text stays inert.
17. A database upgrades from the last M012 migration, and a fresh one
    initializes. A verified backup restores to an isolated target, and a fresh
    process returns the same journal and release history. No EF model drift
    exists and all repository checks pass.
18. ADR-014 is Accepted, and the canonical documents match the implementation.

## Test scenarios

### Domain

- Dispositions and their required text, date order, text rules and every limit in
  J13 at and just over the boundary.
- Revision chain, review chain, and origin codes.

### Application

- Operating-day boundary for hosts at UTC and on either side of it; replay across
  midnight; stale expected revision; changed payload.
- Reference ownership and each date rule in J5, including a run made after the
  decision date and evidence recorded late.
- Valuation context: match, mismatch, keep, replace, remove, a kept context with
  an earlier corrected date, and Complete, Partial, Unavailable, zero, negative
  and too-large results.
- Due state: no review, a review with and without a next date, a superseded
  review, an inconclusive review, and paging across midnight.
- Package: each region equals its use case; every state stays distinct; each
  bound refuses at one over; a value above 2^53 raw units survives exactly; a
  range that ends after the as-of date is refused; an outcome review or linked
  transaction after the as-of date is left out; and source limits are repeated.
- A canary test fills every text, name and household-chosen code field with a
  marker and finds none in the default package. With the opt-in, only journal
  markers appear.
- A golden synthetic package fails on any shape change without a version change.
- Release: missing destination or acknowledgement, changed content, replay before
  and after a ledger change, and key conflict.

### Infrastructure

- Exact round trips, every guard through direct SQL, atomic rollback, caps under
  concurrent writers, and a link racing a disposition change.
- A late child row after the receipt is refused.
- Snapshot consistency under a concurrent posting, and proof that composing takes
  no write lock.
- Query plans for the list, each filter and release history.
- Migration up, down and up again with unchanged earlier schema and rows, and
  backup, verify and stage readback.

### API or UI

- Each route on success and refusal, strict shapes, the body bound with fully
  escaped text at the maximum, cursor binding, `no-store`, and 404 in every mode
  other than `Ready`.
- Marker text absent from logs and problems, extending the pattern of
  `M010ApiLoggingTests`.
- Page tests for each state, double submit, preserved input, missing antiforgery,
  origin labels and escaped hostile text.
- Release pages: preview equals the downloaded file, download after a ledger
  change is refused, and history wording.
- One Chromium journey: record, revise, link and review a decision; preview,
  release and download a package; record a later decision marked as containing
  generated text; then post a purchase through the existing form. Cover keyboard,
  narrow width and JavaScript disabled.

### Architecture

- No project references an LLM, agent or MCP assembly, following
  `LocalDataBoundaryTests`.
- No analytic code depends on the journal or release types.

## Verification commands

Each child issue adds its focused filters. The full gate is `/wl-verify`, which
runs the steps of `.github/workflows/verify.yml`:

```powershell
dotnet tool restore
dotnet restore WealthLedger.slnx --verbosity minimal
dotnet build WealthLedger.slnx --no-restore --verbosity minimal
pwsh tests/WealthLedger.UI.BrowserTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test WealthLedger.slnx --no-restore --verbosity minimal
dotnet format WealthLedger.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet ef migrations has-pending-model-changes --project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --startup-project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --context WealthLedgerDbContext --no-build
```

#84 also runs `/security-review` and the recovery drill on isolated synthetic
data, following "Synthetic verification workflow" in
[OPERATIONS.md](../OPERATIONS.md).

## Documentation updates

- `DATA_CAPTURE.md`: "Decision journal" with the implemented fields, limits and
  origin rule.
- `DATABASE_DESIGN.md`: the journal and release regions, and "Deferred database
  regions".
- `ARCHITECTURE.md`: "Future agent integration", the read-snapshot flow and the
  new Application areas.
- `SECURITY_OPERATIONS.md`: the package and release boundary, OPS-011, OPS-012,
  and the operator duties from A5 and A9.
- `OPERATIONS.md`: handling, storing and deleting a released plaintext file, and
  the new recovery commands.
- `UX_MVP.md`: "Plan", "Settings" and the screenshot and export statement under
  "Accessibility and privacy".
- `AGENT_READ_CONTRACT.md` (new) and the root `README.md` routes, map and
  export statement.
- `.gitignore`: `*.wlanalysis.json`, with a check beside the existing
  live-data patterns (OPS-002).
- At acceptance: this file, ADR-014, the ADR index and the M013 ROADMAP entries.
- At verification, by the steward: `PROJECT_STATE.md`, `ROADMAP.md` and
  `CHANGELOG.md`.

## Suggested commit boundaries

```text
docs(m013): propose decision journal and governed agent read contract
docs(m013): accept decision journal and governed agent read contract
docs(m013): start decision journal and governed agent read
feat(journal): persist immutable decisions and revisions
feat(journal): record valuation context, executed transactions and outcomes
feat(api): expose bounded decision journal contracts
feat(ui): add local decision journal pages
feat(analysis): compose versioned read-only analysis packages
feat(analysis): review, release and record analysis packages
test(m013): verify journal, disclosure boundary and recovery
docs(state): record verified M013 checkpoint
```

## Risks and rollback

- **Disclosure cannot be undone.** A released file is plaintext outside the
  application. Minimal defaults, an exact preview and consent per release reduce
  the risk. They do not remove it. Storage and deletion of the file are the
  owner's duty.
- **The boundary is not enforced against local programs.** See A9. The documents
  must say so plainly.
- **Private text is permanent.** Journal text stays in the database and in every
  plaintext backup. The page warns before recording.
- **Assumptions about M012 may be wrong.** The region slice (#82) is the most
  exposed and the most likely to need a split. The natural cut is ledger regions
  first and analytical regions second. A split becomes its own issue and PR.
- **#78 is the largest journal slice.** If it grows too big for one PR, the
  references of J5 move to #79. The version 1 fingerprint must then also reserve
  that member.
- **The shared snapshot is unproven here.** The composer needs a read transaction
  that does not take the write lock. The #51 branch has one (D2). #82
  must show that existing read stores work inside it before building regions on
  top.
- **Composing may be slow.** Preview, release and download each derive the package.
  M012 allows a time-weighted return to value up to 400 dates and has not measured
  it. #82 must measure the largest selection before the bounds are fixed.
- **Rollback.** All migrations are additive. If one fails, stop the host and
  follow the accepted restore path with the verified pre-migration backup and the
  matching earlier application version. Entries written after that backup would be lost,
  so assess them first and keep the superseded file. Destructive downgrade is not
  part of normal operation.
