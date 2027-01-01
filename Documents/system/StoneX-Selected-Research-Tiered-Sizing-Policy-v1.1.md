# Selected ES research sizing: higher tier only for Morning Bear

**Revision:** 1.1  
**Status:** User-selected research policy. Supersedes revision 1.0's all-strategy higher tier for future selected research. Previous policy files, comparisons and receipts remain unchanged. No application, broker-limit or runtime configuration changes are authorized by this selection.

## Selected rules

| Strategy | First 15 contracts | Each additional contract |
|---|---:|---:|
| Morning Bear | $15,000 each | **$30,000 each** |
| Morning Bull | $15,000 each | **$15,000 each** |
| Afternoon Bull Fade | $15,000 each | **$15,000 each** |
| Afternoon Bear Extension | $15,000 each | **$15,000 each** |

For whole quantity `q`, aggregate internal allocation is:

- Morning Bear: `A(q) = 15000 × min(q, 15) + 30000 × max(q − 15, 0)`.
- Each other strategy: `A(q) = 15000 × q`.

The Morning Bear tier is marginal. It never reprices its first 15 contracts or permanently changes every contract to $30,000. Quantity and tier eligibility are recomputed for each new entry. If quantity falls below 15, all its contracts are again in the $15,000 tier. The research comparison has no hard quantity cap; actual application and broker caps are unchanged.

Use **one shared account**, global single-position ownership and the allocation belonging to the strategy owning the position. These are not four separately funded accounts. Other strategies' profits can fund more Morning Bear contracts even though Morning Bear's own allocation rule has not changed. Retained contracts keep the original position's strategy binding during reductions.

## Buffers and financial behaviour retained

- Target: additional **10% of the active strategy's aggregate allocation**.
- Warning: additional **5% of that allocation**, triggered strictly below the threshold. It is not added on top of the target reserve.
- Keep existing entry/exit cost reserves, whole-contract sizing and integer-cent rounding. Allocation and buffers are reserves, not cash expenses or PnL deductions.
- No additions while a position is open. Latched, cost-aware preventive reductions restore the target reserve using the active strategy's allocation formula and confirmed remaining quantity. Preserve existing protection; normal strategy exits remain independent.
- No loss-triggered day lock. Once flat, a later eligible trade may use normal funded sizing for its own strategy.
- Normal flattening remains **15:45 America/New_York** with the qualified early-close calendar.

For the qualified internal-capital study with no other holds, entry needs `A(q) + 10% × A(q) + round-trip cost reserve`. Keep the provisional $2.19 fees plus one adverse ES tick ($12.50) per executed side: $29.38 round trip per contract. $50,000 initially funds three contracts for every strategy.

| Entry quantity | Morning Bear equity required | Other strategies equity required |
|---|---:|---:|
| 15 | $247,940.70 | $247,940.70 |
| 16 | $280,970.08 | $264,470.08 |

Warn when marked equity is below `A(q) + 5% × A(q) + remaining exit-cost reserve`. The research reduction fills on the next raw observation and retains the largest whole quantity restoring target after costs. A rebound does not cancel a latched reduction. No new broker execution guarantees are implied.

## Strategy and account assumptions

The selected research window is **January 2025–December 2026**. Start the shared account with $50,000 and deduct modeled 26.5% tax on positive annual trading profit at each December 31. Preserve raw sources, calibration, global admission, modeled costs, execution observations and the existing session calendar.

The adopted Morning Bear **current entry EMA20 < EMA50 < EMA200** check remains required alongside its original DC qualification. Morning Bear keeps its other fixed parameters, including DD1750. The other three retain their selected quarterly scaling and existing strategy rules.

## Selection evidence

Both comparisons included the adopted entry EMA rule and the same 452 entry identities and final native exit observations. Year 1 economic ledgers matched exactly because quantities stayed below 15. The fresh control reproduced all six earlier financial output datasets. Independent audits verified strategy-specific allocation, raw marks, fills, fees, tax and reductions; 1,680 sizing boundary assertions passed.

| Full two-year result | Previous all-strategy higher tier | Selected Morning-Bear-only higher tier |
|---|---:|---:|
| Trading net PnL | $428,750.20 | $449,503.58 |
| Corporate tax | $113,618.81 | $119,118.45 |
| Ending after-tax balance | $365,131.39 | $380,385.13 |
| Portfolio maximum dollar drawdown | $71,497.36 | $73,675.50 |
| Worst daily dollar drawdown | $48,935.98 | $57,631.70 |
| Common-capital trading Calmar | 8.610 | 8.896 |
| Maximum position quantity | 22 | 29 |

This choice retained the larger Morning Bear capital increment while allowing faster exposure growth in the other strategies. It improved historical profit but increased portfolio dollar drawdown and worst daily drawdown. It is not a claim of uniformly lower risk or guaranteed future performance.

- [Selected sizing record](D:/IFM/Backtesting/Research/selected-morning-bear-tier-research-sizing-policy-v1/policy.json)
- [Selected strategy configuration revision 1.2](ES-Daily-Selected-Research-Configuration-v1.2.md)
- [Full comparison and yearly/strategy breakdown](D:/IFM/Backtesting/Research/morning-bear-only-tier-compounding-jan2025-dec2026-v1/report.md)
- [Verification](D:/IFM/Backtesting/Research/morning-bear-only-tier-compounding-jan2025-dec2026-v1/verification.json)
- [Previous selected policy, preserved](StoneX-Selected-Research-Tiered-Sizing-Policy-v1.0.md)

The comparison report's experimental/not-yet-adopted wording records its status when executed. This subsequent user selection adopts that tested sizing for research without rewriting historical evidence.

## Broker and preservation boundaries

StoneX corporate eligibility, collateral, maintenance/liquidation thresholds, fees and execution terms above 15 contracts remain unconfirmed. This research selection does not extrapolate those terms, lift a production cap, change IBKR rules or promise avoidance of broker liquidation. The existing paper model's full fills and fixed slippage do not qualify institutional execution or depth effects.

Preserve DR1/SB1/V33/V8/R24, prior profiles, baseline outputs and source archives. Keep IN04 deferred and Development stopped. No app code/configuration changes, database mutation, deployment, financial-host startup or crash-recovery implementation is part of this documentation-only selection.
