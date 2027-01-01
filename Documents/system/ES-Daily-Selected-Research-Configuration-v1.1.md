# Selected ES Daily research configuration

**Revision:** 1.1  
**Status:** User-selected research only. This revision adopts the Morning Bear entry EMA check. Earlier research profiles and results remain preserved. No application code/configuration, deployment or broker-limit changes are authorized by this document. Development remains stopped and IN04 deferred.

## Selected strategy change

Morning Bear retains its original qualifying downward DC, fixed 15-point wave, DC minus 7.5-point entry crossing, minimum entry ATR14 of 10 points, fixed DD1750 (35-point favorable-extreme trailing drawdown) and native downward-extension profit exit.

Additionally, **the current, causally available completed-five-minute EMA20, EMA50 and EMA200 must satisfy EMA20 < EMA50 < EMA200 at entry**. Equality, Rangebound, Strongly Bullish or unavailable EMA inputs do not qualify.

Use the original entry observation; the five-minute bar must be available at close plus one second and observed no later than that entry. In the qualification sample all 95 Morning Bear candidates had the same EMA state at their signal and entry observations, so this screen also required no post-signal state information there.

This adds entry-time qualification to the earlier DC qualification. It does not require uninterrupted bearish ordering between the DC and entry. It does not add an EMA exit or change any open-position protection. Reject an unqualified original crossing candidate; do not queue it or enter it later merely because EMA ordering recovers. Later independent waves can qualify normally.

Morning Bull, Afternoon Bull Fade and Afternoon Bear Extension retain the selected quarterly scaling, calibration, entry and exit rules. Monthly Morning Bull calibration remains causal; December 2026 uses June–November 2026 only.

## Selected window and account assumptions

- Raw-tick test window: **January 2025–December 2026**; preserve earlier history needed for indicators, calibration, H2 and quarterly scaling.
- One shared account, $50,000 starting capital, global single-position arbitration and fresh calendar-year compounding with modeled 26.5% annual tax.
- The currently selected research sizing remains **$15,000 for each of the first 15 contracts and $30,000 for each additional contract, across all four strategies**, with 10% target / 5% warning buffers on aggregate internal allocation.
- Keep existing fees/slippage, no additions while open, cost-aware reductions, no loss-triggered day lock and 15:45 ET flattening with the qualified early-close calendar.
- Above-15 broker terms remain unqualified. This is an internal-capital research policy; application and broker caps are unchanged.

## Adoption evidence

The entry check screened all 95 independent Morning Bear candidates and rejected two Rangebound entries: the April 11, 2025 winner and November 12, 2026 loser. Global admission and the full compounded account were rerun, rather than subtracting the rejected loser from prior totals. The fresh control reproduced all six prior financial output datasets; both arms passed independent raw-mark/fill accounting audits.

| January 2025–December 2026 | Before entry check | Adopted entry check |
|---|---:|---:|
| Portfolio trading net PnL | $410,226.72 | $428,750.20 |
| Ending account after tax | $351,516.64 | $365,131.39 |
| Portfolio maximum trading dollar drawdown | $70,240.15 | $71,497.36 |
| Portfolio common-capital Calmar | 8.246 | 8.610 |
| Morning Bear own maximum dollar drawdown | $80,231.32 | $73,666.70 |

This is a selected rule-consistency change supported by a small historical difference, not proof of broad out-of-sample robustness. Quantities and partial reductions change with account capital. The experiment's adoption does not mean a claim of lower portfolio dollar drawdown.

- [Adopted experiment and yearly comparisons](D:/IFM/Backtesting/Research/morning-bear-entry-ema-tiered-jan2025-dec2026-v1/report.md)
- [Verification](D:/IFM/Backtesting/Research/morning-bear-entry-ema-tiered-jan2025-dec2026-v1/verification.json)
- [Selected profile record](D:/IFM/Backtesting/Research/selected-research-configuration-v2/profile.json)
- [Prior profile, preserved](ES-Daily-Selected-Research-Configuration-v1.0.md)
- [Selected tiered sizing policy](StoneX-Selected-Research-Tiered-Sizing-Policy-v1.0.md)

## Separate requested sizing experiment

Test $30,000 marginal allocation above 15 contracts **only for Morning Bear**, leaving the other three strategies at $15,000 for every contract. Keep the same shared account, entry EMA rule and buffer percentages. This is a separate requested comparison, **not an adopted replacement sizing policy** until explicitly selected. The existing all-four tiered policy remains the comparison baseline.

Preserve DR1/SB1/V33/V8/R24, raw source archives, prior profiles, baseline outputs and receipts. Keep IN04 deferred and Development stopped. No application implementation, runtime configuration, database migration, host startup or full crash recovery work is part of this selection.
