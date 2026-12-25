# M012: Goals, Allocation Policy, Performance, and Monthly Review

Status: Proposed

Owner: Human and agent

Last reviewed: 2026-12-25

## Proposal record

This contract is a proposal. It authorizes no implementation, and none of its
gates is decided. GitHub issue #63 tracks acceptance and parent issue #62 tracks
the milestone.

Acceptance needs both of these:

- the owner's answer to each of the 38 gates below, recorded here with a date
  and any amendment; and
- issue #51 merged, because M012 builds on the real M011 valuation contract.
  This document must be compared with that source again before acceptance.

Two proposed ADRs belong to this contract:
[ADR-012](../decisions/ADR-012-versioned-household-intent.md) and
[ADR-013](../decisions/ADR-013-gain-attribution-and-return.md).

The sections after the gates describe the recommended answers. If the owner
answers a gate differently, those sections, the ADRs and the affected child
issues change before acceptance.

Names marked **new** are proposals for things that do not exist. Names marked
**planned by M011** are in the accepted M011 contract but not on `main` yet.

## User outcome

The household can record what it is saving for, the cash it wants to keep
available, and how it wants to spread its wealth. Each month it can open one
review and see how its recorded holdings compare with that intent, what changed
since the last review, and why. It can complete the review, and later see both
what it reviewed and what the same dates show now. Every figure states its date,
method and coverage, and a figure that cannot be supported is withheld with a
reason.

## Current evidence

- **Baseline.** Planned against `origin/main` at `9a8985b`. M010 is the verified
  checkpoint at `875b5cc`. M011 is In Progress: issue #50 is being implemented
  and issue #51 has not started. See [PROJECT_STATE](../PROJECT_STATE.md).
- **No planning code exists.** Source has no goal, policy, performance or review
  type, table or route. `DATABASE_DESIGN.md`, "Deferred database regions", lists
  "goals and allocation policies". `UX_MVP.md`, "Plan", describes a later
  workflow, and `ReadyShellUiTests` asserts that the shell has no `>Plan<` link.
- **Reusable Domain types.** `BasisPoints` accepts 0 to 10,000 and has no
  consumer outside the Domain yet. `Money` holds signed 64-bit minor units.
  `AssetType` has nine families. The opening-balance and trade workflows support
  five: Cash, Currency, Fund, Equity and PhysicalGold.
- **Cost.** `RealizedLotCostCalculator` implements ADR-009. It reports known
  amounts per currency and a completeness state. `IFundRealizedCostReadStore`
  and `IPhysicalGoldRealizedCostReadStore` load the lots of one sale or a given
  list of lots. No read loads every lot of a household with its disposals.
- **Holdings.** `ListPositionInventoryUseCase` and `ListLotInventoryUseCase`
  derive signed quantities through an inclusive execution date. A past slice can
  be negative, because a disposal may be dated before the acquisition it used.
- **Transactions the product can post.** Contribution, OpeningBalance, Buy and
  Sell for funds and physical gold, Transfer for physical gold, and Reversal.
  The Domain also defines Withdrawal, Dividend, Income, Fee, Tax and Adjustment,
  but no use case, route or page posts them. Gate 21 depends on this.
- **Trades use one currency.** Fund and gold trades refuse a price, cash asset
  or cost in another currency. Fund trades and gold trades may carry a
  `SettlementDate` after the execution date.
- **Reversals keep the original dates** and copy no cost components
  (`LedgerTransaction.CreateReversal`).
- **Portfolios.** Only `InitializeCoreLedgerUseCase` creates a portfolio. The UI
  resolves exactly one household (`ReadyHouseholdResolver`).
- **Operating date.** `OperatingDate` in `Application/Common` is the one place
  that turns an instant into the host's business date.
- **Precedents.** `EvidenceCommandReceipt` is a separate ADR-006 receipt table.
  `ReconciliationRun` is an immutable dated comparison that is derived again on
  detail read and reported as stale. `FundSalePlanFingerprint` identifies what
  the user reviewed.
