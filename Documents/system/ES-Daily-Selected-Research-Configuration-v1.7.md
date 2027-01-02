# Selected ES Daily research configuration

**Revision:** 1.7 — Morning Bear VWAP-minus-four exit, no VWAP entry filter.
**Scope:** Research only. This supersedes revision 1.6 for the active research selection; it does not rewrite its freeze or alter Development/application settings.

## Selected strategies

| Strategy | Selected scaling | Core distances |
|---|---|---|
| Morning Bull | Fixed points | `max(10, ATR14 at DC)`; tightening milestone 5 points and exponential seed 0.50 points |
| Morning Bear | Fully fixed | 15-point wave, 7.5-point entry crossing, minimum signal ATR14 10 points, DD1750 |
| Afternoon Bull Fade | Quarter-frozen mean-price factor | `S = prior completed quarter mean observed one-second close / 7400`; Bull wave `max(10*S, ATR14 at DC)` |
| Afternoon Bear Extension | Fixed points | 15-point wave/trail and 7.5-point target distance |

Morning Bull retains the existing extension-activated stop, net-cost breakeven floor, extreme-field tracking and exponential tightening to a minimum of 50% of the locked threshold with the existing rounding. Morning Bear retains its original DC qualification, current-entry completed-five-minute EMA20 < EMA50 < EMA200 check and first subsequent downward-extension exit; no new EMA exit or retry. Bull Fade keeps its midpoint target and locked-threshold trail. Morning Bear now also has the additional VWAP exit defined below. All entries and other strategy rules are unchanged. Raw ATR itself is not scaled.

The factor is constant for a calendar quarter and applies only to Bull Fade. No quarter-opening-price anchor or ATR-volatility scaler remains selected. Existing waves retain their captured factor/threshold. Future quarters use only the previous completed quarter, equal weight per observed second, no forward fill and the unchanged contract-roll convention.

## Calibration and source binding

Morning Bull keeps its monthly six-completed-month calibration algorithm, regenerated from the fixed Bull clock. Do not reuse the prior quarterly-scaled Bull calibration. Bull Fade uses the mean-price Bull clock and its own causal five-session pressure history; Morning Bull uses the fixed Bull clock/history. Both Bear strategies use their qualified fixed Bear clock with their distinct existing eligibility and exit rules. Shared single-position admission still applies across all four.

## Financial policy unchanged

Morning Bear reserves $15,000 per contract for its first 15, then $30,000 for each additional contract. The other three reserve $15,000 per contract at every quantity. Preserve the 10% target / 5% warning buffers, cost-aware reductions, no additions while open, no loss-triggered day lock and global single-position ownership. Above-15 broker margin/execution is unqualified; uncapped quantities are internal-capital research only.

The reference run starts with $50,000, models 26.5% tax on positive annual net trading profit, carries after-tax capital into the next year and charges provisional StoneX $2.19 fees plus one ES tick per executed side ($29.38 round trip). Trading drawdown and common-capital Calmar exclude tax withdrawals themselves; taxes still change later quantities. Normal flattening is 15:45 ET, early-session flattening 12:45 per the qualified calendar. Morning entries remain 09:30–11:00, Bull Fade 13:30–15:00 and Bear Extension 13:30–15:45.



## Morning Bear additional VWAP exit

- **Condition:** `current RTH VWAP < frozen entry RTH VWAP − 4.0 ES points` (strict inequality, using unrounded values).
- **No VWAP entry filter.** Keep original DC qualification, current-entry EMA20 < EMA50 < EMA200 using causally available completed five-minute bars, ATR and crossing rules.
- Calculate cumulative VWAP from genuine same-contract trade price × size from 09:30 ET. Freeze entry VWAP including the entry observation. Evaluate every subsequent observed trade while open, including after 11:00.
- The first qualifying observation requests a close of all remaining contracts, modeled at the next raw observation. Existing DD1750, downward-extension profit exit and scheduled flatten retain priority if earlier or tied. Partial reductions do not reset entry VWAP.
- Four points describes movement in session VWAP, not a four-point trade-price stop or maximum loss. Exact weighted-sum comparisons use 16 ES quarter-points; modeled one-tick slippage is charged in cash per side.


## Qualified selected reference — 2025/2026 compounded

| Period | Trading PnL | Tax paid | Ending after tax | Trading drawdown | DD % | Calmar |
|---|---:|---:|---:|---:|---:|---:|
| 2025 | $127,208.82 | $33,710.34 | $143,498.48 | $22,930.01 | 22.03% | 11.551 |
| 2026 | $588,145.00 | $155,858.43 | $575,785.05 | $95,112.48 | 17.05% | 24.037 |
| 2025–2026 | $715,353.82 | $189,568.77 | $575,785.05 | $95,112.48 | 22.03% | 14.760 |

Reference: 464 trades, 468 independently reconstructed fills, 86 Morning Bear trades, 26 four-point VWAP exits and a maximum of 46 contracts.

Compared with the preserved five-point selection, two-year PnL increases $3,229.72 and maximum dollar drawdown increases $9,667.72. Full-period Calmar rises from 11.839 to 14.760 because the worst percentage drawdown, in 2025, is smaller. The five-point rule has better 2026 percentage drawdown and Calmar. Different compounded quantities affect dollar results. This is in-sample selection after examining the same data; it is not earlier-year, one-contract or live qualification. Above-15 broker terms remain unqualified.

The observed next-tick fill model retains one scheduled flatten 15.414089 ms after its deadline on December 14, 2026. Exact-deadline execution is not claimed.

## Selection and preservation

- [Selected research profile version 8](D:/IFM/Backtesting/Research/selected-research-configuration-v8/profile.json)
- [Three/four/five-point comparison](D:/IFM/Backtesting/Research/morning-bear-vwap-minus4-exit-only-compounded-2025-2026-v1/report.md)
- [Previous five-point selection, preserved](D:/IFM/Backtesting/Research/selected-research-configuration-v7/profile.json)
- [Validation handoff](D:/IFM/Backtesting/Research/selected-research-configuration-v8/validation-handoff.md)

Preserve all previous selection versions and the original 259 frozen references. The prior current pointer and README are archived byte-for-byte under version 8. Original experimental records retain their pre-adoption status; version 8 records subsequent user adoption. Earlier-year and one-contract version 8 controls remain outstanding.

Preserve DR1/SB1/V33/V8/R24. Development remains stopped; IN04 deferred. No application code/configuration, database, broker, deployment or startup changes.