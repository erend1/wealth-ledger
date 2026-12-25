# ADR-012: Keep versioned household intent separate from the ledger

- Status: Proposed
- Proposed date: 2026-12-25
- Related milestone: [M012 Goals, Allocation Policy, Performance, and Monthly Review](../milestones/M012_goals_allocation_policy_and_performance_review.md)
- Related decisions: ADR-001, ADR-006, ADR-009, and ADR-011
- Milestone gates: 1-11 and 27-29

This ADR is a proposal. It becomes Accepted only when the owner accepts M012 and
these gates.

## Context

M012 introduces goals, a minimum liquid reserve and a target allocation. These are
decisions of the household, not economic events. They change over time, and a later
change must not alter what governed an earlier decision.

ADR-001 makes Posted history authoritative and derives everything else. Comparing
derived state with a goal or policy creates figures that are tempting to store, such
as current weight, reserve level and progress. A stored copy could drift from the
ledger and become a second authority.

The household also needs to know what it saw when it finished a monthly review. A
Posted correction keeps the original execution date, so deriving an old review again
can give a different answer. A view that is only derived would silently replace what
the household reviewed. M010 met the same problem with `ReconciliationRun`, which
stores an immutable dated comparison and reports it as stale when the ledger no longer
agrees.

## Decision

**Separate region.** Goals, policies and completed reviews live in their own Domain
types and SQLite tables. Their commands never insert, update or delete a ledger, lot,
evidence, reconciliation or market-observation row. No goal, policy or review value
enters ledger, cost or valuation arithmetic.

**Immutable versions.** A goal and the household policy change only by adding a
version. A version has a number, an effective date and a server-recorded UTC time. Only
a first version may be backdated. Every later version takes effect on the operating date
it is recorded. The version in effect on a date is the highest number whose effective
date is on or before it. Once a goal or the policy has a first version, its own
answer for an elapsed date does not change. A new goal may be backdated into dates that
had no Active goal, which can make a completed review of those dates stale.

**Policy classifies, master data does not.** Which assets and accounts count as liquid,
and how families are weighted, belong to a policy version. Asset, Account, Portfolio and
ledger tables gain no liquidity, target or policy field.

**Absent is not zero.** "No goal", "no policy", "part not defined" and "not in policy"
are explicit results.

**Derived comparisons are never stored as authority.** Current weight, deviation,
reserve level, shortfall, goal progress, gain and return are derived on request and name
their date, governing versions and method.

**One named exception.** A completed review is a dated, non-authoritative record. It
stores the facts the household confirmed, labeled "as reviewed", with their coverage,
method versions and governing version identities.

- It is insert-only. Reviewing the same date again adds a superseding review.
- No calculation reads its figures. A later review may reuse its dates and completion
  time only.
- Every detail read derives the same dates again and shows both. A difference is
  reported as stale, and a changed method as not comparable. The record is never
  refreshed.

It is audit history, not a projection: it cannot be rebuilt from the ledger, because it
records what was shown.

**Retry identity.** Each aggregate has its own ADR-006 receipt table, and every revision
names the version it expects to follow. Receipts are looked up before checks that depend
on the clock or the current version.

**Approval.** Recording a version after review is the approval. No approver identity is
stored, because the local host has no authentication.

## Consequences

Positive:

- a past review can cite exactly the goal and policy that governed it;
- policy can change without touching master data or history; and
- the household can see what a later correction changed.

Costs:

- a mistake found later stays visible as having governed until it was corrected;
- a detail read derives a whole review again, so history lists cannot show staleness;
- two versions of a figure appear side by side, and labels must keep them apart; and
- every stored review figure adds schema that later method changes must respect.

This decision extends ADR-001 and supersedes nothing. ADR-011 keeps valuation results
derived on request. A review stores a dated copy of a headline total, and no valuation
reads it. ADR-009 rejects an authoritative realized-cost table, and a review does not
provide one. If M013 stores a valuation headline in a journal entry, it needs the same
rule.

## Rejected alternatives

### Editable goal and policy rows

Rejected because an edit would rewrite the policy that governed past decisions.

### Versions scheduled for a future date

Rejected because an urgent change could not take effect before a scheduled one.

### Liquidity or target fields on Asset, Account or Portfolio

Rejected because they hold one current value without history, and mix the household's
judgement into the generic ledger.

### Derived reviews only

Rejected because the application could not show what the household saw.

### Using stored review figures as the next opening value

Rejected because it would make the review a second source of truth.

## Verification obligations

- Direct SQL cannot update or delete a version, review or receipt, skip a version
  number, or make two goals Active in one scope on any date.
- Goal, policy and review commands leave every other region unchanged.
- Changing stored review figures by a test fixture changes no position, valuation,
  comparison or later review.
- Replays return the original result after later versions, after the date changes and
  after a restart.