- **Consistent reads.** Write paths open transactions. No read store does, so a
  read snapshot across several queries does not exist yet. M011 plans one.

## Why now

M010 made holdings independently checkable and M011 adds dated values. Together
they supply the inputs that PR-011 and PR-012 need. The monthly review is also
the test in "Product success criteria" of `PRODUCT_REQUIREMENTS.md`: it must
explain changes in wealth from contributions, withdrawals, trades, costs and
market movement, and compare the result with a goal and policy. M013 (decision
journal and agent reads) needs these stable results first.

## Terminology

- **Intent**: a goal or policy the household declared. It is never a ledger fact.
- **Version in effect**: the highest version number whose effective date is on or
  before the date asked about.
- **Family**: an asset's existing `AssetType`.
- **Mark**: the price, and the exchange rate where needed, that the M011
  valuation selects for a date.
- **Period**: the days after the start date, through the end date inclusive.
- **External flow**: capital entering or leaving the recorded household.
- **Effective transaction**: Posted, not a reversal, and not reversed.
- **bp**: basis points. 10,000 bp is 100%.

## Decisions and decision gates

All 38 gates are open. Each has a recommendation, the reason for it, and what
was rejected. The numbering matches issue #63. "Detail" marks a rule the issue
does not state but that implementation needs; accepting the gate accepts it.

These gates matter most, because they are costly to reverse or change what the
household will believe: 7, 10, 13, 21, 22 and 27.

### Goals and policy

#### Gate 1. Goal attribution

**Recommended.** A goal covers the household or exactly one portfolio, fixed for
its life. At most one goal per exact scope is Active. Values of overlapping goals
are never added together.

**Detail.** The first version of a new goal cannot be dated before the last
version of an earlier goal with the same scope. Without this rule a backdated
successor would make two goals Active on the same past date.

**Reason.** `DOMAIN_LEDGER.md` already makes Portfolio the goal attribution, and
M011 values the same two scopes. Only setup creates a portfolio today, so a
mandatory portfolio link would force every goal onto the same one.

**Rejected.** Sharing one asset between goals by percentage, which would be a
second allocation system beside the ledger.

#### Gate 2. Goal amount

**Recommended.** A positive amount in the household base currency, stored with
its currency code. Targets in another currency are deferred.

**Reason.** It compares directly with the M011 total. The cost is that a nominal
target loses meaning under inflation, so the household must revise it.

**Rejected.** Foreign-currency targets now, because every progress figure would
then also depend on a fresh exchange rate.

#### Gate 3. Goal horizon and status

**Recommended.** The horizon is a date, a date range, or flexible. The user
declares Active, Achieved or Cancelled. Derived progress never changes a status.
Achieved and Cancelled are final; a new goal starts a new chain.

**Detail.** A range must not end before it starts. A horizon that has passed is
allowed and shown as passed, so a goal can still be closed late.

**Reason.** PR-012 and `DATA_CAPTURE.md` ask for flexible timing. A market value
that crosses the target today can fall back tomorrow.

**Rejected.** Marking a goal achieved automatically.

#### Gate 4. Versions

**Recommended.** Goals and policies change by adding immutable versions. Each has
an effective date and a server-recorded UTC time. Only a first version may be
backdated. Every later version takes effect on the operating date it is recorded.
On a shared date the highest version wins. No version is dated in the future.

**Detail.** Every version after the first needs a rationale. If the host clock
moves back so that a new version would take effect before the previous one, the
command is refused.

**Reason.** `DATA_CAPTURE.md` requires that a change does not rewrite the policy
that governed a past decision. Once a first version exists, the answer for an
elapsed date no longer changes. The cost is that a mistake found later stays
visible as having governed until it was corrected.

**Rejected.** Editable rows; free backdating, which rewrites past reviews; and
scheduled versions, which would block an urgent change made before their date.

#### Gate 5. Policy boundary

