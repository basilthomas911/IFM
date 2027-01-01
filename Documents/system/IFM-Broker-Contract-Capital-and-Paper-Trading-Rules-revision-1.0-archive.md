# IFM broker contract-capital and paper-trading rules

**Revision:** 1.0 — 27 December 2026.  
**Status:** User-selected policy directions, documentation only; broker/account terms and implementation remain unqualified.  
**Authority:** [Core financial principles 1.1](IFM-Core-Financial-Principles-v1.md), particularly FP-01/02/04/08/10/13/15. The user explicitly confirmed 1× applicable IBKR Canada initial margin.  
**Boundary:** No application code, configuration, account, risk limit or retained financial record is changed. Development stays stopped. No new financial execution or live trading is authorized. Preserve DR1/SB1/V33/V8, research baselines and the existing retained recovery owner. Full crash recovery remains deferred.

## 1. Selected rules

| Broker profile | IFM capital allocation | Meaning and scope |
|---|---|---|
| IBKR Canada, USD ES | **1× the applicable initial margin** | Use the requirement applicable to the actual Canadian account, qualified contract, side, quantity, portfolio and session regime. No additional 2× multiplier. |
| StoneX, USD ES | **US$15,000 per contract** | Fixed internal IFM allocation, not a claim that StoneX charges $15,000 initial margin. Do not use the published 5% or discounted day-trade minimum as IFM's sizing basis. |

These prospective profiles replace the earlier fixed $50,000 / 2× $25,000 allocation assumption when separately implemented and qualified. Existing fixtures, accepted runs and protected references retain their original policy. Documentation does not migrate an outstanding position or clear an unresolved account.

For a simple outright position, StoneX's internal allocation is $15,000 × absolute contract quantity. Fifteen concurrent contracts would require $225,000 under this rule, before any separately required capital/headroom. This is an arithmetic example, not permission to increase IFM's presently qualified position or quantity limit.

Actual broker initial/maintenance requirements remain independent mandatory constraints. If the account requires more capital than the internal allocation, provide the additional required headroom or refuse the entry. Do not silently override the broker requirement or change the chosen internal rule. Avoid double counting collateral shared by the two constraints: a $15,000 allocation does not automatically mean $15,000 plus a separately deducted published day margin.

## 2. IBKR Canada source and application

