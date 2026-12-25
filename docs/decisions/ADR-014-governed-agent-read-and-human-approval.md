# ADR-014: Hand agents a released file and keep every write behind a human

- Status: Proposed
- Decision date: none yet; proposed 2026-12-25
- Related milestone: [M013 Decision Journal and Governed Agent Read Contract](../milestones/M013_decision_journal_and_governed_agent_read.md)

This is a proposal under review with issue #77. It takes effect only when the
owners accept it, which waits until M012 is Verified.

## Context

The household wants outside analysis of its recorded finances, often from a
language model. PR-016 allows approved agents to read stable contracts. It
requires every agent write to be a reviewable command that a human confirms.
`AGENTS.md` forbids agents to write to SQLite, bypass Application, do
authoritative arithmetic or post silently. The ROADMAP asks for an ADR on the
agent read contract and the human approval boundary.

Three facts shape the choice:

- The host listens on loopback without authentication. Read routes, posting
  routes and pages share one address. The host cannot tell a person from a
  program.
- No household data leaves the machine through the application today, and the
  host makes no outbound request.
- A language model may follow instructions that it finds in data. Marking text as
  untrusted does not prevent that.

The planned decision journal adds private free text, some of which a person may
have copied from an agent.

## Decision

### Agents read a released file

An analyst or agent receives a JSON file that a person has selected, previewed
and released in the local UI. Agents receive no route, credential, database
access or tool connection. "Approved agent" means whatever a person gives the
file to. WealthLedger registers and identifies no agent.

One Application contract defines the content. A later transport must serve that
same contract, and it needs its own accepted ADR. A transport that lets an agent
connect also needs authentication and an authorization rule that separates
reading from writing before it exists.

### The contract is deterministic, minimal and versioned

- Every figure comes from an existing deterministic Application result. The
  package adds no analytic calculation.
- Every derived region states its date or period, method code and version,
  completeness, issue codes and the known limits of its source. Unknown,
  unavailable, not included, not applicable and zero stay distinct.
- Financial values are exact decimal strings with a unit or currency.
- All regions come from one consistent read snapshot. A selection that is too
  large is refused and never truncated.
- Fields come from an allow-list. Names, household-chosen account and portfolio
  codes, references, notes and attachments are never included.
- The contract has a `major.minor` version. Additive changes raise the minor.
  Removing, renaming or changing the meaning of a member raises the major.

### A person consents to each release

The person declares a destination for every release, with nothing preselected. A
hosted service needs a separate acknowledgement that household data leaves the
machine and cannot be recalled. Consent covers one file. It is never standing.

The application commits an immutable release record before it sends the file. The
record keeps metadata and digests, not the content. It proves what was released,
and it does not prove what was sent, read or retained elsewhere. Text that a
person copies from the preview leaves no record.

### Free text is untrusted

Journal text is left out unless the person opts in for that release. When
included, it sits in members marked untrusted, with its origin code. This helps
an honest reader and is not a security control. The controls are leaving the text
out and giving agent output no path to a write.

Text that a person copies from an agent is marked as generated. The mark is that
person's declaration.

### Every agent write waits for a human

M013 ships no agent write. Any later one must meet all of these rules, in its own
accepted milestone and ADR:

1. The agent submits a proposal. It is stored through an Application use case,
   changes no ledger fact, and expires.
2. A person reviews the complete economic effect and confirms that one proposal.
   Nothing is approved in bulk or by default.
3. Confirmation happens on a surface that the agent cannot use. The host must
   therefore be able to tell the person from the agent, so authentication comes
   first.
4. At confirmation the normal use case validates everything again against current
   state. A proposal based on a state that has changed is refused.
5. Deterministic code does the lot allocation and all arithmetic. Agent figures
   are input to check and never results to store.
6. The posted fact keeps ADR-006 retry identity and a link to the proposal, so
   its origin stays visible.

A journal entry is never a proposal in this sense, and recording one is never an
approval.

### What is not enforced

These rules govern what WealthLedger builds. They do not stop another program on
the same machine. A process under the same operating-system account can call the
JSON routes, fetch and submit a page form, or read the plaintext database even
when the host is stopped. Keeping an analysis agent away from that account is an
operator duty until an accepted milestone adds authentication or isolation.

## Consequences

Positive:

- the read contract works with any model and adds no dependency or listener;
- each disclosure has a preview, a decision and a durable record;
- hostile text in a package cannot reach a write through WealthLedger;
- a later endpoint or adapter can reuse a contract that is already tested.

Costs:

- each refresh is manual, and an agent cannot ask for more detail by itself;
- a released file is plaintext outside the application's control;
- a changed ledger makes an old release impossible to download again;
- the contract version must be maintained as analytics change;
- the declared destination and the origin mark can be wrong.

## Rejected alternatives

- **Agent read endpoints on the present host.** The same address posts
  transactions, and the host cannot tell callers apart.
- **A local MCP adapter now.** It needs those endpoints, adds a dependency and a
  process, and lets the model choose each disclosure.
- **Direct read access to SQLite.** It bypasses Application, exposes every
  private field and makes the agent do the arithmetic.
- **Standing consent for a destination.** The content changes with each release.
- **Storing released content.** It copies derived figures into the database and
  every plaintext backup.
- **A proposal queue without authentication.** An agent on the machine could
  approve its own proposal.
- **Filtering text for injection.** It fails silently and changes a record that
  must stay exact.

## Relation to other decisions

The proposal extends ADR-001, ADR-002 and ADR-006 to agents without changing
them. It keeps the plaintext and backup boundary of ADR-007 and the loopback,
Ready-only pages of ADR-008. ADR-012 and ADR-013 are Proposed for M012 and not
accepted. ADR-015 is reserved for M014, the installable app, which is delivered
before M012. This ADR must be checked against all three before acceptance.