**Recommended.** One policy per household. Each version holds the reserve, the
allocation targets and the single-asset limit together. Any part may be absent.
Absent means "not defined", never zero.

**Detail.** A first version must define at least one part. A later version with
no parts ends the policy.

**Reason.** The household agrees these parts together, and a review can cite one
version.

**Rejected.** Separate reserve and allocation records, which could disagree about
the date they changed; and a policy per portfolio, which is deferred.

#### Gate 6. Liquid reserve

**Recommended.** Each policy version names the eligible Cash, Currency or Fund
assets and any excluded accounts. Liquidity is not a field on Asset, Account or
the ledger.

**Detail.** An account opened later counts unless a new version excludes it. The
minimum is a positive amount in household base currency.

**Reason.** What counts as liquid is the household's judgement and can change.
Account exclusion matters because cash in a pension account would otherwise
overstate the reserve.

**Rejected.** A liquidity flag on master data, which has no history; and physical
gold as an eligible asset, because M011's bid mark leaves out the cost of selling.

#### Gate 7. Allocation dimension

**Recommended.** Allocate by family. Named groups and looking inside a fund are
deferred.

**Detail.** Policy may target only the five families M011 can value: Cash,
Currency, Fund, Equity and PhysicalGold. Cash is the household base currency and
Currency is foreign cash. They are separate families.

**Reason.** Every asset already has a family, so nothing needs to be classified
by hand. The known limit is that a gold fund counts as Fund, not as gold. If the
household thinks in themes such as "gold in any form", named groups should be
chosen now: moving from families to groups later changes the stored targets and
every calculation that reads them.

**Rejected.** Portfolio, which expresses purpose rather than exposure; and targets
for RealEstate, Land, Vehicle or Other, because one such holding would make the
valuation incomplete and hide every weight.

#### Gate 8. Weights

**Recommended.** Each listed family has a minimum, target and maximum in integer
basis points, with `0 <= min <= target <= max <= 10,000`. Targets sum to exactly
10,000. A family that is held but not listed is reported as "not in policy".

**Reason.** With `min <= target <= max`, that one sum also guarantees that the
ranges can be met together. A family listed at zero is different from a family
that is not listed.

**Rejected.** Ranges without targets, which leave deviation undefined; and
adjusting the entered numbers to reach 10,000, which changes the user's intent.

#### Gate 9. Meaning of a weight

**Recommended.** A weight is a share of the complete household valuation, reserve
included. The reserve is a separate check against a minimum amount.

**Reason.** There is one denominator and it equals the M011 total. The meaning
must be settled before targets are stored, because the same number means something
else if the reserve is left out.

**Rejected.** Weights of the amount above the reserve, which would change every
weight whenever the reserve policy changes.

#### Gate 10. Other limits

**Recommended.** One optional maximum weight for a single asset. Loss tolerance,
risk-reduction rules and permitted assets are bounded guidance text that nothing
computes. Review frequency is fixed at monthly.

**Detail.** The single-asset maximum applies to Fund and Equity assets only. Cash,
Currency and PhysicalGold are usually one asset each, so the limit would report
ordinary base-currency cash as a concentration breach. Their family maximum
already bounds them.

**Reason.** PR-012 names risk-reduction rules, so keeping them as text is a
reduction the owner must accept knowingly. A computed rule needs an agreed loss
measure first.

**Rejected.** A computed loss limit in the same milestone that introduces the
return measures it would depend on.

#### Gate 11. Retry identity

**Recommended.** Every goal, policy and review command follows ADR-006, with one
receipt table per aggregate. Every revision also names the version it expects to
follow.

**Detail.** The receipt is looked up before any check that depends on the clock or
on the current version. An old retry therefore still returns its first result.

**Reason.** `CommandReceipt.ResultTransactionId` must reference a ledger
transaction, so that table cannot be reused. The expected version stops two
different edits from overwriting each other silently.

**Rejected.** One generic receipt table for all commands, and last-write-wins.

### Calculation and performance

