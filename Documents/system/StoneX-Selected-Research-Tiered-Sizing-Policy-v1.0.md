# Selected ES research sizing policy: tiered internal allocation

**Revision:** 1.0  
**Status:** User-selected research policy; documentation only. This supersedes the flat-allocation, 15-contract-cap sizing assumption for future selected research comparisons. It does not change application configuration, emulator behaviour, broker limits or the strategy rules. IN04 remains deferred and Development remains stopped.

## Selected allocation and buffers

| Item | Selected research rule |
|---|---|
| Instrument / currency | ES futures / USD |
| First 15 contracts | $15,000 internal allocation per contract |
| Each additional contract | $30,000 internal allocation per contract |
| Target reserve | Additional 10% of aggregate internal allocation |
| Warning level | Additional 5% of aggregate internal allocation; strict below-threshold trigger |
| Quantity above 15 | Permitted in this internal-capital research model; broker terms remain unqualified |
| While open | No additions; cost-aware preventive reductions restore the target reserve |
| After flat | Normal funded sizing for the next eligible trade; no loss-triggered day lock |
| Session flattening | 15:45 America/New_York, retaining the qualified early-close calendar |

For nonnegative whole quantity `q`, aggregate allocation is:

`A(q) = 15000 × min(q, 15) + 30000 × max(q − 15, 0)`.

This is a marginal tier. Reaching 15 does not reprice the first 15 contracts, halve the position, or permanently switch every contract to $30,000. Quantities are recomputed for each new trade from available capital. If a later quantity falls below 15, its contracts again fall entirely in the $15,000 tier. There is no additional research quantity cap in this comparison.

The target and warning apply to `A(q)`, not to account equity or presumed broker margin. The warning is a lower trigger, not another reserve added to the target. Allocations and reserves are not expenses and do not reduce PnL themselves. Integer cents, whole contracts and existing cost-reserve accounting remain in force.

## Entry and reduction calculation

For this internal-capital study, with no other holds, choose the largest whole quantity satisfying:

`available equity >= A(q) + 10% × A(q) + q × round-trip cost reserve`.

Retain the comparison's provisional StoneX cost scenario: $2.19 commission/fees plus one adverse ES tick ($12.50) on each executed side, or $29.38 round trip per contract. This is not a confirmed corporate-account fee quote. Starting equity remains $50,000 and initially funds three contracts.

| Quantity | Internal allocation | Target reserve | Round-trip cost reserve | Required entry equity |
|---|---:|---:|---:|---:|
| 15 | $225,000.00 | $22,500.00 | $440.70 | $247,940.70 |
| 16 | $255,000.00 | $25,500.00 | $470.08 | $280,970.08 |

While open, warn when marked equity is strictly below `A(q) + 5% × A(q) + remaining exit-cost reserve`. Equality does not trigger a reduction. A latched research reduction executes at the next raw observation, retains the largest whole quantity restoring the 10% target after closing costs, and cannot be cancelled by a rebound. Recompute the tiered allocation for the retained quantity. No additions are made while open; original per-contract strategy protection remains. Normal strategy exits stay independent. A preventive full close does not lock the day.

Only confirmed fills release actual exposure/capacity in any eventual application implementation. Broker requirements and disjoint holds would also need explicit integration there; this research selection does not authorize that implementation.

## Strategy and compounding assumptions retained

- Morning Bear stays fully fixed, including DD1750; the other three strategies retain the selected quarterly scaling.
- Keep the qualified raw-tick paths, calibration, entry/exit rules, single-position arbitration and existing session calendar unchanged.
- Compound from $50,000 across December 2024–November 2026. Deduct modeled 26.5% tax on positive annual net profit at each year-end, carrying the after-tax balance forward.
- Trading-only drawdown and Calmar exclude tax withdrawals; tax still affects future funded quantities.
- This selection changes sizing only. No tick-noise perturbation is included in its selection evidence.

## Evidence and interpretation

All three comparison cases executed the same 434 entry identities. The original capped control reproduced its prior outputs exactly. Independent raw-mark accounting checks and 1,290 sizing/warning/reduction boundary assertions passed.

| Two-year result | Original 15-contract cap | Uncapped $15,000 each | Selected tiered allocation |
|---|---:|---:|---:|
| Trading net PnL | $429,188.50 | $485,460.26 | $453,296.80 |
| Modeled corporate tax | $113,734.95 | $128,646.97 | $120,123.65 |
| Ending after-tax balance | $365,453.55 | $406,813.29 | $383,173.15 |
| Trading maximum dollar drawdown | $49,717.80 | $68,013.80 | $53,142.31 |
| Worst daily dollar drawdown | $33,815.70 | $59,960.78 | $41,494.17 |
| Maximum quantity | 15 | 32 | 22 |

The tiered case reduced maximum dollar drawdown by 21.9% and worst daily dollar drawdown by 30.8% versus uncapped $15,000 sizing, while ending after-tax capital was $23,640.14 lower. Maximum percentage drawdown remained 27.44% because its worst episode preceded sizing divergence. The original cap still had lower dollar drawdown. This is a selected historical research compromise, not a guarantee or an optimized live policy.

- [Full yearly comparison and assumptions](D:/IFM/Backtesting/Research/tiered-15k-30k-compounding-raw-2024-26-v1/report.md)
- [All-column comparison](D:/IFM/Backtesting/Research/tiered-15k-30k-compounding-raw-2024-26-v1/comparison.csv)
- [Verification](D:/IFM/Backtesting/Research/tiered-15k-30k-compounding-raw-2024-26-v1/verification.json)
- [Selected research policy record](D:/IFM/Backtesting/Research/selected-tiered-research-sizing-policy-v1/policy.json)

## Broker and preservation boundaries

The above-15 comparisons intentionally do not extrapolate StoneX margin or liquidation terms. They qualify internal capital sizing only. Account-specific eligibility, broker collateral, institutional execution, depth/size impact and actual fees remain unresolved above 15. The existing application/broker cap is not lifted by this documentation, and no claim of zero future liquidation is made.

Preserve DR1/SB1/V33/V8/R24, raw data, all research baselines and their original receipts. The [previous capped policy](StoneX-Selected-Buffer-Policy-v1.0.md) and [selected strategy profile](ES-Daily-Selected-Research-Configuration-v1.0.md) remain unchanged historical records; the latter's strategy rules remain selected. No IBKR rule changes, app code/configuration changes, deployments, database mutations, host startup, financial execution or IN04 schedule changes are part of this selection. Full crash recovery remains deferred.
