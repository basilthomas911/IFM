# Morning Bull dual extension stop — frozen entry ATR and cost-covered breakeven

Date: 2026-12-21. Completed offline research comparison; no application or selected-policy change.

## Requested rule implemented

Keep the original Morning Bull entries, filters, initial full-threshold stop, one-ES capacity, original costs and session cutoff. At the first upward overshoot-extension event after entry, **hold the position instead of taking the original extension exit** and activate two stop levels:

1. **Cost-covered entry floor:** entry plus the minimum whole ES ticks covering the complete original round-trip modeled costs, including commissions and retained slippage. At $29.50/$29.48 cost and $12.50 per tick, this is entry+3 ticks (0.75 points), yielding +$8.00/+$8.02 at that observed exit price. Exact zero lies between tick prices. No extra slippage is added and the fill is never invented at the stop level.
2. **Extreme-extension ATR trail:** the actual ITI `TrendExtreme` field minus1.0 times the completed-five-minute ATR14 available at the original entry fill, frozen for the position lifetime. The ATR distance is rounded upward to an ES tick using the actual original indicator value. The anchor follows **every update of the ITI extreme field**, not only overshoot-extended events, and never substitutes a raw-price running high. The active stop ratchets upward as `max(previous active stop, cost-covered floor, updated ITI extreme - frozen ATR)`; lower field resets cannot loosen it.

The original full-T stop applies only before activation. After activation, subsequent extensions update the field/stop but do not automatically exit. Raw observations check stop hits at every original record. Original 15:55 Eastern /12:45 early-session cutoff remains. A stop has priority on a same-row stop/extension/cutoff tie. There is no new EMA/DC exit, time stop, take-profit target, indicator training or entry filter.

This is the clarified user specification: frozen **entry** ATR, complete strategy extreme-field updates, and a floor covering costs. No application code or live runtime was changed.

## Working control and data scope

The working control is unchanged Morning Bull first-extension exits combined with the user-selected **Morning Bear DD1750**. The other two strategy families are unchanged. All original DD2000 research controls and completed comparisons remain preserved.

Both raw-tick years (December2024-November2026) use the same241 original Morning Bull potential entries and the same438 total portfolio offers, with capacity recomputed independently. The research calendar contains482 comparable sessions; the17 legacy-excluded sessions remain excluded. The source pool and entry eligibility are frozen, not newly generated.

## Morning Bull-only results

| Period | Original net | Dual-stop net | Difference | Original max drawdown | Dual-stop max drawdown |
|---|---:|---:|---:|---:|---:|
| Dec 2024-Nov 2025 | $2,624.50 | $3,287.00 | $662.50 | $3,153.00 | $3,364.00 |
| Dec 2025-Nov 2026 | $10,854.84 | $15,179.84 | $4,325.00 | $2,789.38 | $3,482.00 |
| Full two years | $13,479.34 | $18,466.84 | $4,987.50 | $3,153.00 | $3,482.00 |

Both variants accept241 Morning Bull trades,137 winners and104 losers. The104 pre-activation stop exits are unchanged. The dual stop changes137 former extension exits:108 ATR-trail exits,28 cost-covered-floor exits, and one session-cutoff exit. All137 remain net winners in this sample. Fifty-eight improve,78 earn less, and one is unchanged; larger gains on the improved paths produce the net uplift. The largest winner increases from $995.52 to $2,070.50.

This achieves larger winners but also allows more unrealized profit to be given back. Morning Bull's own maximum drawdown increases in both years, even though realized losses and win/loss counts are unchanged.

## Combined four-strategy portfolio

| Period | Working-control net | Dual-stop net | Difference | Control max drawdown | Dual-stop max drawdown |
|---|---:|---:|---:|---:|---:|
| Dec 2024-Nov 2025 | $18,487.00 | $19,149.50 | $662.50 | $6,535.50 | $6,012.50 |
| Dec 2025-Nov 2026 | $23,464.06 | $27,789.06 | $4,325.00 | $2,916.26 | $3,338.50 |
| Full two years | $41,951.06 | $46,938.56 | $4,987.50 | $6,535.50 | $6,012.50 |

Capacity was recalculated, not assumed unchanged. Both portfolios retain the exact same428 accepted entry identities,279 winners and149 losers. There are no added or removed trades in this particular sample. Morning Bear and both afternoon strategies retain identical entries/exits/P&L. The full $4,987.50 portfolio gain comes from changed Morning Bull exits; the entry/capacity bridges reconcile to the cent.

Full-period portfolio maximum drawdown improves by $523.00, but newer-year portfolio drawdown increases by $422.24. These different period curves must not be conflated with Morning Bull's standalone drawdown.

## Annual consistency objective

The working-control yearly net profit difference is $4,977.06 (26.92% higher in the newer year). Under the dual stop the difference becomes $8,639.56 (45.12% higher). Thus this change improves profit in both years but **widens the annual earnings gap**. The added profit is $662.50 in the older year and $4,325.00 in the newer year. This is a material trade-off against the user's stated goal of consistent yearly earning power. Two years do not establish five-year consistency, and no rule is automatically selected.

## Full-period metrics

