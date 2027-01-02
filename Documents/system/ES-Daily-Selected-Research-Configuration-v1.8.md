# Selected ES Daily research configuration

**Revision:** 1.8 — Morning Bull 5% locked-threshold seed; Morning Bear four-point VWAP exit.
**Scope:** Research only. This supersedes revision 1.7 for the active research selection; it does not rewrite its freeze or alter Development/application settings.

## Selected strategies

| Strategy | Selected scaling | Core distances |
|---|---|---|
| Morning Bull | Fixed points | `max(10, ATR14 at DC)`; tightening milestone 5 points and exponential seed 5% of the raw locked threshold |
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



## Morning Bull threshold-relative tightening seed

- **Seed:** `0.05 × raw locked threshold`, replacing the fixed 0.50-point seed.
- Keep the threshold `max(10, five-minute ATR14 at DC)` frozen. Seed uses that unrounded value; initial stop width retains upward tick rounding.
- At the first native overshoot extension, retain the cost-covering floor and existing activation behavior. Each further five points of strategy-extreme advancement completes one milestone. Incremental tightening is seed, 2×seed, 4×seed, etc.; cumulative tightening at stage n is `seed × (2^n − 1)`.
- **Minimum width remains 50%** of the tick-rounded starting width, rounded up to a tick. Stop follows the native extreme field with existing downward stop-price tick rounding and never moves backward.
- The original-DC percentage ladder and five-point minimum tested separately are **not selected**. No entry, calibration, signal or other-strategy change is included.


## Qualified selected reference — 2025/2026 compounded

| Period | Trading PnL | Tax paid | Ending after tax | Trading drawdown | DD % | Calmar |
|---|---:|---:|---:|---:|---:|---:|
| 2025 | $129,016.30 | $34,189.32 | $144,826.98 | $22,584.39 | 21.59% | 11.951 |
| 2026 | $603,391.06 | $159,898.63 | $588,319.41 | $96,874.71 | 17.08% | 24.388 |
| 2025–2026 | $732,407.36 | $194,087.95 | $588,319.41 | $96,874.71 | 21.59% | 15.288 |

Reference: 464 trades, 466 independently reconstructed fills, 246 Morning Bull trades and a maximum of 47 contracts. All 472 original candidates retained. Four Morning Bull candidate exits changed; unchanged original exits were independently reproduced before comparison.

Compared with version 8, two-year PnL increases $17,053.54, maximum dollar drawdown increases $1,762.23, and full-period Calmar rises from 14.760 to 15.288. Both years have higher PnL and Calmar. Full-period percentage drawdown decreases slightly, but 2026 dollar and percentage drawdown increase slightly. Different compounded sizing contributes to the changes. The November 23 09:55 trade still exits at 7,234.50 because its cost-covering floor remains above the tightened extreme-based stop.

This is in-sample selection, not live or earlier-year qualification. The full combination has no separate one-contract qualification under version 9. Above-15 broker terms remain unqualified. One scheduled flatten remains 15.414089 ms late under the next-observation model; exact-deadline execution is not claimed.

## Selection and preservation

- [Selected research profile version 9](D:/IFM/Backtesting/Research/selected-research-configuration-v9/profile.json)
- [Fixed seed versus 5% seed](D:/IFM/Backtesting/Research/morning-bull-threshold5pct-seed-compounded-2025-2026-v1/report.md)
- [Unselected DC-extension ladder comparison](D:/IFM/Backtesting/Research/morning-bull-dc-extension-ladder-compounded-2025-2026-v1/report.md)
- [Previous selected profile, preserved](D:/IFM/Backtesting/Research/selected-research-configuration-v8/profile.json)
- [Validation handoff](D:/IFM/Backtesting/Research/selected-research-configuration-v9/validation-handoff.md)

All previous selections, experiments and original 259 frozen references remain unchanged. Prior current pointer and README are archived byte-for-byte under version 9. Immutable study records retain their original experimental status; this version records subsequent user adoption.

Preserve DR1/SB1/V33/V8/R24. Development remains stopped; IN04 deferred. No application code/configuration, database, deployment, broker or startup changes.