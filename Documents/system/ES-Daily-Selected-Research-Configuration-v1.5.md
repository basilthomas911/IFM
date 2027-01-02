# Selected ES Daily research configuration

**Revision:** 1.5 — user-selected fixed mornings/fixed Bear Extension, mean-price Bull Fade.
**Scope:** Research only. This supersedes revision 1.4 for the active research selection; it does not rewrite its freeze or alter Development/application settings.

## Selected strategies

| Strategy | Selected scaling | Core distances |
|---|---|---|
| Morning Bull | Fixed points | `max(10, ATR14 at DC)`; tightening milestone 5 points and exponential seed 0.50 points |
| Morning Bear | Fully fixed | 15-point wave, 7.5-point entry crossing, minimum signal ATR14 10 points, DD1750 |
| Afternoon Bull Fade | Quarter-frozen mean-price factor | `S = prior completed quarter mean observed one-second close / 7400`; Bull wave `max(10*S, ATR14 at DC)` |
| Afternoon Bear Extension | Fixed points | 15-point wave/trail and 7.5-point target distance |

Morning Bull retains the existing extension-activated stop, net-cost breakeven floor, extreme-field tracking and exponential tightening to a minimum of 50% of the locked threshold with the existing rounding. Morning Bear retains its original DC qualification, current-entry completed-five-minute EMA20 < EMA50 < EMA200 check and first subsequent downward-extension exit; no new EMA exit or retry. Bull Fade keeps its midpoint target and locked-threshold trail. All other entry, exit, EMA, pressure/H2 and session rules are unchanged. Raw ATR itself is not scaled.

The factor is constant for a calendar quarter and applies only to Bull Fade. No quarter-opening-price anchor or ATR-volatility scaler remains selected. Existing waves retain their captured factor/threshold. Future quarters use only the previous completed quarter, equal weight per observed second, no forward fill and the unchanged contract-roll convention.

## Calibration and source binding

Morning Bull keeps its monthly six-completed-month calibration algorithm, regenerated from the fixed Bull clock. Do not reuse the prior quarterly-scaled Bull calibration. Bull Fade uses the mean-price Bull clock and its own causal five-session pressure history; Morning Bull uses the fixed Bull clock/history. Both Bear strategies use their qualified fixed Bear clock with their distinct existing eligibility and exit rules. Shared single-position admission still applies across all four.

## Financial policy unchanged

Morning Bear reserves $15,000 per contract for its first 15, then $30,000 for each additional contract. The other three reserve $15,000 per contract at every quantity. Preserve the 10% target / 5% warning buffers, cost-aware reductions, no additions while open, no loss-triggered day lock and global single-position ownership. Above-15 broker margin/execution is unqualified; uncapped quantities are internal-capital research only.

The reference run starts with $50,000, models 26.5% tax on positive annual net trading profit, carries after-tax capital into the next year and charges provisional StoneX $2.19 fees plus one ES tick per executed side ($29.38 round trip). Trading drawdown and common-capital Calmar exclude tax withdrawals themselves; taxes still change later quantities. Normal flattening is 15:45 ET, early-session flattening 12:45 per the qualified calendar. Morning entries remain 09:30–11:00, Bull Fade 13:30–15:00 and Bear Extension 13:30–15:45.

## Qualified selected reference — 2025/2026 compounded

| Period | Trading PnL | Tax paid | Ending after tax | Trading drawdown | DD % | Calmar |
|---|---:|---:|---:|---:|---:|---:|
| 2025 | $136,231.70 | $36,101.40 | $150,130.30 | $30,803.19 | 26.69% | 10.210 |
| 2026 | $504,304.82 | $133,640.78 | $520,794.34 | $112,944.49 | 17.70% | 18.974 |
| 2025–2026 | $640,536.52 | $169,742.18 | $520,794.34 | $112,944.49 | 26.69% | 11.352 |

The selected arm has 459 trades, 463 independently reconstructed fills and a maximum of 40 contracts. This is in-sample selection after examining the same two-year data, not earlier-year or live-trading qualification. Prior all-fixed, quarterly and ATR-Bear mixed results remain unchanged.

## Records, preservation and next validation

- [Selected machine-readable profile version 6](D:/IFM/Backtesting/Research/selected-research-configuration-v6/profile.json)
- [Qualified comparison and strategy attribution](D:/IFM/Backtesting/Research/mixed-fixed-bear-extension-selected-sizing-compounded-tax265-2025-2026-v1/report.md)
- [Unchanged sizing policy](D:/IFM/Backtesting/Research/selected-morning-bear-tier-research-sizing-policy-v1/policy.json)
- [Previous selected profile, preserved](D:/IFM/Backtesting/Research/selected-research-configuration-v5/profile.json)
- [Original immutable freeze, preserved](D:/IFM/Backtesting/Research/research-freeze-earlier-raw-validation-v1/freeze.json)
- [Validation handoff for the new selection](D:/IFM/Backtesting/Research/selected-research-configuration-v6/validation-handoff.md)

The top-level research pointer is updated to version 6. Its former revision-1.0 pointer and README are archived byte-for-byte under the new selection; older selection receipts retain their original historical hashes. Earlier validation plan revision 1.0 stays attached to the old control. Its formulas/control totals must be explicitly updated in a new revision before scoring earlier years under this selection.

Preserve DR1/SB1/V33/V8/R24, all 259 original frozen references, original selections and all research baselines. Development remains stopped and IN04 deferred. No application code/configuration, database, deployment, live/paper broker or startup changes are made.