| Scope / metric | Working control | Dual stop |
|---|---:|---:|
| MorningBullOnly: Win rate | 56.85% | 56.85% |
| MorningBullOnly: Average winner | $387.84 | $424.25 |
| MorningBullOnly: Average loser | -$381.30 | -$381.30 |
| MorningBullOnly: Expectancy per trade | $55.93 | $76.63 |
| MorningBullOnly: Profit factor | 1.3399 | 1.4657 |
| MorningBullOnly: Largest winner | $995.52 | $2,070.50 |
| MorningBullOnly: Largest loser | -$1,204.48 | -$1,204.48 |
| MorningBullOnly: Closed-trade drawdown | $2,724.50 | $2,789.00 |
| MorningBullOnly: Annualized realized-P&L Sharpe proxy | 1.6912 | 1.7135 |
| CombinedPortfolio: Win rate | 65.19% | 65.19% |
| CombinedPortfolio: Average winner | $406.39 | $424.27 |
| CombinedPortfolio: Average loser | -$479.41 | -$479.41 |
| CombinedPortfolio: Expectancy per trade | $98.02 | $109.67 |
| CombinedPortfolio: Profit factor | 1.5873 | 1.6571 |
| CombinedPortfolio: Largest winner | $1,395.50 | $2,070.50 |
| CombinedPortfolio: Largest loser | -$1,579.50 | -$1,579.50 |
| CombinedPortfolio: Closed-trade drawdown | $6,198.00 | $5,505.50 |
| CombinedPortfolio: Annualized realized-P&L Sharpe proxy | 3.0686 | 3.0550 |

Money is net of original modeled costs unless explicitly marked gross. Drawdown uses the same legacy intratrade-extrema method; closed-trade drawdown is separate. Sharpe is the existing realized-session-P&L proxy, including no-trade comparable sessions and sqrt(252) annualization. It is not a newly reconstructed marked-equity-return Sharpe. The study uses the original observed-record exit-price model and does not prove broker execution, stop fill guarantees or financial durability.

## Correct field and ATR qualification

The old native cache exports only direction changes and overshoot-extension events. That cache alone cannot establish the requested complete-field behavior. A small **research-only** exporter was built against the pinned original net10 research DLLs; no application project was rebuilt or changed. It replayed the original detector on the same136 relevant raw days, matched every original cached Bull direction-change/extension event exactly (row, nanosecond time, price, mode, direction, threshold and ATR), and exported every actual `TrendExtreme` value change, including ExtremeChanged, DirectionChanged/reset and OvershootExtended modes.

The exporter also reads the actual original C# `QualifiedIndicators` ATR at each of the241 entry rows. Those values, publication interval ends and tick-rounded distances are frozen in the final inputs. Native field rows/prices match the original raw records. The Python preparation's ATR had first exposed a holiday-gap reset mismatch; the original reset convention was corrected without widening tolerance, and the final candidate uses the actual C# entry ATR. No surrogate ATR or raw-high anchor is used.

The initial v1 preparation failure and v2 extension-only prototype remain preserved. V2 is explicitly marked **not qualified for the requested anchor**. Full-field v3 is the qualified study reported here. Its aggregate results happen to match the prototype in this sample, but that coincidence is not a substitute for complete field data.

## Independent verification and preservation

The generator reproduces all241 original Morning Bull price paths and the exact user-selected DD1750 working portfolio. The independent verifier derives a stop step-function solely from the complete ITI field changes and frozen entry ATR, then queries the latest available step at each raw row. It verifies first crossings without substituting a running raw high or looking ahead to future field updates. It checks cost-covered minimum tick rounding, original entry/cost fields, exit rows/timestamps/prices, extrema and integer-cent P&L for all241 candidates.

Global capacity across all438 offers and all12 scope/period result rows are independently verified. The137 activations,104 unchanged early stops,28 positive-net floor exits, unchanged428 entry identities and P&L bridges are explicit. All original raw/warmup/native inputs and original research DLL hashes remain unchanged. The selected DD1750 study's published artifact hashes were rechecked unchanged.

Only new research scripts, a pure research field-export utility, derived inputs/results and this report were written. No application code/configuration/package, original baseline, DR1/SB1, database or service was modified. Development and full financial lifecycle tests remain stopped. No commit, push, deployment or automatic research-policy promotion occurred. Overall implementation acceptance remains13/20 (65%).

## Evidence and repeatability

Final output: `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/morning-bull-dual-extension-entry-atr-v3/`.

Read `protocol.json`, `prepared-inputs.json`, `field-qualification.json`, the per-day `field-updates`, `run-admission.json`, `all-morning-bull-paths.json`, `paired-paths.json`, `morning-bull-accepted.json`, `portfolio-accepted.json`, `portfolio-capacity.json`, `strategy-contributions.json`, `results.json`, `results.csv`, `pnl-bridges.json`, `execution-receipt.json` and `independent-verification.json`. Monetary output values are exact decimal strings; labeled statistical ratios use floating arithmetic.

`field-exporter/Program.cs` invokes the original pure detector/indicator library without an application host. `run.py` is the research path/capacity comparison and `verify.py` is the independent event-step/financial audit. Result writers refuse overwrite. Retain completed outputs and use a fresh versioned directory for any repeat. Entry-history preparation and the qualified full-field export can be reused with unchanged pins; there is no six-month history rebuild, order submission, emulator or database startup.