#### Gate 12. Scope of performance

**Recommended.** Gain, attribution and returns cover the whole household.
Allocation follows the household policy. Goal progress follows the goal's scope.

**Reason.** A gold transfer can cross portfolios. It is internal to the household
but would be an external flow for each portfolio, so it would need a mark on that
date and a split of the lot's cost.

**Rejected.** Portfolio performance in M012.

#### Gate 13. Reserve amount

**Recommended.** Add up the eligible assets by account, leave out the excluded
accounts, and subtract incoming amounts that have not settled by the valuation
date. Show the unsettled amount separately.

**Detail.** Only effective trades count as unsettled. A reversal keeps the
original settlement date and has the opposite sign, so counting it would treat a
reversed purchase as incoming money. Unsettled outgoing amounts stay deducted. A
trade without a settlement date counts as settled.

**Reason.** A sale changes recorded cash on its execution date, but the money may
arrive days later. The reserve answers "what can we use today", so the cautious
reading is right.

**Rejected.** Counting unsettled proceeds as available.

#### Gate 14. Goal progress

**Recommended.** The headline compares the complete value of the goal's scope with
the target, reserve included. For a household goal, a second figure first sets
aside the policy's minimum reserve.

**Detail.** The percentage is rounded down, so it never shows 100% early. It can
exceed 100%, so it cannot use `BasisPoints`. There is no second figure when no
reserve is defined.

**Reason.** The headline agrees with the valuation total. The second figure shows
what is left if the household keeps its reserve after reaching the goal.

**Rejected.** Showing only the reduced figure, which cannot be compared with the
valuation.

#### Gate 15. Past remaining cost

**Recommended.** Apply ADR-009 to the full posting-time sequence of effective
sales, then select the sales executed on or before the date.

**Reason.** Results always agree with the sale receipts. The cost is that a past
date can differ by one minor unit from a calculation that used only the sales
known by then.

**Rejected.** Filtering by date first, which gives different minor units from the
receipt for the same sale.

#### Gate 16. Unknown cost

**Recommended.** A sale that used an Unknown-cost lot has no gain. For open lots,
return a gain for the Known lots only, labeled as a known subtotal, with the
Unknown quantity and its mark beside it.

**Detail.** The known part of a mark is rounded once. The unknown part is the
asset's mark minus the known part, so the two always add up.

**Reason.** Unknown is not zero. One sale's proceeds cannot be split reliably
across lots.

**Rejected.** Sharing proceeds by quantity, which is wrong for gold lots of
different fineness.

#### Gate 17. Gain currency

**Recommended.** Gain stays in the currency of the cost. It is never converted
with a later rate, and gains in different currencies are never added.

**Reason.** Conversion needs an accepted rate for each acquisition date, which
often predates any recorded quote. The effect of exchange rates appears in the
attribution instead.

**Rejected.** Converting historical cost at today's rate, which mixes currency
movement into the gain.

#### Gate 18. Investment result

**Recommended.** Split the result into income, costs, exchange rates, and "price
movement, including trade-to-mark differences". The lines add up exactly.

**Detail.** Each line is calculated exactly and rounded once. A separate rounding
line carries the difference from the M011 totals, which are themselves sums of
rounded lines. It can never exceed half a minor unit for each rounded amount;
"Required behavior" gives the bound, and a larger value fails closed.

**Reason.** The review must explain costs and market movement. The gap between a
trade price and the reference mark cannot be separated without a mark on every
trade date, so the label says that it is included.

**Rejected.** Showing recorded costs as a second deduction. A cost already inside
the consideration would then be counted twice.

#### Gate 19. Combined price and FX effect

**Recommended.** When a foreign asset's price and currency both move, the combined
part belongs to price movement. This follows from converting local movement at the
end rate. The result discloses it.

**Detail.** Foreign-currency costs and income use the end rate too. Without this
rule the lines would need a rate on every cost date, or would not add up.

**Reason.** It needs rates only for the start, the end and the flow dates.

