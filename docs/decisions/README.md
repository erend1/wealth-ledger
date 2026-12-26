# WealthLedger Architecture Decision Records

These ADRs preserve accepted rationale behind the ledger core and expose
cross-cutting proposals that still require human acceptance.

| ADR | Status | Decision |
|---|---|---|
| ADR-001 | Accepted | Ledger history is the source of truth |
| ADR-002 | Accepted | Posted transactions are immutable and corrected by reversal |
| ADR-003 | Accepted | Financial values use integer/fixed-point storage |
| ADR-004 | Accepted | LotEntryAllocation replaces disposal-only modeling |
| ADR-005 | Accepted | AssetLot represents acquisition lineage, not custody |
| ADR-006 | Accepted | Command idempotency is separate from external financial references |
| ADR-007 | Accepted | Local data operations are explicit, exclusive, verified, and fail closed |
| ADR-008 | Accepted | The local UI is server-rendered Razor Pages in the existing loopback host |
| ADR-009 | Accepted | Realized lot cost uses deterministic cumulative apportionment and explicit completeness |
| ADR-010 | Accepted | Physical-gold pieces move beside signed lot allocations and gross quantity drives realized-cost apportionment |
| [ADR-011](ADR-011-provider-neutral-market-reference-observations.md) | Accepted | Provider-neutral market observations are durable reference evidence for derived dated valuation |
| [ADR-012](ADR-012-versioned-household-intent.md) | Proposed | Household goals, policy and completed reviews are versioned intent and dated records, separate from the ledger |
| [ADR-013](ADR-013-gain-attribution-and-return.md) | Proposed | Gain, change in value and return derive from ledger facts and dated marks, with explicit unavailable results |
| [ADR-015](ADR-015-installed-app-settings-upgrade-and-update-boundary.md) | Accepted | WealthLedger is delivered as an installed app with local settings, confirmed upgrades, and consented updates |

If a future decision changes one of these, add a new ADR and mark the earlier one Superseded by the new ADR. Do not rewrite accepted history.
