# ES/Daily entry-stop admission risk policy

Status: explicit versioned emulator/backtesting implementation; qualification in progress. No approved numeric production defaults, live-order permission or paid-data requirement is introduced.

## Why this policy is separate

The unchanged general futures model takes the maximum of planned loss, composer stress loss and a 20% price-shock scenario. A genuine recorded ES bid/ask of 7,602.25/7,602.75 produces a $76,042.50 charge, so a $50,000 account with the published 1% budget cannot admit one ES. Cash and configured $25,000 margin can fit while the loss budget independently rejects. The legacy policy and this rejection remain covered by tests.

`ES.Daily.EntryStop.v1` is an explicitly selected admission measure for the three existing ES/Daily strategies. It does not reinterpret the stress scenario as small, and does not claim a futures stop guarantees a maximum loss.

## Frozen inputs and calculation

The published `EsDailyStopRiskPolicy` requires an explicit version, risk fraction, whole-round-trip commission in USD and total execution/slippage allowance in ES ticks. Its authoring path publishes a distinct risk identity, configuration schema/version 2 and exact payload hash. The existing path remains schema/version 1. No old publication or journal is rewritten.

The accepted session decision supplies the locked threshold and tick-rounded `TrailDistance`. Risk uses the same full-threshold rounding as `EsDailyMonitoring.Start`: `ceil((threshold - 1e-10) * 4) / 4`. Monitoring anchors the initial stop at the **actual fill**, at `fill - direction * TrailDistance`. Risk therefore measures the actual-fill-to-initial-stop distance, rather than distance from DC to a provisional signal price. Morning bullish and afternoon bullish fade use their own locked threshold; afternoon bearish extension retains its fixed 15-point rule. Existing entry, target, trailing and flatten rules do not change.

For one ES:

```
stop movement USD = frozen TrailDistance * 50
execution allowance USD = explicit total allowance ticks * 0.25 * 50
admission LossCharge = ceil_to_cent(stop movement USD
    + explicit round-trip commission USD
    + execution allowance USD
    + explicit incremental loss reserve USD)
effective budget = min(normal Fund/deployment per-trade limit,
    available settled risk capital * explicit risk fraction)
    * existing market-condition risk multiplier
```

Commission is included once in this charge. The matching new composition profile and quantity-specific emulator margin quote use half of the explicit round-trip commission for opening fees. Required funding, variation reserves, margin, gross notional, Greeks and aggregate/position/contract caps remain independent normal controls; this policy authorizes at most one ES. The ordinary financial ledger posts actual commissions and actual fill-derived P&L, not the risk estimate. Stop gaps and worse execution are recorded as actual outcomes; the estimate never clips them.

The original 36-scenario calculation still runs. `ScenarioLoss`, unbounded `MaximumLoss = null`, gross notional and Greeks remain in the result alongside explicit loss basis, initial trailing distance, commission and allowance. The Portfolio candidate retains its original stress field and carries separate typed stop-admission evidence, so the normal Portfolio owner recomputes the admission charge without silently replacing stress evidence. Risk later recomputes the same measure before reserving capacity.

## Persistence and selection

The configuration, reduced sizing policy, command, source decision and result are hashed through existing owning actors and event-sourced preparation. The frozen risk command appends ES/Daily source evidence at MessagePack key 28. Reduced policy keys 3–5, result keys 12–15 and Portfolio candidate key 36 are append-only. Historical null values retain the old algorithm and semantic JSON shape. The new policy fails closed on absent provenance, wrong strategy/direction/contract, wrong ES multiplier, unsupported scope or changed trailing distance.

Only a frozen, explicitly chosen isolated host preset supplies the override to catalog authoring/publication. Generic Development/live/default authoring continues to use the old policy. Capital is a run input; the frozen financial recipe derives normal Portfolio/Fund definitions from that capital without increasing its risk caps or changing the one-contract limit.

## Qualification

Technical test inputs are explicitly **not approved product defaults**: 15 ES points, $2 round-trip commission, two total allowance ticks and zero incremental reserve give `$750 + $2 + $25 = $777`. An explicit 2% budget on $50,000 gives $1,000 and can fit; 1% gives $500 and rejects. The genuine recorded price still reports the $76,042.50 shock scenario. Tests also cover all three policy directions, independent cash/margin rejection, fixed-one-contract sizing, tampered stops, absent version-2 inputs, configuration hashing, serialization and original-policy rejection.

Controlled financial/emulator store round trips demonstrate principal-free futures cash, actual gain/loss and once-only fees, retained/released actual margin, restart basis and journal idempotency. These are distinct from the required genuine historical strategy actor round trips. Full P4 acceptance requires actual session decisions, normal actor preparation, ordinary opening and closing, and final ledger/emulator/position/reserve reconciliation; numerical admission alone does not satisfy it.