**Rejected.** Using the start rate, which is equally valid but gives the combined
part to FX; and a separate "combined effect" line, which few readers could use.

#### Gate 20. Opening balances in a period

**Recommended.** Newly recorded opening balances get their own attribution line
and count as a flow in returns. They are never profit. Each is valued at the mark
for its own date. Without that mark there is no result.

**Reason.** `DOMAIN_LEDGER.md` separates openings from contributions, and a
cutover can span several dates. Treating an opening as return would report old
wealth as profit.

**Rejected.** Valuing an opening at its acquisition cost, or merging it with
contributions.

#### Gate 21. Missing workflows

**Recommended.** Ship M012 with this limitation shown in every period result, and
also beside the reserve and goal progress. Plan withdrawal, income, and standalone
fee and tax workflows before the household relies on these figures.

**Correction to issue #63.** The issue says that unrecorded spending overstates
returns. That is not generally true:

| Not recorded | Recorded value, reserve, goal | Recorded return |
|---|---|---|
| Withdrawal | Too high | Diluted toward zero, so a gain and a loss both look smaller |
| Fee or tax | Too high | Too high |
| Dividend or income | Too low | Too low |

For example, a household holds 500.00 in a fund and 500.00 in cash. It takes the
cash out on day 1 and cannot record it. The fund grows 10% by day 30. The ledger
shows a money-weighted return of 5%. The true figure is 9.66%.

**Reason.** Calculation cannot detect the gap; M010 reconciliation can. But an
M010 difference can only be closed today by a documented exception or by
correcting a wrong entry. A household that spends recorded cash has no correct way
to record it, and the first figure to go wrong is the liquid reserve.

**Rejected.** Hiding the limitation in documentation, and estimating the missing
flows. **Alternative for the owner:** deliver the withdrawal workflow as its own
small milestone before M012.

#### Gate 22. Returns in M012

**Recommended.** Ship money-weighted return, and time-weighted return with
explicit unavailable results. Issue #69 can be deferred whole without changing the
other issues, apart from removing the return parts of #70 to #74.

**Reason.** Money-weighted return needs only two complete valuations and the dated
flows. Time-weighted return needs a complete valuation on every flow date, which
manual quotes will often lack. The result names the missing dates, and M011 allows
those quotes to be added later.

**Rejected.** Estimating a missing valuation, which hides the gap inside a
precise-looking percentage.

#### Gate 23. Money-weighted method

**Recommended.** Compound daily and solve the rate by integer bisection. Report
only a rate that keeps every running balance at zero or above.

**Reason.** Balances rise with the rate, so at most one such rate exists. The
other mathematical solutions need a negative balance along the way and have no
plain meaning. Whole days avoid fractional powers.

**Rejected.** Binary floating point, which the project bans; Modified Dietz, which
would add a third, similar-looking number; and refusing every period with money
flowing both ways, which would block ordinary months.

#### Gate 24. Flow timing

**Recommended.** A flow counts at the end of its execution date.

**Reason.** Entries carry no time of day, and an M011 valuation already includes
that date's entries.

**Rejected.** Start of day, and half-day conventions.

#### Gate 25. Annualization

**Recommended.** Annualize only for 365 days or more, on an actual/365 basis.

**Reason.** One good month annualized is misleading. The example below earns 5.09%
in 28 days, which would annualize to about 91%.

**Rejected.** Annualizing every period with a warning.

#### Gate 26. Corrections

**Recommended.** List corrections as facts recorded later, without an amount.

**Detail.** The list covers transactions and selected observations that were
recorded after a given instant and affect the period. In a review, that instant is
the previous review's completion time.

**Reason.** Both ends of the period are derived from corrected history, so a
correction is not a movement inside the period. The change from a figure the
household saw earlier comes from the stored review (gate 27).

**Rejected.** A "corrections" line in the attribution.

### Review, API and UI

#### Gate 27. Completed review

