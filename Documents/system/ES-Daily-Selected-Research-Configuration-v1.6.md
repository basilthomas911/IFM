# Selected ES Daily research configuration

**Revision:** 1.6 — Morning Bear VWAP-minus-five exit, no VWAP entry filter.
**Scope:** Research only. This supersedes revision 1.5 for the active research selection; it does not rewrite its freeze or alter Development/application settings.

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

- **Condition:** `current RTH VWAP < frozen entry RTH VWAP − 5.0 ES points` (strict inequality, unrounded).
- **No VWAP entry filter.** Retain the original DC qualification, current-entry completed-five-minute EMA check, ATR filter and crossing rules.
- VWAP is sum of genuine trade price × size divided by total genuine trade size for the same contract/value date, anchored at 09:30 ET. Freeze its value at the actual entry observation, inclusive. Thereafter recalculate on every observed raw trade while open, including after 11:00. No exit data enters the entry anchor.
- First qualifying observation requests a full close of remaining contracts; modeled fill is the next actual observation. Retain existing DD1750, native downward-extension profit exit and scheduled flatten. Existing exits win earlier/tied fills. Partial reductions do not reset the entry VWAP.
- The five-point distance describes VWAP movement, not a five-point price stop, guaranteed profit floor or limit on trade loss. Research fill prices remain market references; modeled one-tick-per-side slippage is charged in cash.


## Qualified selected reference — 2025/2026 compounded

| Period | Trading PnL | Tax paid | Ending after tax | Trading drawdown | DD % | Calmar |
|---|---:|---:|---:|---:|---:|---:|
| 2025 | $128,123.78 | $33,952.80 | $144,170.98 | $30,320.34 | 27.38% | 9.358 |
| 2026 | $584,000.32 | $154,760.08 | $573,411.22 | $85,444.76 | 16.41% | 24.680 |
| 2025–2026 | $712,124.10 | $188,712.88 | $573,411.22 | $85,444.76 | 27.38% | 11.839 |

Selected reference: 463 trades, 468 independently reconstructed fills, 85 Morning Bear trades, 17 new VWAP exits and a maximum of 45 contracts. Previous version 6 remains preserved: 459 trades, $640,536.52 PnL, $112,944.49 drawdown and Calmar 11.352. Version 7 improved 2026 and worsened 2025; full-period percentage drawdown rose slightly despite lower dollar drawdown. This is in-sample selection after examining the same data. One scheduled flatten was 15.414089 ms late under next-observation fills.

## Selection and preservation

- [Selected research profile version 7](D:/IFM/Backtesting/Research/selected-research-configuration-v7/profile.json)
- [Comparison and evidence](D:/IFM/Backtesting/Research/morning-bear-vwap-minus5-exit-only-compounded-2025-2026-v1/report.md)
- [Previous selected profile, preserved](D:/IFM/Backtesting/Research/selected-research-configuration-v6/profile.json)
- [Validation handoff](D:/IFM/Backtesting/Research/selected-research-configuration-v7/validation-handoff.md)

Prior selection files, the original 259 frozen references and all research evidence are preserved. The former current pointer and README are archived byte-for-byte under version 7. The original study retains its historical pre-adoption status; version 7 records the subsequent user adoption. No new replay is required to adopt the already qualified evidence. Earlier-year and one-contract version 7 tests remain outstanding.

Preserve DR1/SB1/V33/V8/R24. Development stopped; IN04 deferred. No application code/configuration, database, deployment, broker or startup changes.
