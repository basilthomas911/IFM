# Selected ES Daily research configuration

**Revision:** 1.2  
**Status:** User-selected research only. This revision retains the adopted Morning Bear entry EMA check and adopts the higher marginal allocation only for Morning Bear. Earlier revisions and their evidence remain preserved.

## Strategy rules retained

Morning Bear requires its original qualifying downward DC and **current causally available completed-five-minute EMA20 < EMA50 < EMA200 at entry**. Bar availability remains close plus one second. Equality or unavailable inputs do not qualify. Reject an unqualified original crossing candidate without waiting/retrying it. This is an entry-time check, not continuous bearish ordering between DC and entry, and it adds no EMA exit.

Its other parameters remain fixed: 15-point wave, DC minus 7.5-point entry crossing, minimum entry ATR14 of 10 points, DD1750 (35-point high-water trailing drawdown per contract), and first subsequent native downward-extension profit exit. Morning Bull and both afternoon strategies retain their selected quarterly scaling, causal calibration and existing entry/exit rules. All detailed strategy parameters in [revision 1.1](ES-Daily-Selected-Research-Configuration-v1.1.md) remain unchanged except the sizing selection below.

## Selected research sizing

- **Morning Bear:** $15,000 each for its first 15 contracts; $30,000 for each additional contract.
- **Morning Bull, Afternoon Bull Fade and Afternoon Bear Extension:** $15,000 per contract at every quantity.
- One shared account and global single-position ownership. Keep 10% target / 5% warning buffers on the active strategy's aggregate internal allocation, cost-aware reductions, no additions while open and no loss-triggered day lock.
- Retain 15:45 ET flattening and the qualified early-close calendar. There is no hard quantity cap in this internal-capital research scenario; application/broker caps are unchanged.

See [selected sizing policy revision 1.1](StoneX-Selected-Research-Tiered-Sizing-Policy-v1.1.md) for formulas, threshold examples, reduction rules and limits. The former all-four higher tier remains a preserved comparator and is no longer the selected research sizing assumption.

## Window, account and evidence

Use January 2025–December 2026 raw ticks, keeping earlier indicator/calibration/H2/quarter history. Start the shared account at $50,000 and pay modeled 26.5% tax on positive annual trading profit each December 31. Keep provisional modeled costs: $2.19 fees plus one adverse ES tick per executed side. Calmar uses consistent shared-capital trading return indices with tax withdrawals excluded; actual tax payments still affect future sizes.

Selected full-period result: **$449,503.58 trading net PnL**, **$119,118.45 tax**, **$380,385.13 ending after tax**, **$73,675.50 maximum portfolio dollar drawdown**, **$57,631.70 worst daily drawdown**, **8.896 common-capital trading Calmar**, and **452 trades**. These historical results include a higher maximum quantity of 29 contracts and do not qualify StoneX terms above 15.

- [Selected machine-readable profile](D:/IFM/Backtesting/Research/selected-research-configuration-v3/profile.json)
- [Selected sizing record](D:/IFM/Backtesting/Research/selected-morning-bear-tier-research-sizing-policy-v1/policy.json)
- [Qualification evidence](D:/IFM/Backtesting/Research/morning-bear-only-tier-compounding-jan2025-dec2026-v1/report.md)
- [Prior entry-rule adoption](ES-Daily-Selected-Research-Configuration-v1.1.md)

The test's original experimental-status receipts remain untouched; this later selection governs future research. Preserve DR1/SB1/V33/V8/R24 and all prior research baselines. No application code/configuration changes, deployment, broker-limit changes, database mutations or service startup. Keep Development stopped and IN04 deferred; full crash recovery remains deferred.
