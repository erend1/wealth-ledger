# ADR-013: Derive gain, attribution, and return from ledger facts and dated marks

- Status: Proposed
- Proposed date: 2026-12-25
- Related milestone: [M012 Goals, Allocation Policy, Performance, and Monthly Review](../milestones/M012_goals_allocation_policy_and_performance_review.md)
- Extends: ADR-009
- Related decisions: ADR-001, ADR-003, ADR-010, and ADR-011
- Milestone gates: 12, 15-20, and 22-26

This ADR is a proposal. It becomes Accepted only when the owner accepts M012 and
these gates. If gate 22 defers returns, the "Returns" part is removed first.

## Context

ADR-009 derives the realized cost of a sale and states that it is not a gain. ADR-011
derives a dated value from holdings and observations. M012 combines them to answer three
questions: what did sales and open lots gain, why did the household's value change, and
what return did it earn.

Each question has several defensible answers. A choice made differently in two places
would produce figures that disagree without any error. The choices also outlive M012,
because later analysis will build on them. They are recorded here once.

## Decision

All results are derived on request, for the whole household, from effective Posted facts
and the marks M011 selects. None is accepted from user input or stored as authority.

### Gain

Realized gain of a sale is its consideration, minus additional cash outflows, minus the
cost ADR-009 assigns. Unrealized gain is the mark of a remaining quantity minus its
remaining cost. For a past date, ADR-009's cost is calculated over the full posting-time
sequence of effective sales, and the sales executed on or before the date are then
selected. Remaining cost therefore always agrees with the sale receipts.

Gain stays in the currency of the cost. It is not converted, and different currencies are
not added. A sale that used any Unknown-cost lot has no gain. Open lots give a labeled
known subtotal, with the Unknown quantity and mark beside it.

### Change in value

One classifier decides whether an effective transaction is an external flow, an opening,
an internal exchange, income or a cost. The explanation, the returns and the review all
use it. A reversed original and its reversal are both left out.

    change in value = contributions - withdrawals + openings + investment result
    investment result = income - costs + FX + price movement + rounding

An opening balance is newly recorded wealth. It is neither a contribution nor a return,
and is valued at the mark for its own date.

For each foreign currency with starting value `V0`, rates `R0` and `R1` at the start and
end, and flows or openings `F(i)` at rate `R(i)`:

    FX = V0 * (R1 - R0) + sum(F(i) * (R1 - R(i)))

Everything else in that currency, including its costs and income, is converted at `R1`.
The combined effect of price and rate therefore belongs to price movement, and only
start, end and flow-date rates are needed.

Price movement includes the difference between a trade price and the reference mark, and
is labeled so. A cost already inside a consideration is shown as a cost and added back to
price movement, so it counts once.

Values stay exact until each line is rounded once, half to even. The rounding line holds
the difference from the M011 totals. It is limited to half a minor unit for each rounded
amount.

### Returns

Flows count at the end of their execution date. Openings are flows.

**Money-weighted return** uses the daily growth factor `x` for which the starting value
and flows, compounded over whole days, equal the ending value. A factor is admissible only
if every running balance is zero or more. With a positive starting value, balances rise
with `x`, so at most one admissible factor solves the equation. If none does, there is no
reported rate. The factor is found by integer bisection with a fixed scale and a fixed
stopping rule, so equal inputs always give equal output.

**Time-weighted return** is the exact product of the growth between consecutive flow
dates. It exists only when every flow date has a complete valuation. Missing valuations
are listed and never estimated.

Returns are signed E8 fractions, rounded half to even once. A return is annualized only
for periods of 365 days or more, on an actual/365 basis. The two measures are separate
results and are never presented as interchangeable.

### Completeness

A missing or stale mark, an unsupported effect, or inconsistent history withholds the
affected result with a stable reason code. Partial totals are never subtracted from each
other. Each result states its dates, method code, coverage and oldest quote age.

It also states which activity the product cannot record yet. A missing withdrawal
of base-currency cash dilutes a money-weighted return toward zero and can move a
time-weighted return either way. A missing withdrawal of foreign cash also leaves FX
gain or loss on money that has left. Missing fees and taxes raise a return, and missing
income lowers it. The calculation cannot detect any of them.

## Consequences

Positive:

- figures in receipts, explanations, returns and reviews agree with each other;
- each figure can be traced to transactions, observations and one method; and
- an uncertain result is absent, not approximate.

Costs:

- manual quotes will often leave time-weighted return unavailable;
- correcting history can change every later period, by design;
- a past remaining cost can differ by one minor unit from a calculation that used only
  the sales known at the time;
- the price line mixes market movement with trade-to-mark differences; and
- household scope gives no portfolio performance.

This is household economic analysis. It is not a tax calculation, a performance-reporting
standard or advice.

## Rejected alternatives

### Convert historical cost with a later rate

Rejected because it mixes currency movement into the gain.

### Treat Unknown cost as zero, or share proceeds between lots

Rejected because it invents a gain. Quantity shares are also wrong for gold lots of
different fineness.

### Give the combined price and rate effect to FX

Equally valid. Rejected because one fixed rule is needed, and this one follows from using
the end rate for everything local.

### Treat an opening balance as return, or as a contribution

Rejected because it would report old wealth as profit or as new savings.

### Binary floating point with an iterative root finder

Rejected because the project bans it for authoritative values, and the answer would depend
on the starting guess and tolerance.

### Modified Dietz

Rejected because it adds a third measure that looks like the other two.

### Estimate a missing valuation

Rejected because it hides a gap inside a precise-looking percentage.

## Verification obligations

- Every worked example in M012 is asserted exactly.
- Realized cost agrees with the M008 and M009 receipts, including after a reversal and
  for backdated sales.
- Generated histories satisfy both equations above and the rounding bound.
- Cases with several algebraic roots, a total loss and an out-of-range rate give their
  defined result.
- An architecture test finds no binary floating point in the calculation types.