**Recommended.** Store a completed review as an immutable record. Derive the same
dates again whenever the review is opened, and show both.

**Reason.** A view that is only derived cannot show what the household saw. A later
correction would replace it silently. M010 accepted the same pattern for
`ReconciliationRun` (Decision 15).

**Rejected.** Derived only; and storing only the dates and the note, which cannot
show what changed.

#### Gate 28. No second source of truth

**Recommended.** Stored figures are labeled "as reviewed" and no calculation reads
them. The next review may reuse the previous review's date, completion time and
next review date, but never a figure.

**Reason.** ADR-001 rejects a second authority. ADR-012 would name the completed
review as the one dated, non-authoritative record.

**Rejected.** Using the last closing value as the next opening value.

#### Gate 29. Staleness

**Recommended.** A review is stale when a stored figure, its coverage, or the
governing goal or policy version differs from what the same dates give now. A
changed method version is "not comparable" instead.

**Detail.** The stored facts, the fingerprint the user confirms, and the staleness
comparison all use one list, given in "Required behavior". A changed input that
leaves all of them equal does not make a review stale. Review history shows stored
facts only, because deriving every review again would be slow; the detail page
reports staleness.

**Reason.** It names the cause. Corrections keep the original dates, so stale past
reviews are normal, and the wording should say so.

**Rejected.** Marking a review stale on any new write.

#### Gate 30. Period

**Recommended.** The user gives a start date and a review date. The start defaults
to the previous review's date. "Monthly" is a rhythm, not a calendar rule.

**Reason.** The household records a contribution during the review itself, and a
missed month must still work.

**Rejected.** Fixed calendar months.

#### Gate 31. Review scope

**Recommended.** One household review. Each goal appears at its own scope.

**Reason.** It is one household routine, and transfers between portfolios cancel.

**Rejected.** A review per portfolio.

#### Gate 32. Incomplete valuation

**Recommended.** Withhold the explanation and name the gaps, but still allow the
review to be completed.

**Detail.** This covers ordinary missing or stale quotes. Corrupt data or an
arithmetic overflow still stops the review.

**Reason.** Two partial totals may cover different assets, so their difference
means nothing. Blocking completion would push people to enter weak quotes.

**Rejected.** Subtracting partial subtotals, and blocking completion.

#### Gate 33. Withdrawals in the UI

**Recommended.** Say that withdrawals cannot be recorded yet. Never show a bare
zero.

**Reason.** A zero would claim that none happened.

**Rejected.** Leaving the line out, because the review must account for it.

#### Gate 34. Border with the M013 journal

**Recommended.** A review holds one optional note of up to 2,000 characters and a
next review date. Choices, assumptions and outcomes belong to M013. A journal
entry may link to a review, never the reverse.

**Reason.** `UX_MVP.md`, "Monthly review flow" step 7, asks only for "reasoning or
next review note when useful".

**Rejected.** Structured decision fields in M012.

#### Gate 35. Next review date

**Recommended.** Stored on the review. Prefilled one calendar month after the
review date, editable, and later than the review date.

**Detail.** A month that is too short uses its last day, so 31 January gives
28 February.

**Reason.** One source and no scheduler.

**Rejected.** Reminders and notifications.

#### Gate 36. Planned contributions

**Recommended.** Not stored. The review shows recorded contributions and links to
Record.

**Reason.** A planned amount could be mistaken for a fact, and the real one is
posted during the same review.

**Rejected.** A planned amount on the review or the goal.

#### Gate 37. Allocation proposals

**Recommended.** None. Show the deviation from the range only.

**Reason.** PR-012 says the product "may propose a plan". An amount per asset
reads as advice to buy or sell. Proposals fit the M013 approval boundary.

**Rejected.** Suggested trades, amounts or an order of urgency.

#### Gate 38. Today's valuation date

**Recommended.** Value as of the operating date and show the oldest quote used.

**Reason.** Searching back for the last complete date would run many valuations
for one page load and could show an old total as current.

**Rejected.** The search.

