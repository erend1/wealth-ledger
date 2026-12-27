# M012: Goals, Allocation Policy, Performance, and Monthly Review

Status: Proposed

Owner: Human and agent

Last reviewed: 2026-12-27

## Proposal record

This contract is a proposal. It authorizes no implementation, and none of its
gates is decided. GitHub issue #63 tracks acceptance and parent issue #62 tracks
the milestone.

Acceptance needs both of these:

- the owner's answer to each of the 38 gates below, recorded here with a date
  and any amendment; and
- issue #51 merged, because M012 builds on the real M011 valuation contract. #105
  merged it, and this document was compared with that source at `db05c47` on
  2026-12-27. Compare it again if the valuation code changes before acceptance.

Implementation starts later than acceptance may. On 2026-12-25 the owner decided
that M014, the installable Windows app (parent issue #91), is delivered after M011
and before M012. M012 can therefore start only after M014 is Verified. The
[M014 contract](M014_installable_app_setup_and_updates.md) was accepted on 2026-12-26
and is not implemented, so compare this document with its verified result before the
start.

Two proposed ADRs belong to this contract:
[ADR-012](../decisions/ADR-012-versioned-household-intent.md) and
[ADR-013](../decisions/ADR-013-gain-attribution-and-return.md).

The sections after the gates describe the recommended answers. If the owner
answers a gate differently, those sections, the ADRs and the affected child
issues change before acceptance.

Names marked **new** are proposals for things that do not exist. The M011 valuation
names used here are on `main`. M011's JSON routes (#52) and pages (#61) are not.

## User outcome

The household can record what it is saving for, the cash it wants to keep
available, and how it wants to spread its wealth. Each month it can open one
review and see how its recorded holdings compare with that intent, what changed
since the last review, and why. It can complete the review, and later see both
what it reviewed and what the same dates show now. Every figure states its date,
method and coverage, and a figure that cannot be supported is withheld with a
reason.

## Current evidence

- **Baseline.** Planned against `origin/main` at `0fa76a3` and compared again at
  `db05c47`. M010 is the verified checkpoint at `875b5cc`. M011 is In Progress: the
  observations (#50) and the dated valuation (#51) are on `main`, and #52, #61 and #53
  are open. See [PROJECT_STATE](../PROJECT_STATE.md).
- **No planning code exists.** Source has no goal, policy, performance or review
  type, table or route. `DATABASE_DESIGN.md`, "Deferred database regions", lists
  "goals and allocation policies". `UX_MVP.md`, "Plan", describes a later
  workflow, and `ReadyShellUiTests` asserts that the shell has no `>Plan<` link.
- **Reusable Domain types.** `BasisPoints` accepts 0 to 10,000 and nothing uses
  it yet. `Money` holds signed 64-bit minor units.
  `AssetType` has nine families. The opening-balance and trade workflows support
  five: Cash, Currency, Fund, Equity and PhysicalGold.
- **Cost.** `RealizedLotCostCalculator` implements ADR-009. It reports known
  amounts per currency and a completeness state. `IFundRealizedCostReadStore`
  and `IPhysicalGoldRealizedCostReadStore` load the lots of one sale or a given
  list of lots. `IInventoryReadStore.ListLotFactsAsync` loads every lot of a household
  with its cost and allocations, but does not say which sales were reversed, so no read
  gives the calculator its effective disposals for all lots.
- **Holdings.** `ListPositionInventoryUseCase` and `ListLotInventoryUseCase`
  derive signed quantities through an inclusive execution date. A past slice can
  be negative, because a disposal may be dated before the acquisition it used.
- **Dated valuation.** `DeriveDatedValuationUseCase` values the household or one
  portfolio on one date, which cannot be after the operating date.
  - `DatedValuation.Completeness` is `Complete`, `Partial` or `Unavailable`. Only
    `Complete` has `TotalMinorUnits`, and only `Partial` has `KnownSubtotalMinorUnits`.
    An empty scope is `Complete` at zero.
  - A `ValuationLine` nets one asset over all accounts in the scope. It has a nullable
    amount in household currency, the selected `Price` and `Fx` with their `AgeDays`,
    issue codes such as `PRICE_STALE` and `FX_MISSING`, and the warning
    `NEGATIVE_QUANTITY`. An asset that nets to zero has no line, except gold whose fine
    weight is not zero.
  - Each amount is rounded once, half to even, and the total adds the rounded amounts.
    Gold is its fine weight at the household's bid. It never needs an exchange rate, even
    when the gold asset uses another currency.
  - Quotes are `Fresh` through seven calendar days. Two codes version the rules:
    `SIGNED_REFERENCE_MARK_V1` and `CALENDAR_DAYS_7_V1`.
  - Only the current revision of a quote counts. When the quote of a date is withdrawn,
    M011 uses an earlier date, subject to freshness. A withdrawal can therefore change a
    past result although the quote selected now was recorded long ago. The list
    recommended in gate 26 names selected quotes only, so it would miss this. That is an
    open question for the owner.
  - An unknown scope, a future date, more than 500 lines, contradictory stored input and
    overflow throw a `ValuationException` for the whole scope, without lines or sums.
    Gold that its lots do not explain exactly is contradictory input.
- **What M012 must add to it.** Loading and arithmetic are separate, but
  `ValuationHoldingDerivation`, `ValuationRequirement` and `ValuationCalculator` are
  internal to Application, and the freshness check is inside the calculator. Nothing
  returns a mark for one lot, account or flow, or in a currency other than the
  household's. `ValuationObservation` has the observation identity but not its record
  time, which `MarketObservation.RecordedAtUtc` holds. The port
  `IValuationReadStore.ListLatestEligibleAsync` can already select a quote for any series
  and date. Holdings are read from the store again for each date, while #69 asks to load
  facts once per request.
- **Cash and Currency.** M011 decides by the asset's currency, not its family, whether a
  rate is needed. Only opening balances, in their evaluator and their SQLite guard,
  require a Cash asset to use the household currency and a Currency asset to use another.
  Asset creation and contributions do not. A Cash asset in a foreign currency is
  therefore possible, and so is a Currency asset in the household currency. How gate 7
  counts them is an open question for the owner.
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
- **Consistent reads.** `IReadSnapshot` runs several reads in one deferred SQLite read
  transaction. A nested call joins the open snapshot, or the open write transaction of
  the same scope, so M012 can combine dates and other reads. In DELETE journal mode,
  which a restored database uses, another connection's commit waits until the snapshot
  ends and fails after its timeout.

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
that governed a past decision. Once a goal or the policy has a first version, its own
answer for an elapsed date no longer changes. The cost is that a mistake found later
stays visible as having governed until it was corrected. One case remains: a new goal
backdated under gate 1 can become the Active goal on past dates that had none, and a
completed review of such a date then turns stale.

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
reversed purchase as incoming money. A trade without a settlement date counts as
settled. Four more rules:

- Every unsettled increase of an eligible asset is subtracted: cash from a sale, and
  also units from a purchase of an eligible fund.
- Unsettled outgoing amounts stay deducted, even when unsettled incoming money will
  pay for them.
- An excluded account is left out whole, so its unsettled amounts are not subtracted
  a second time.
- The result is signed and never raised to zero. An overdrawn eligible account
  reduces the total of the others. A negative result is shown as it is, with the
  full shortfall against the minimum.

**Reason.** A sale changes recorded cash on its execution date, but the money may
arrive days later. The reserve answers "what can we use today", so the cautious
reading is right. A negative figure says that more is committed than has settled;
showing zero would hide that.

**Rejected.** Counting unsettled proceeds as available; matching unsettled incoming
money against unsettled purchases; and showing a negative reserve as zero.

#### Gate 14. Goal progress

**Recommended.** The headline compares the complete value of the goal's scope with
the target, reserve included. For a household goal, a second figure first sets
aside the policy's minimum reserve.

**Detail.** The percentage is rounded down, so it never shows 100% early. It can
exceed 100%, so it cannot use `BasisPoints`. There is no second figure when no
reserve is defined. If the value does not exceed the minimum reserve, the second
figure is withheld with `TOTAL_NOT_POSITIVE` and the headline stays.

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
| Withdrawal of base-currency cash | Too high | Money-weighted: diluted toward zero, so a gain and a loss both look smaller. Time-weighted: usually diluted, but it can move either way |
| Withdrawal of foreign cash | Too high | Either way, because the ledger still shows FX gain or loss on money that has left |
| Fee or tax | Too high | Too high |
| Dividend or income | Too low | Too low |

For example, a household holds 500.00 in a fund and 500.00 in cash. It takes the
cash out on day 1 and cannot record it. The fund grows 10% by day 30. The ledger
shows a money-weighted return of 5%. The true figure is 9.66%. If instead the 500.00
was foreign cash, the fund stayed flat and the rate rose 20%, the ledger shows 10% and
the true figure is 0%.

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
the completion time of the previous review, as gate 30 defines it. A first review has
no such instant, so it says that there is no earlier review instead of showing an
empty list.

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

**Detail.** The previous review is the one with the latest review date before this
review date, among completed reviews that have not been superseded.

- It depends on review dates, not on the order of completion, so reviewing an older
  date later still finds the right one.
- When a date is reviewed again, the review being superseded is not the previous
  review, because it has the same date. The new review may use another start date.
- A first review has no default, and the user enters the start date.
- Completing a review for an older date changes no later review.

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

## In scope

- Versioned household goals and one versioned household policy, with history.
- Derived allocation, liquid reserve, goal progress, realized and unrealized gain,
  change in value between two dates, and period returns.
- A monthly review that can be completed, read back, superseded and reported as
  stale.
- Bounded local JSON operations, Plan and review pages, and an extended Today.
- Additive SQLite migrations and same-workspace recovery verification.

## Out of scope

- Live prices, imports, automatic orders, forecasts, optimization, benchmarks and
  tax figures.
- Suggested trades or amounts, and any agent access. Those belong to M013 or later.
- New ledger workflows, including withdrawal, income, fee, tax and adjustment.
- Creating portfolios, named asset groups, looking inside a fund, portfolio
  performance, and goals in another currency.
- Decision-journal fields, reminders, notifications, exports, and stored analytics
  other than the completed review.
- Any change to an M002-M011 contract, or to M011 selection, freshness, marks or
  rounding.

## Required behavior

### Goals and policy

- A goal holds its household and optional portfolio. A version holds a name (1-120
  characters), an optional purpose (up to 500), a positive target, the horizon,
  the status, a rationale (up to 2,000), the effective date and the UTC record
  time.
- A portfolio goal needs an Active portfolio of the same household when it is
  created. It stays readable and can be revised if the portfolio is later closed.
- A policy version holds a rationale, optional guidance text (each up to 2,000
  characters), dates as above, and these optional parts:
  - **Reserve:** a positive minimum, at least one eligible asset, and any excluded
    accounts of the household.
  - **Allocation:** one minimum, target and maximum per listed family.
  - **Limit:** a maximum single-asset weight, from 1 to 10,000 bp.
- Reading a date returns the version in effect with its identity. "No goal", "no
  policy", "part not defined" and "family not in policy" are separate results, and
  none of them reads as zero.
- An invalid command, a stale expected version, or a failed write leaves neither a
  version nor a receipt. Concurrent writers against one expected version produce
  one winner; the others get a sanitized conflict.
- A stored version that breaks a Domain rule makes the read fail closed.

### Comparison on a date

- Allocation, reserve and goal progress come from one consistent snapshot of the
  ledger, the observations and the versions in effect on that date.
- Family status is decided by exact integer comparison, never from the displayed
  weight: `value x 10,000` against `bound x total`. Displayed weights are rounded
  half-even to basis points and are not adjusted to sum to 10,000. Deviation is the
  displayed weight minus the target.
- A value equal to a bound is within the range. Weights need no policy; status and
  deviation do.
- An incomplete valuation, a negative line, or a total of zero or less gives no
  weights. Incomplete means `Partial` or `Unavailable`. A negative line is one with the
  M011 warning `NEGATIVE_QUANTITY`.
- The reserve values each eligible asset once, on its signed available quantity, with
  the M011 mark. The unsettled amount is the value before the deduction minus the
  available value, so the figures add up. The reserve needs only its own assets, so
  a missing gold quote does not block it. A missing or stale quote for an eligible
  asset that is held withholds the whole reserve.
- The available quantity can differ from the quantity of the M011 line, so the reserve
  does not reuse the line amount. An asset that nets to zero over the household has no
  line, but can still have an available quantity. Its quote is then selected with the
  same M011 rules.
- Progress is calculated only for goals whose version in effect is Active. An
  incomplete valuation of the goal's scope, or a value of zero or less, gives no
  percentage. A negative line alone does not withhold it. The result also shows how much
  of the value is base-currency cash and how much is marked to market.

### Gain

- **Realized gain** covers effective sales executed in the period. It is the
  consideration, minus additional cash outflows, minus the cost from
  `RealizedLotCostCalculator.Compute`. There is no second cost formula.
- **Unrealized gain** at a date is the mark of the remaining quantity minus the
  remaining cost. The remaining cost is the original cost minus the realized cost
  of effective sales executed on or before that date.
- The mark uses the price M011 selected, in the currency of that price. This is the
  asset's own currency, or the household currency for gold. It is rounded once to that
  currency's minor units. A missing exchange rate does not block a gain that never
  leaves its currency.
- A lot whose purchase was reversed contributes neither cost nor quantity.
- Cost and mark in different currencies, a negative lot quantity on the date, or a
  held quantity that no lot explains gives a reason code and no gain. For gold, M011
  already refuses the whole valuation in the last case.
- Foreign cash has no acquisition cost, so it has no gain here. Its movement
  appears as FX in the change explanation.

### Change in value

- Every transaction is classified once, by one classifier that the change
  explanation, the returns and the review share:

| Effective transaction | Treatment |
|---|---|
| Contribution, Withdrawal, in cash or foreign cash | External flow, converted at the rate selected for its execution date |
| OpeningBalance | Its own line, at the mark for its execution date |
| Buy, Sell, Transfer | Internal, no flow; recorded costs count |
| Dividend, Income, in cash or foreign cash | Income |
| Fee, Tax, in cash or foreign cash | Cost |
| Adjustment, Expense, CorporateAction, a flow, income or fee in an asset that is not cash or foreign cash, or any trade across currencies | `UNSUPPORTED_EFFECT`, and no result |

- A gold trade paid in a foreign currency is a trade across currencies here, because
  M011 quotes gold in the household base currency.
- A reversed original and its reversal are both left out.
- `AdditionalCashOutflow`, `IncludedInConsideration` and `WithheldFromProceeds`
  count once each as costs. `InformationalOnly` never counts, and spread is not a
  cost.
- **Investment result** = change in the M011 total - contributions + withdrawals -
  openings. It splits into income - costs + FX + price movement + rounding.
- For each foreign currency, FX is the starting value times the change in rate,
  plus each flow or opening times the change since its own date. Everything else in
  that currency is converted at the end rate. Physical gold is quoted in base
  currency, so it has no FX part.
- The rounding line can be at most `(n + 7) / 2` minor units, where `n` is the
  number of valued lines at both dates. The seven are the three flow lines and the
  four result lines. A larger value is a defect and fails closed.
- The rate for a currency is selected for the start date, the end date and each flow
  date whenever the calculation above needs it, even if the household no longer holds
  that currency on that date. A Complete valuation does not prove that the rate
  exists, because M011 needs no rate for a currency that is not held.
- If a needed rate, or a start, end, flow or opening mark, is missing or stale,
  the result and its split are withheld and the gaps are named. Flows that can be
  valued still appear.

### Returns

- Flows come from the same classifier: one net amount per date, rounded once, at
  the end of the day. Openings are flows.
- Both measures need a complete start value above zero and a complete end value of
  zero or more.
- **Money-weighted return.** Find the daily growth factor `x` for which the start
  value and the flows, grown by whole days, equal the end value. The period return
  is `x^days - 1`.
  - Use `BigInteger` fixed point at scale 10^40 and truncate after each
    multiplication. Use no binary floating point and no tolerance setting.
  - Bisect on one test: `x` is too low if any running balance is negative or the
    final balance is below the end value. Stop when the bounds differ by one unit
    and take the upper one.
  - Accept it only if it reproduces the end value within one minor unit. Otherwise
    return `NO_ADMISSIBLE_RATE`.
  - The search is bounded by the largest return the result can hold. Beyond that
    it returns `RETURN_OUT_OF_RANGE`. A probe may stop early only when that cannot
    change its answer.
- **Time-weighted return.** Multiply `(value on the flow date - flow) / previous
  value` over every flow date and the end date, as one exact fraction. It needs a
  complete M011 valuation on every flow date.
- Results are signed E8 fractions, rounded half-even once. `BasisPoints` cannot
  hold a negative return.
- **Annualized** figures are `x^365 - 1`. For time-weighted return, `x` solves
  `x^days = period factor` with the same method.
- Every result states its dates, day count, flow timing, method code, oldest quote
  age and the gate 21 limitation. The two measures are separate named fields and
  are never presented as interchangeable.

### Reason codes

Names are proposals. Each is stable text, with its own test.

| Code | Meaning |
|---|---|
| `VALUATION_INCOMPLETE` | A start, end or scope valuation is not `Complete`; the M011 issue codes name the gaps |
| `FLOW_MARK_UNAVAILABLE` | A flow or opening has no eligible fresh mark |
| `UNSUPPORTED_EFFECT` | The period holds an effect M012 cannot classify |
| `TOTAL_NOT_POSITIVE` | Weights, or a goal progress figure, have no positive base |
| `NEGATIVE_LINE` | Weights only: a negative holding makes them meaningless |
| `UNKNOWN_COST` | A sale used an Unknown-cost lot |
| `COST_CURRENCY_MISMATCH` | Cost and proceeds or mark differ in currency |
| `NEGATIVE_LOT_QUANTITY`, `UNALLOCATED_QUANTITY` | The lots do not explain the holding on that date |
| `NO_OPENING_CAPITAL`, `CAPITAL_NOT_POSITIVE` | A return has no base to grow from |
| `VALUATION_MISSING_ON_FLOW_DATE` | Time-weighted return only; lists every such date |
| `NO_ADMISSIBLE_RATE`, `RETURN_OUT_OF_RANGE` | No reportable rate exists |
| `TOO_MANY_FLOW_DATES` | Time-weighted return only: more than 400 flow dates in the period |
| `PERIOD_TOO_SHORT_TO_ANNUALIZE` | Shown beside a valid period return |

### Monthly review

- The start date must be before the review date, and the review date must not be
  after the operating date.
- The review combines the results above from one snapshot and recalculates none of
  them. The versions in effect on the review date govern the whole review, even if
  the policy changed during the period.
- It also shows warnings that are not stored: backup state, price freshness, and
  open reconciliation items from the latest run of each evidence record that has
  not been superseded. "Never reconciled" is separate from "nothing open".
- **Reviewed facts.** This one list is what a completed review stores, what the
  confirmation fingerprint covers, and what staleness compares:
  - both dates, the method versions, and the governing goal and policy version
    identities. The method versions include both M011 codes, for the mark and for
    freshness;
  - start and end totals with their coverage;
  - contributions, withdrawals and openings;
  - investment result, income, costs, FX, price movement and rounding;
  - realized and unrealized gain per currency, with coverage;
  - both returns, for the period and annualized;
  - reserve available, unsettled and minimum;
  - value, weight and status per family, and whether the single-asset limit is met;
    and
  - value, progress, and progress after the reserve, per goal.

  A withheld figure is stored as absent, with its reason code.
- The review also stores its completion time, the optional note and the optional
  next review date. These are not compared.
- Completing sends the fingerprint the user saw. The use case looks up the receipt
  first, then derives the review again inside the write transaction. If the
  fingerprint differs, it writes nothing and returns a conflict; the typed note is
  kept in the form.
- Reviewing the same review date again creates a superseding review that names its
  expected predecessor. There is one unbranched chain per household and review
  date. Nothing is edited or deleted.
- Opening a completed review returns stored and current facts as separate objects,
  with the stale reasons or "not comparable".

### Failure and restart

- Every read is free of side effects. Equal inputs and method give equal results
  after a restart, apart from the derivation time.
- A concurrent write is either seen by the whole read or by none of it.
- M011's limit of 500 valuation lines applies. Above it, results are unavailable
  and no partial figure is returned. M011 reports this, contradictory stored input and
  overflow as an error for the whole scope, not as an issue on one line. Unlike a missing
  quote, such an error leaves every result of that scope without its marks. The reason
  codes above do not name this case yet, and gate 32 does not say whether a review above
  the limit can be completed. Both need an answer at acceptance.

## Worked examples

All amounts are synthetic, in a currency with two minor digits. Every figure below
was recalculated for this draft with exact integers and fractions.

**1. Allocation and reserve.** A family worth 4,000.01 of 10,000.01 displays
4,000 bp, but is above a 4,000 bp maximum: 400,001 x 10,000 = 4,000,010,000, which
is more than 4,000 x 1,000,001 = 4,000,004,000. Three equal families display
3,333 bp each, and the sum stays 9,999. Eligible cash of 1,297.00, of which 300.00
has not settled, gives 997.00 available and a shortfall of 3.00 against 1,000.00.
Starting from no cash, an unsettled sale of 300.00 and an unsettled purchase of
200.00, both of funds outside the reserve, leave 100.00 recorded, -200.00 available and
a shortfall of 1,200.00.

**2. Goal.** 9,999.99 of 10,000.00 displays 9,999 bp and is not reached. With a
value of 9,000.00 and a minimum reserve of 1,000.00, progress is 9,000 bp, and
8,000 bp after the reserve.

**3. Gain.** A lot of 300 units costs 1,000.00. Sale 1 takes 100 units for 400.00
with a 2.00 additional fee.

- Its cost is 333.33 and its gain is 64.67. At a NAV of 4.25 the other 200 units
  are worth 850.00 against 666.67, a gain of 183.33. A second sale of 100 units
  costs 333.34. If sale 1 is reversed, the second sale costs 333.33.
- Adding a 50-unit Unknown lot keeps 183.33 as a known subtotal and shows an
  unmeasured mark of 212.50.
- If the first posted sale is executed on 20 March and the second on 5 March, the
  remaining cost is 666.66 on 10 March and 333.33 on 31 March.
- 10 g of gold at 916,000 ppm with a bid of 60.00 per fine gram is worth 549.60.
  Bought for 600.00, including a 30.00 making charge, its gain is -50.40.

**4. Change in value.** At the start the household holds 1,000.00 cash, 100 units
at NAV 10.00, and 100.00 foreign cash at 30.00: 5,000.00 in total.

| Day | Event |
|---|---|
| 10 | Contribute 500.00 |
| 12 | Buy 20 units for 202.00, including a 2.00 fee, plus a 1.00 additional fee |
| 15 | Contribute 50.00 foreign at 31.00, which is 1,550.00 |
| 28 | End: NAV 10.50, rate 32.00, total 7,357.00 |

| Line | Amount |
|---|---|
| Contributions | 2,050.00 |
| Costs | -3.00 |
| FX: 100 x (32 - 30) + 50 x (32 - 31) | 250.00 |
| Price movement, including trade-to-mark | 60.00 |
| **Change in value** | **2,357.00** |

The investment result is 307.00. Adding 10 units of a second fund as an opening at
7.00, ending at 7.20, gives a change of 2,429.00, openings of 70.00 and price
movement of 62.00.

**5. Price and FX together.** 10 foreign units move from 5.00 to 6.00 while the rate
moves from 30.00 to 33.00. The total is 480.00: FX 150.00 and price 330.00. With the
start rate it would have been 180.00 and 300.00.

**6. Returns.**

| Case | Money-weighted | Time-weighted |
|---|---|---|
| Example 4, with totals of 5,560.00 on day 10 and 7,171.00 on day 15 | 5.092354% | 4.963992% |
| 1,000.00, plus 500.00 on day 365, ending at 1,760.00 on day 730 | 21%, annualized 10% | Needs day 365 |
| 1,000.00 grows to 2,000.00 by day 182, 2,000.00 is added, ends at 2,000.00 on day 365 | -46.357355% | 0% |
| 1,000.00, +100.00 on day 30, -50.00 on day 60, +100.00 on day 90, ending at 1,200.00 on day 120 | 4.653624% | Needs each flow date |
| 100.00, -230.00 on day 1, +132.00 on day 2, ending at 0.00 | `NO_ADMISSIBLE_RATE` | Needs each flow date |
| 1,000.00, no flows, ending at 0.00 | -100% | -100% |

In the second row, the total on day 365 before the flow is counted decides the
time-weighted figure. In the fifth row, daily factors of 1.1 and 1.2 both solve the
equation, and both need a negative balance.

**7. Agreement.** With known costs, one currency, and no income, openings or
transfer costs in the period, the investment result equals the realized gain plus
the change in unrealized gain.

## Invariants

- No M012 command writes a ledger, lot, evidence, reconciliation or observation
  row, and no goal, policy or review value enters ledger arithmetic.
- Current weight, reserve level, progress, gain and return are derived on request.
  None is stored as current state. The completed review stores dated copies that no
  calculation reads.
- Goals, policies and reviews are insert-only. Corrections add a version or a
  superseding review.
- `Money` stays in signed minor units, weights in integer basis points, and returns
  in signed E8 fractions. No calculation type uses binary floating point.
- Unknown, not defined, not applicable, unavailable and zero stay distinct.
- ADR-009 remains the only source of realized cost, and M011 the only source of
  marks.
- The Domain stays independent of persistence and transport. There is no generic
  repository, and versions are written only through their aggregate.
- Names, purposes, rationales, notes and amounts stay out of logs, URLs and browser
  storage. Loopback hosting, `Ready` gating, local assets and antiforgery stay.

## API or UI contract

### API

All routes are **new**, live under `/api/households/{householdId}`, and are mapped
only in the `Ready` branch of `Program.cs`.

| Route | Purpose |
|---|---|
| `GET /goals?asOf=` | Goals with a version in effect on a date |
| `POST /goals` | Record a goal with its first version |
| `POST /goals/{goalId}/versions` | Revise a goal; names the expected version |
| `GET /goals/{goalId}/versions` | One goal's history, paged |
| `GET /policy?asOf=` | The policy version in effect |
| `POST /policy/versions` | Record a policy version; names the expected version, or none for the first |
| `GET /policy/versions` | Policy history, paged |
| `GET /plan-comparison?asOf=` | Allocation, reserve and goal progress on a date |
| `GET /performance?from=&through=` | Gain, change in value and returns for a period |
| `GET /reviews/preview?from=&through=` | The derived review with its fingerprint |
| `POST /reviews` | Complete a review; names the fingerprint and any review it supersedes |
| `GET /reviews` | Completed reviews, stored facts only, paged |
| `GET /reviews/{reviewId}` | Stored and current facts, with stale reasons |

- Every `POST` requires the existing `Idempotency-Key` header. Requests use
  `BoundedQueryReader`, `BoundedJsonBody` and `LedgerEndpoints.TryGetIdempotencyKey`
  and refuse unknown parameters and members. Pages hold 50 items by default and at
  most 100, with cursors bound to the household and filter.
- Amounts travel as minor units with a currency, quantities as raw E8, weights and
  progress as integer basis points, returns as signed raw E8 fractions, dates as ISO
  dates, and enums as stable codes. No JSON value is binary floating point.
- Every nullable figure has its coverage or reason code beside it.
- Every date parameter shown is required. On every route a period starts before it
  ends and does not end after the operating date.
- An unknown identity and one from another household return the same error. A
  changed payload under one key, a stale expected version, a changed review and an
  occupied supersession each have their own stable conflict code.
- Success and error responses are `no-store`. Each request logs one line with the
  route template, outcome, code, count and duration.

### UI

All pages are **new**, Turkish-first, and `Ready`-only. They call the Application
use cases directly, work without JavaScript, and use antiforgery,
Post/Redirect/Get, page-issued retry keys and `no-store`.

| Page | Purpose |
|---|---|
| `/plan` | Reserve, goal progress and allocation on a date |
| `/plan/goals/new`, `/plan/goals/{goalId}` | Record, read and revise a goal |
| `/plan/policy` | Read and revise the policy, with its history |
| `/plan/performance` | Gain, change in value and returns for a period |
| `/plan/reviews`, `/plan/reviews/new`, `/plan/reviews/{reviewId}` | History, the review in progress, and a completed review |

- Every percentage states its denominator and date. Every return states its period,
  method and flow timing.
- Deviation is stated as arithmetic. No page names an asset to buy or sell, a
  quantity, an amount or an urgency, and links to Record carry no prefilled trade.
- The review in progress is a `GET` whose query holds only the two dates. The user
  can leave to record a contribution and come back to figures derived again. No
  draft is stored.
- Stale is a text badge with its reasons and a "review again" action, following
  `/reconcile/runs/{runId}`.
- Today adds holdings by family, the reserve, the valuation date with the oldest
  quote, open reconciliation items, goal progress and the next review date. Each
  region fails on its own. Today shows no return percentage and becomes `no-store`.

## Persistence impact

Three additive migrations after the last one on `main` when M012 starts: goals (#64),
policy (#65) and reviews (#71). The last one on `main` is
`011_MarketObservationPersistence`, and M014 adds none, so they become 012 to 014 unless
the rest of M011 adds one. All tables are **new**, and their names are proposals.

| Migration | Tables |
|---|---|
| Goals | `Goal`, `GoalVersion`, `GoalCommandReceipt` |
| Policy | `PolicyVersion`, `PolicyAllocationTarget`, `PolicyReserveAsset`, `PolicyExcludedAccount`, `PolicyCommandReceipt` |
| Reviews | `MonthlyReview`, `MonthlyReviewFamily`, `MonthlyReviewGoal`, `MonthlyReviewGain`, `ReviewCommandReceipt` |

- Mappings are explicit, codes are stable text in `StableCodeMappings`, and foreign
  keys are restrictive. Reviewed facts are typed columns and child rows, not a
  serialized document, so constraints can check them.
- SQLite guards refuse updates and deletes, version gaps, decreasing effective
  dates, a version after a final goal status, a second Active goal in one scope on
  any date (gate 1),
  weights outside their range, cross-household references, a second successor of one
  review, and a review whose next date is not later.
- The insert of a policy or review receipt requires complete child rows, and no
  child can be added after it. Policy targets must sum to 10,000 at that point.
- SQLite cannot see the operating date. "Not in the future" and "later versions take
  today's date" are Application rules. Readers fail closed on an invalid stored
  version.
- Completeness is checked when the receipt is inserted, so a policy version or a review
  without its receipt is unfinished. Readers treat it as invalid and fail closed.
- The family column accepts every `AssetType` code. Limiting targets to five families
  is a Domain rule, so a later family needs no table rebuild.
- No ledger, master, evidence, reconciliation or observation table changes. No column
  stores a current weight, reserve level or progress.
- Extend `SqliteDatabaseVerifier` with the new tables for each migration. Follow the
  entry for migration 011: it names both new tables and adds one stored observation to
  the representative fingerprint. Migrations 009 and 010 have no entry.
- `ValuationCompleteness` has no stable text code in `StableCodeMappings`. A stored
  review needs one.
- M014 plans a test that refuses a migration with a command outside a transaction, such
  as an EF Core table rebuild. The three migrations only add tables and guards, so none
  needs one. If that changes, M014 requires this contract to decide first how an
  interrupted rebuild is recovered.
- Existing databases start with no goal, policy or review. The `.wlbackup` package
  carries the whole database file and does not change.

## Acceptance criteria

1. A goal can be recorded, revised and read on any date. One Active goal per scope
   holds for every past date, including after a backdated first version. (#64)
2. A policy can be recorded, revised, ended and read on any date. Absent parts read
   as not defined, and targets that do not sum to 10,000 are refused. (#65)
3. Equivalent retries return the original result, including after later versions,
   after the date changes and after a restart. A changed payload under one key and a
   stale expected version are refused. Concurrent writers produce one winner. (#64,
   #65, #71)
4. Goal, policy and review rows cannot be updated or deleted through SQLite, and
   every guard refuses direct SQL that breaks it. (#64, #65, #71)
5. Weights, range status and the single-asset limit match worked example 1, with
   status decided on exact values. Families outside the policy are visible. (#66)
6. The reserve excludes unsettled incoming amounts and excluded accounts, ignores
   reversed trades, and still works when an unrelated quote is missing. (#66)
7. Goal progress matches worked example 2, never shows 100% early, and never adds
   overlapping goals together. (#66)
8. Realized gain agrees with the M008 and M009 receipts to the minor unit. Worked
   example 3 holds, and Unknown cost never produces a total. (#67)
9. The change explanation matches worked examples 4 and 5, adds up to the change in
   the M011 total, stays inside the rounding bound, and satisfies example 7. (#68)
10. Openings appear on their own line, reversed transactions have no effect, and each
    recorded cost counts once. (#68)
11. A missing or stale mark withholds the affected result and names the gap. No
    partial total is subtracted from another. (#66-#70)
12. Returns match worked example 6. Every unavailable result has a stable code.
    Annualized figures appear only for 365 days or more. (#69)
13. An architecture test shows no binary floating point in the calculation types.
    (#66-#69)
14. Every period result, the reserve and goal progress state that withdrawals, income
    and standalone fees and taxes cannot be recorded yet. No bare zero stands for
    withdrawals. (#66-#70, #73, #74)
15. A review combines the other results from one snapshot without a second formula,
    and separates "never reconciled" from "nothing open". (#70)
16. A completed review stores exactly the reviewed facts the user confirmed. A result
    that changed meanwhile is refused and nothing is written. (#71)
17. A completed review survives a restart unchanged, and is reported stale after a
    backdated entry, a reversal, an observation revision or a later version on the
    same day, whenever that changes a reviewed fact. (#71)
18. Changing stored review figures by a test fixture alters no position, valuation,
    comparison or later review. (#71)
19. The API returns the shapes above, isolates households, returns 404 for every M012
    route outside `Ready`, and keeps amounts, names, notes, keys and identities out of
    the log. (#72)
20. A user can record a goal and policy, compare them, and finish the monthly review
    without JavaScript and by keyboard. Validation errors keep the input. (#73, #74)
21. No page or response proposes a trade, an amount or an order of urgency. (#72-#74)
22. Today keeps its backup status and recent activity when an analytical region
    fails, and shows no return percentage. (#74)
23. All M012 commands leave ledger, lot, evidence, reconciliation and observation rows
    unchanged, and the M002-M011 contract tests pass. (#75)
24. A database at the last migration before M012 upgrades, goes back and forward again,
    and keeps its schema objects, rows and derivations. A verified backup restores to an
    isolated target, and a fresh process returns the same goals, policies, analytics
    and reviews. (#75)
25. The full suite, the format check and the EF pending-model check pass, and the
    canonical documents match the implementation. (#75)

If gate 22 defers #69, criterion 12 and the return parts of 11, 13, 14 and 16 are
removed at acceptance.

## Test scenarios

### Domain

- Goal amount, horizon shape, status transitions and text limits. Policy sums of
  9,999, 10,000 and 10,001; every range boundary; duplicate families; an explicit zero
  against an unlisted family; a reserve without eligible assets; an empty first
  version and an empty later version.
- All worked examples at the exact minor unit; midpoints of both signs; overflow;
  minor-unit digits of 0, 2 and 8.
- The rate solver against the closed-form cases, a total loss, the refused
  several-root case, the range limit, 364 against 365 days, and 400 and 401 flow
  dates.

### Application

- Version selection before, on and after an effective date; the operating-date
  boundary; a clock that moved back; a backdated successor goal; a portfolio from
  another household; and a portfolio closed later.
- Every coverage case for each result, including genuine zero, an empty household,
  stale FX with a fresh price and the reverse.
- Each M011 error for a whole scope: more than 500 lines, contradictory stored input and
  overflow. Results that need its marks are unavailable, and no partial figure appears.
- A withdrawn quote with a fresh earlier one, with a stale earlier one, and with none.
- A Cash asset in a foreign currency and a Currency asset in the household currency, as
  the owner decides under gate 7.
- An unsettled sale, an unsettled purchase, the reversal of each, a trade without a
  settlement date, an unsettled amount in an excluded account, an overdrawn eligible
  account beside a positive one, an eligible asset that nets to zero over the household,
  and the negative reserve in example 1.
- Goal progress with the value below, equal to and above the minimum reserve, and with
  a negative line.
- All foreign cash withdrawn in the period, with the end rate present, missing and
  stale.
- The previous review for a first review, a date reviewed again, a superseded earlier
  review, and an older date reviewed after a newer one.
- An unsettled sale recorded late that leaves the available reserve unchanged still
  changes the fingerprint.
- Each row of the classifier table. Withdrawal, Dividend, Income, Fee, Tax and
  Adjustment tests must build transactions through the Domain, because no command
  posts them.
- Flows on the start date, on the end date and one day either side; a reversed
  contribution; a reversed costed trade; a transfer with a fee; foreign costs and
  income at the end rate; and the rounding bound over generated histories.
- Replay before the fingerprint check; a changed result before completion;
  supersession; each stale reason; and "not comparable".

### Infrastructure

- Exact round trips and every guard through direct SQL, including a policy version and a
  review inserted without a receipt, which every read refuses. First-version, revision and
  supersession races from separate connections. Rollback that leaves neither result
  nor receipt.
- One read snapshot across all inputs while another connection writes, and the review
  derived again inside its write transaction.
- The bulk lot-history read agrees with the existing per-sale reads. Query plans use
  indexes, as in `ReconciliationQueryPlanTests`.
- Fresh initialization, upgrade, down and up again, and backup readback for each
  migration. A schema test finds no stored current analytics.
- Ending-migration expectations in `SqliteDatabaseVerifierTests`,
  `SqliteLocalDatabaseMigrationTests` and `OperationsProcessTests`.

### API or UI

- Each route's mapping, limits, conflicts and cursors through
  `WealthLedgerApiFactory`; `Ready` gating; `no-store`; and log privacy in the pattern
  of `M010ApiLoggingTests`.
- Each display state, double submit, missing antiforgery and preserved input. Extend
  `AccessibilityUiTests` and `StableCodeContractTests`. `ReadyShellUiTests` asserts no
  `>Plan<` link, ignoring case, so the navigation label is "Planlama".
- `Today_UsesAnHonestEmptyStateWithoutInventingTotals` keeps its assertions.
- One browser journey: record a goal and policy, start a review, leave to record a
  contribution, return, complete it with a note, make it stale with a backdated
  correction, review again, and read everything after a restart. Run it at 390 px and
  the 200%-equivalent width, and check content overflow inside `main`.

## Verification commands

Run the focused suites named in each issue first. Run the recovery drill only through
the repository's isolated synthetic workflow and the commands in
[OPERATIONS.md](../OPERATIONS.md).

```powershell
dotnet tool restore
dotnet restore WealthLedger.slnx --verbosity minimal
dotnet build tests/WealthLedger.UI.BrowserTests/WealthLedger.UI.BrowserTests.csproj --no-restore --verbosity minimal
pwsh tests/WealthLedger.UI.BrowserTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test WealthLedger.slnx --no-restore --verbosity minimal
dotnet format WealthLedger.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet ef migrations has-pending-model-changes --project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --startup-project src/WealthLedger.Infrastructure/WealthLedger.Infrastructure.csproj --context WealthLedgerDbContext --no-build
```

On verification, record the base and final commit, migration identities, per-project
test counts and the criterion-to-test mapping in this document.

## Documentation updates

- **At acceptance:** this document's acceptance record, ADR-012 and ADR-013, the ADR
  index, and the M012 entries in `ROADMAP.md`.
- **With each slice:** `DATABASE_DESIGN.md` (new regions, and "Deferred database
  regions"), `ARCHITECTURE.md` (aggregates and read flow), `DOMAIN_LEDGER.md`
  ("Derived results"), `DATA_CAPTURE.md` ("Goal and policy facts", and which quotes a
  period needs) and `UX_MVP.md` ("Today", "Plan" and "Monthly review flow").
- **In #75:** `SECURITY_OPERATIONS.md`, `OPERATIONS.md`, the README usage section, and
  any gap that earlier PRs listed.
- **By the steward only:** the status files named in the repository's agent
  instructions.

## Suggested commit boundaries

One PR per child issue, in this order. #69 can be left out.

1. `docs(m012): propose goals, policy, and performance contract`
2. `docs(m012): accept goals, policy, and performance contract` (ends #63)
3. `feat(planning): store versioned household goals` (#64)
4. `feat(planning): store the versioned reserve and allocation policy` (#65)
5. `feat(planning): derive allocation, reserve, and goal progress` (#66)
6. `feat(performance): derive realized and unrealized gain` (#67)
7. `feat(performance): explain the change in value between two dates` (#68)
8. `feat(performance): derive money-weighted and time-weighted returns` (#69)
9. `feat(review): derive the monthly review` (#70)
10. `feat(review): store completed reviews and detect staleness` (#71)
11. `feat(api): expose planning, performance, and review contracts` (#72)
12. `feat(ui): add plan and performance pages` (#73)
13. `feat(ui): add monthly review pages and extend today` (#74)
14. `test(m012): verify browser, privacy, and recovery workflows` (#75)
15. `docs(state): record verified M012 checkpoint`

## Risks and rollback

- **False confidence.** Missing withdrawal, income and fee workflows make values and
  returns wrong without any error. Gate 21's notice and M010 reconciliation are the
  only defenses.
- **Quote discipline.** A period needs fresh quotes near both dates and near each
  foreign contribution or opening. Time-weighted return needs them near every flow.
  Quotes up to seven days old are accepted, so results state the oldest quote's age.
- **Second authority.** Stored review figures could be mistaken for current ones.
  Labels, separate response objects and criterion 18 guard against that.
- **Costly reversals.** Changing the allocation dimension (gate 7) or the denominator
  (gate 9) later would change the meaning of stored targets.
- **M011 is not finished.** The valuation and the snapshot M012 needs are on `main`, but
  #52, #61 and #53 are open and can still change shared code. A later M011 method or
  freshness code makes earlier reviews not comparable.
- **M014 comes first.** Its accepted contract upgrades the database from inside the app
  (#95), so installed households reach the three M012 migrations through it. It also asks
  the first later milestone that adds a migration to repeat its clean-machine update test
  with that real change. That is M012, so #75 must verify that path. M014 changes startup
  modes. It plans no change to the JSON routes, and in `Ready` only additions to the
  data-safety page.
- **Speed and blocking.** Today runs a valuation per load, a review detail derives two
  dates, and a time-weighted return can value 400 dates. For each date, M011 derives the
  holdings from history and runs one query per quote series. None of this is measured.
  Keep a snapshot short and calculate after it ends, because on a restored database a
  long one can make another request's save fail. Completing a review derives it inside
  the write transaction, which blocks every other writer. #69 measures the largest case,
  also in DELETE journal mode, and the 400-date limit can be lowered.
- **Size.** M012 has twelve implementation and verification issues. Deferring #69
  is the cleanest cut.
- **Migration and recovery.** Each migration is additive. Take a verified backup
  first, migrate with the host stopped, and recover through the accepted isolated
  stage and restore path with the matching earlier application. For an installed app,
  follow "Return to an older version" in the M014 contract: the newer console restores
  the backup before the older version is installed. Going down drops goals, policies and
  reviews, so it is for tests, not for household data.
- **Privacy.** Goal names, rationales and notes are private free text. They stay out
  of logs, URLs and backup manifests, and M013 should leave notes out of agent reads by
  default.
