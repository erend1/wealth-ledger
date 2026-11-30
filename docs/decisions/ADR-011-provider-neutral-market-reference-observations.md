# ADR-011: Store provider-neutral market observations for dated valuation

- Status: Accepted
- Decision date: 2026-11-30
- Related milestone: [M011 Market/Reference Observations and Dated Valuation](../milestones/M011_market_reference_observations_and_dated_valuation.md)

## Context

M010 derives positions and lot custody from Posted ledger history through an
execution date. Dated valuation also requires market evidence with explicit
units, sources, and effective dates. Manual entry is the first capture path.
Later provider integrations need a way to supply the same facts without tying
the ledger, valuation method, or stored history to a vendor.

## Decision

Store market observations as durable reference facts in a separate SQLite
region. Household-scoped series use existing asset and currency identities,
explicit quote types and units, and positive E8 values. M011 accepts fund NAV,
equity close, direct FX into the household base currency, and a base-currency
gold bid/ask pair per fine gram. Keep the source business date, optional UTC
observation instant, server-recorded UTC time, and capture method distinct.
Retain the stable source code, label, and optional source reference on each
quote-bearing revision. Manual provenance is attributed by the operator.

For each household, series, and effective date, allow one initial observation
and one unbranched chain of immutable revisions. Replacement and withdrawal
require the expected current revision and a reason. A withdrawal makes the
date ineligible until an explicit replacement restores it. Prior revisions
remain inspectable. Use separate observation command receipts with the scoped
retry semantics of ADR-006. Source references retain their provenance role.

Application owns normalized observation commands, validation, deterministic
valuation, and narrow storage and read ports. Infrastructure owns EF Core and
SQLite mappings, constraints, and snapshot access. The existing JSON API and
local Razor Pages call the Application use cases as peer delivery mechanisms.
The Domain stays independent of provider, persistence, and transport details.

A future accepted provider adapter can translate provider units, dates, and
identifiers into the normalized Application contracts and submit them through
the same validation boundary. A future milestone owns any outbound interface
and its operational and privacy contract. M011 limits capture to manual entry.
Provider SDKs, network calls, jobs, credentials, bulk import, external payload
storage, and symbol mapping are outside its scope.

Derive valuation from Posted ledger and lot facts plus eligible observations
in one consistent read snapshot. The accepted M011 contract governs selection,
freshness, incomplete coverage, signed gold marks, and rounding. Observation
writes affect only market evidence and its receipts. Ledger history keeps its
authority under ADR-001 and ADR-002, and valuation results are derived on
request. Market evidence uses the local migration and recovery boundary in
ADR-007 and the Ready-only delivery boundary in ADR-008.

## Consequences

- Valuation lines trace to durable quote revisions, source dates, and units.
  Historical reruns can change after backdated ledger entries, observation
  backfills, or revisions.
- A single eligible observation per series and date makes source competition
  an explicit correction. The revision and receipt relations need database
  guards and real-SQLite retry, concurrency, migration, and recovery tests.
- Future providers can reuse the accepted contract while vendor formats and
  integration operations stay at the integration boundary.
