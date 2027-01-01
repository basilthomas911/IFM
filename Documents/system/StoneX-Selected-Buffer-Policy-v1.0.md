# Selected StoneX ES allocation and buffer policy

**Revision:** 1.0  
**User confirmation:** 31 December 2026, following the two-year 5%/10%/15% buffer comparison.  
**Status:** Selected policy; documentation only. IN04 remains deferred. No application code/configuration changes, deployment, host startup or financial execution are authorized by this record.

## Selected values

| Item | Selected rule |
|---|---|
| Instrument/currency | ES futures, USD |
| Internal allocation | **$15,000 per contract** |
| Additional target buffer | **10% of allocation = $1,500 per contract** |
| Warning buffer | **5% of allocation = $750 per contract** |
| Quantity cap | **15 concurrent contracts**, retaining pending-order commitment controls |
| During an open position | No additions; cost-aware proactive reductions restore the target buffer |
| After flat | Normal funded sizing can resume for the next eligible trade; no loss-triggered day lock |
| Normal-session flat-by time | **15:45 America/New_York**; retain the qualified early-close calendar |

Percentages apply to the internal allocation, not to the changing account balance or discounted broker margin. The target is an additional reserve; the warning is a lower trigger level, not a second reserve added on top of the target. Neither reserve is a cash expense or P&L deduction. A balance above $250,000 does not automatically lift the 15-contract cap.

## Sizing and reductions

Use valid cached equity, current broker requirements, other committed holds and unposted cost reserves. Shared internal/broker collateral uses the larger applicable requirement rather than adding the two. For linear requirements and no other holds:

`entry quantity = min(15, floor(equity / (max(15000, broker initial per contract) + 1500 + entry cost + exit cost)))`.

The existing provisional research costs are $2.19 per side plus one adverse ES tick ($12.50) per executed side. At that cost basis and with broker initial below the allocation, entry requires **$16,529.38 per contract**; $50,000 initially funds three contracts. The cost scenario is not a confirmed StoneX corporate-account quote.

For actual remaining quantity q, warn when marked equity is **below** the larger of internal allocation and broker maintenance, plus q × $750, remaining exit reserves and other disjoint holds. Equality alone is not a breach. Reduce to the largest retained whole quantity restoring the **$1,500-per-contract target after closing costs**, retaining the existing accounting, pending-operation coalescing and independent strategy-exit rules. Only confirmed fills release actual exposure/capacity. Preserve the original protection state on retained contracts. A preventive full close does not lock the day.

The research executes a latched reduction on the next raw observation; rebound does not cancel it. This is an offline execution model, not a claim of guaranteed real-broker execution or zero future liquidations. Actual broker requirements can override internal allocation and must be confirmed for the intended account.

## Selection evidence

The comparison kept the selected strategies, raw sources, entries, costs, annual 26.5% modeled tax, allocation, cap and flatten schedule unchanged. Each case executed the same 434 entry identities across December 2024–November 2026. The 10%/5% case exactly reproduced the prior financial control and passed independent raw-mark/fill accounting checks.

Selected 10%/5% two-year results: net trading P&L **$429,188.50**, modeled corporate tax **$113,734.95**, ending after-tax balance **$365,453.55**, trading-only maximum drawdown **$49,717.80**, annualized daily-return Sharpe **3.089**, win rate **63.82%**, and one preventive one-contract reduction. No modeled broker liquidation occurred. These historical results do not establish a guarantee or confirmed account eligibility.

- [All-column comparison](D:/IFM/Backtesting/Research/stonex-buffer-5-10-15-raw-2024-26-v1/comparison.csv)
- [Comparison report and assumptions](D:/IFM/Backtesting/Research/stonex-buffer-5-10-15-raw-2024-26-v1/report.md)
- [Verification](D:/IFM/Backtesting/Research/stonex-buffer-5-10-15-raw-2024-26-v1/verification.json)
- [Selected policy record](D:/IFM/Backtesting/Research/selected-stonex-buffer-policy-v1/policy.json)

The 5%/2.5% and 15%/7.5% variants remain preserved comparison scenarios; they are not selected. This confirmation is consistent with [broker rules revision 1.4, section 9](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md) and [core financial principles revision 1.5](IFM-Core-Financial-Principles-v1.md). It leaves the [selected strategy profile](ES-Daily-Selected-Research-Configuration-v1.0.md) unchanged and does not alter IBKR rules.

## Preservation boundary

Preserve DR1/SB1/V33/V8/R24, source data, prepared inputs, research baselines, comparison outputs and their original receipts. This addendum is separate so existing pinned documents/manifests remain unchanged. Keep Development stopped and IN04 deferred; the Monday schedule and its pending preparation are not changed here. Full crash recovery remains deferred.
