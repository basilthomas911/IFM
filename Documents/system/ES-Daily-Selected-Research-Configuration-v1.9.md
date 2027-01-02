# Selected ES Daily research configuration

**Revision: 1.9 — Fresh entry EMA checks for all four strategies.**

Research selection version 10 supersedes version 9. This records the user's adoption of the completed 2025/2026 research comparisons. Application code and configuration remain unchanged; Development stays stopped and IN04 deferred.

## Entry direction qualification

Keep the original DC EMA qualification and check the current completed five-minute EMA20/50/200 state again at the original executable source entry observation, before parent admission.

| Strategy | Required source EMA state at DC and entry | Strict ordering |
|---|---|---|
| Morning Bull | Strongly Bullish | EMA20 > EMA50 > EMA200 |
| Morning Bear | Strongly Bearish | EMA20 < EMA50 < EMA200 |
| Afternoon Bull Fade | Strongly Bullish | EMA20 > EMA50 > EMA200 |
| Afternoon Bear Extension | Strongly Bearish | EMA20 < EMA50 < EMA200 |

Bull Fade shorts a bullish wave; its required source state is therefore bullish. Morning Bear already had the entry check; the other three now receive the same explicit entry-time qualification.

Use only completed bars available at close plus one second, with first-observed row/time no later than EntryRow/EntryNs. No forming or future bars. A known mismatch rejects that first crossing/extension opportunity; do not wait and retry the same opportunity. Missing required EMA data fails research qualification closed. Filter all independent candidates before global single-position arbitration.

This is not a continuous EMA exit or a recheck on every IOC child, acceptance ticket or later fill. No requirement that the ordering remained unchanged continuously between DC and entry is added.

## Retained strategy and financial rules

The complete retained rules are copied into [profile version 10](D:/IFM/Backtesting/Research/selected-research-configuration-v10/profile.json); [revision 1.8](ES-Daily-Selected-Research-Configuration-v1.8.md) remains the immutable historical strategy reference. Its older result table and fixed-slippage cost model are historical comparators, not the selected IOC results below.

- Morning Bull: fixed max(10, DC five-minute ATR14), monthly six-completed-month calibration, first-extension activation, cost-covering floor, 5% locked-threshold exponential seed every further five points, minimum width 50% of rounded initial width.
- Morning Bear: fixed 15-point wave, 7.5-point crossing, signal ATR14 minimum 10; DD1750 (35-point high-water trail), first downward-extension exit and current RTH VWAP strictly below entry VWAP minus four points. No VWAP entry filter and no EMA-change exit.
- Bull Fade: prior-quarter mean observed one-second closes / 7400, quarter frozen; max(10 times factor, DC ATR14), existing midpoint target and threshold trail.
- Bear Extension: fixed 15-point wave/trail, 7.5-point target. Raw ATR is not scaled.
- Morning windows 09:30–11:00 ET; Bull Fade 13:30–15:00; Bear Extension 13:30–15:45; flatten 15:45 or qualified early close 12:45. One global position, no day lock.
- Morning Bear reserves $15,000 for each of the first 15 contracts and $30,000 for each excess contract; other strategies use $15,000 throughout. Retain 10% target and 5% warning buffers, cost-aware reductions and no additions after the initial entry parent. Above-15 broker terms remain unqualified.

## Execution and costs

Pair this selection with the unchanged [selected IOC policy v1](D:/IFM/Backtesting/Research/selected-research-ioc-execution-policy-v1/policy.json): 30-second entry deadline, at most 20 contracts per clip, 150–750 ms jitter centered around 300 ms after fresh qualifying liquidity, no 25% participation limit, and a one-point adverse bound. Breaching the bound stops additions and urgently closes partial fills; deadline expiry alone retains a protected partial position. Independent urgent exits bypass entry timing restrictions.

Charge provisional StoneX $2.19 per contract per executed side. BBO/latency execution prices already supply price costs; do not add fixed one-tick slippage again. Preserve the $29.38 round-trip sizing reserve separately. Genuine quote coverage is supplemented by explicitly modeled liquidity, with a 100 ms same-price replenishment proxy. Frozen strategy paths and no endogenous market impact remain research limitations. Execution policy v1's original version-9 pairing remains preserved as historical evidence; this document records its new version-10 pairing.

## Qualified selected results

Compounded from $50,000; 26.5% modeled tax on positive annual realized profit, paid at year-end. Taxes reduce subsequent sizing but are excluded from trading drawdown and Calmar. Percentage drawdown and Calmar use the established shared daily-opening-equity contribution index; dollar drawdown is the tax-adjusted trading equity curve. These are modeled USD tax withdrawals, not a determination of Canadian tax liability.

| Period | Trading PnL | Tax | Ending after tax | Trading DD | Trading index DD | Calmar |
|---|---:|---:|---:|---:|---:|---:|
| 2025 | $119,824.08 | $31,753.38 | $138,070.70 | $27,427.58 | 25.07% | 9.557 |
| 2026 | $464,735.26 | $123,154.84 | $479,651.12 | $68,038.22 | 18.21% | 18.480 |
| Both | $584,559.34 | $154,908.22 | $479,651.12 | $68,038.22 | 25.07% | 11.369 |

The selected compounded case has 431 filled positions and a maximum of 38 contracts. The matched control ends at $502,532.86: adoption reduces ending after-tax equity by $22,881.74 and maximum dollar drawdown by $7,173.31. It does not improve full-period Calmar. Four candidate rejections remove two winners and two losers; direct removal improves compounded PnL by $4,725.20, while changed exposure on common positions costs $35,856.82.

At one contract without compounding or tax, selected two-year IOC PnL is $55,679.10 versus $56,061.58 control, a $382.48 decline. Maximum dollar drawdown remains $4,842.72. Adoption is a consistent entry-qualification choice, not a claim of superior returns.

## Evidence and handoff

- [One-contract comparison](D:/IFM/Backtesting/Research/fresh-entry-ema-all-four-single-contract-ioc-2025-2026-v1/report.md)
- [Compounded comparison](D:/IFM/Backtesting/Research/fresh-entry-ema-all-four-compounded-tax265-ioc-2025-2026-v1/report.md)
- [Validation handoff](D:/IFM/Backtesting/Research/selected-research-configuration-v10/validation-handoff.md)

No new research rerun, calibration, download or application test is necessary to record this adoption. C# current-entry direction parity and earlier raw-year validation remain unimplemented/unqualified by this research-only selection. Preserve DR1/SB1/V33/V8/R24 and all prior studies. Full live execution, crash recovery and broker terms above 15 remain outside this adoption.
