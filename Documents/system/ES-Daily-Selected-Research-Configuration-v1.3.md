# Selected ES Daily research configuration

**Revision:** 1.3  
**Status:** User-selected research only. This revision explicitly confirms retaining all four strategies and adds the Afternoon Bear Extension removal comparison as evidence. No strategy or financial parameters change from revision 1.2.

## Selected workload

All four remain enabled for the selected research configuration:

1. Morning Bull.
2. Morning Bear.
3. Afternoon Bull Fade.
4. Afternoon Bear Extension.

The disabled-Afternoon-Bear-Extension experiment is **not selected**. The full-period comparison supported retaining it: trading net PnL $449,503.58 versus $359,481.72 without it; Calmar 8.896 versus 7.789; Sharpe 2.992 versus 2.779. Retention also carried more dollar drawdown ($73,675.50 versus $64,835.23), and the disabled case had better 2026 risk-adjusted ratios. Preserve this mixed evidence rather than presenting retention as beneficial in every year or metric.

## Rules and assumptions unchanged

Carry forward all detailed rules from [selected configuration revision 1.2](ES-Daily-Selected-Research-Configuration-v1.2.md):

- Morning Bear's current completed-five-minute EMA20 < EMA50 < EMA200 check at entry, alongside original DC qualification, fixed strategy parameters and DD1750; no new EMA exit or retry of a rejected crossing.
- Selected quarterly scaling and existing strategy/calibration/entry/exit rules for the other three.
- Morning Bear internal allocation of $15,000 each for the first 15 contracts and $30,000 each additional; $15,000 per contract throughout for the other three.
- One shared account, global single-position ownership, 10% target / 5% warning buffers on active-strategy aggregate allocation, no additions while open, existing reductions and no loss-triggered day lock.
- January 2025–December 2026 raw-tick window, earlier required history, $50,000 starting capital, modeled 26.5% annual tax, existing fees/slippage, 15:45 ET flattening and early-close calendar.
- Above-15 broker qualification and application caps remain unchanged and unresolved by this research record.

## Evidence and preservation

- [Retention decision and comparison interpretation](Afternoon-Bear-Extension-Retention-Evidence-v1.0.md)
- [Comparison and verification](D:/IFM/Backtesting/Research/afternoon-bear-disabled-tiered-jan2025-dec2026-v1/report.md)
- [Selected machine-readable profile](D:/IFM/Backtesting/Research/selected-research-configuration-v4/profile.json)
- [Selected sizing policy revision 1.1, unchanged](StoneX-Selected-Research-Tiered-Sizing-Policy-v1.1.md)

Earlier profiles, selection receipts and all research baselines remain unchanged. The comparison retains its original experimental-status records; this revision confirms selecting its original four-strategy arm. Preserve DR1/SB1/V33/V8/R24, keep IN04 deferred and Development stopped. No application code/configuration changes, database mutation, deployment, financial-host startup or crash-recovery implementation is part of this documentation.