The official [Canadian-resident futures margin schedule](https://www.interactivebrokers.com/en/trading/margin-futures-fops.php?ex=us&hm=ca&pm=0&rgt=0&rsk=1&rst=080804090401), checked 27 December 2026, displayed these ES USD examples:

| Published field | USD per contract |
|---|---:|
| Intraday initial | $23,606.89 |
| Intraday maintenance | $18,060.70 |
| Overnight initial, long | $33,724.125 (about $33,724.13) |
| Overnight maintenance, long | $25,801.00 |
| Short overnight initial | $28,380.91 |
| Short overnight maintenance | $25,800.83 |

These are dated published examples, not hardcoded policy constants or a quote for this Canadian corporate account. The page distinguishes Canadian residence from the US market being traded. Requirements change; authoritative account-specific requirements govern. Preserve broker precision and apply the approved currency rounding convention when recording amounts.

Use reduced intraday initial only when the account and position qualify. Apply full applicable initial outside that eligibility/window and maintain adequate ongoing maintenance headroom. IBKR describes a transition to full margin before the applicable RTH end; confirm exact account/contract timing rather than borrowing StoneX's cutoff. A higher account-specific house or portfolio requirement takes precedence over a generic schedule.

Capture margin source, account, instrument, currency, side/quantity scope, regime, effective/as-of time and version during explicit configuration/financial initialization. Refresh the cached financial view on authoritative changes; strategy evaluations read memory. No website, SQL lookup or margin recalculation by external query is required per signal. Missing or conflicting terms must be an explicit unavailable/unqualified profile, not a fallback to a US-resident schedule, $25,000 or $50,000.

## 3. StoneX source, limits and institutional scope

StoneX's [day-trading margin schedule](https://futures.stonex.com/day-trading-margins), updated 23 December 2026, lists ES as EP at $1,450 per contract up to 15 contracts. Its [FCM margin page](https://www.stonex.com/en-us/business/futures/margins/) describes a 5%-of-initial day program up to 15 contracts. These public offers are not this Canadian corporation's negotiated institutional terms. Do not derive a StoneX requirement from IBKR's initial margin or treat 5% as a percentage of contract notional.

**Up to 15 means concurrent contract exposure under that program, not 15 completed trades per day.** Confirm account eligibility, aggregation across working orders/positions, concentration and treatment above 15 directly with the desk before depending on that program. The internal $15,000 rule is not permission to ignore initial/maintenance obligations, fees, intraday equity limits or liquidation procedures.

Public cutoff descriptions differ: the dedicated schedule lists 07:45–15:45 US Central, while the general [pricing and margins page](https://www.stonex.com/en-us/trading/pricing-and-margins/) describes an earlier general full-margin transition for most markets. Use written account-specific times, timezone/calendar and holidays; do not declare the current account eligible from these pages alone.

StoneX documents [institutional futures clearing and execution](https://www.stonex.com/en-us/business/futures/clearing-and-execution/), including electronic access and execution services. That supports considering it for the user's intended future live route. It does not establish this corporation's onboarding approval, margin concession, institutional pricing, API entitlement or paper/demo availability. No broker has been selected for immediate live activation.

## 4. Loss budget and margin are separate

For [ES contract terms](https://www.cmegroup.com/markets/equities/sp/e-mini-sandp500/specs), $50 per point and a 0.25-point tick mean $12.50 per tick. A 20-point adverse move costs $1,000 per contract before fees and execution effects at either broker. Lower required collateral does not reduce that market exposure.

Margin collateral is not spent as an expense for every point moved. Adverse marks reduce account equity and available headroom; realized cash and settlement follow the explicit accounting model. The broker may also change its required margin. Track equity, cash, collateral, reservations and maintenance headroom separately, without subtracting the same loss/reserve twice.

The user's desired open-trade risk basis is adverse point movement. A future approved policy must specify the point budget and whether it measures entry-to-worst-price loss or peak-to-trough giveback; those are different. Estimated loss exposure is adverse points × $50 × absolute contracts, plus declared costs/slippage/gap allowances. The actual maximum adverse excursion is observable during/after the trade, not knowable in advance. A modeled stop is not a guaranteed maximum fill loss.

No new numerical point budget, risk percentage or reserve treatment is chosen here. $15,000 does not automatically authorize a 300-point loss. Retain existing strategy/stop decisions and independent risk controls, including Morning Bear DD1750 and the selected Morning Bull stop logic. Any reserve must state whether it is covered inside allocation or additional; capital and risk limits both apply.

## 5. Shared financial code and broker-aware paper stages

Both profiles use the same core accounting principles, financial processing, single-position admission and asynchronous ownership rules. Broker differences belong in explicit versioned data and adapters: margin, costs, execution assumptions, reporting and connectivity. Do not introduce different implicit principal/variation accounting merely because the broker or execution mode changes.

Pending entry, open position, pending close and Recovery Pending must continue blocking conflicting entry as required by FP-08/09. A public 15-contract program neither expands the current one-contract qualification nor permits a second strategy to open overlapping exposure. Broker netting and IFM ownership must agree.

Paper testing is required for **both IBKR and StoneX before any proposed live route**:

1. Local emulator/application backtest: explicit broker profile and pinned modeled inputs. A planned StoneX profile uses $15,000 internal allocation; any assumed external margin or fees must be visibly labeled assumptions. This document does not implement that emulator/profile.
2. Broker-provided paper/demo: validate actual connectivity, order/fill/cancel semantics, netting, account reporting and differences from live execution where access is available. Availability and access are not yet established for StoneX.
3. Separate future live-readiness decision using confirmed account terms, risk controls and reconciliation capability. Paper success alone is not live approval.

Broker/financial updates populate the cached financial view asynchronously. Strategy snapshots and evaluations remain in memory; audit and financial handoff retain their separate owners. Preserve material-operation durability and independent exits. This policy change is not a reason to add per-tick SQL or a synchronous audit drain.

## 6. Minimum future qualification and open inputs

Before implementing/activating a profile, record its identity/version with the financial scope and prove:

- Identical instrument, entry/exit fills and costs produce identical trade P&L across broker profiles; only declared capacity/execution differences may change admission/results.
- Opening cash does not incorrectly pay futures notional; fees, marked equity, realized close P&L, reservations and headroom reconcile under one explicit accounting policy in normal and reload paths.
- Applicable initial/maintenance requirements, margin increases and regime cutoffs constrain admission/headroom truthfully. Cheap published day margin cannot override a higher actual requirement.
- Duplicate callbacks, pending/open overlap, confirmed-close release and broker netting remain correct without strategy replay or hot-path external reads.

These are focused additions to existing financial qualification, not authorization for another broad harness or lifecycle run now. Existing failed evidence remains failed and retained.

Required external/policy inputs remain:

| Input | Needed decision/evidence |
|---|---|
| IBKR Canada | Actual account/contract margin snapshot, intraday eligibility and transition rules; use 1× initial as confirmed. |
| StoneX | Written corporate-account/desk initial and maintenance terms, cutoffs, 15-contract scope/aggregation, fees and execution/paper API access. |
| Risk | Approved adverse-point budget, basis, costs/gap allowances and treatment of reserves within or beyond allocation. |
| Larger size | Separate sizing/risk/netting qualification; no automatic expansion to 15 contracts or beyond. |

No account was contacted, opened or changed. No source/configuration change, database migration, financial execution, recovery clearance or service action is part of this documentation decision.
