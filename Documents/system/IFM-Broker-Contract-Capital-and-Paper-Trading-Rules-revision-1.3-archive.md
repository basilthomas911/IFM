# IFM broker contract-capital and paper-trading rules

**Revision:** 1.3 — one-tick-per-side research slippage and broker-cost effects on exits, 27 December 2026.  
**Status:** User-selected policy directions, documentation only; broker/account terms and implementation remain unqualified.  
**Authority:** [Core financial principles 1.4](IFM-Core-Financial-Principles-v1.md), particularly FP-01/02/04/06/07/08/09/10/13/15. The user explicitly confirmed 1× applicable IBKR Canada initial margin.  
**Boundary:** No application code, configuration, account, risk limit or retained financial record is changed. Development stays stopped. No new financial execution or live trading is authorized. Preserve DR1/SB1/V33/V8, research baselines and the existing retained recovery owner. Full crash recovery remains deferred.

**Previous revisions:** [Exact revision 1.2 archive](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-revision-1.2-archive.md), SHA-256 `c94ca7271267983c16b7aa156e7417f7d788e11fcd45f49ed4a99d777c31347c`; [exact revision 1.1 archive](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-revision-1.1-archive.md), SHA-256 `05a610e9e316160ea25297992d2dde712c26a4c120cbf268f9a932e4b8ac07f7`; [exact revision 1.0 archive](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-revision-1.0-archive.md), SHA-256 `3d50bc61be51d8173e155a7665edb9522437aa1b9f804dc9e52d537f4fbbb0c2`.

**Revision 1.3 addition:** Section 8 selects the same one-tick-per-side starting research assumption for both brokers and specifies its interaction with cost-sensitive exits. Existing data/configuration, research results, application fills and protected packages remain unchanged.

**Revision 1.2 addition:** Section 7 documents broker commissions separately from total transaction costs. It changes neither selected contract allocation nor the original research/lifecycle fee assumptions, and does not activate a priced broker profile.

**Revision 1.1 review closure:** Section 2 distinguishes pinned accounting from changing margin; section 4.1 defines capacity and cache validity; section 5.1 incorporates fee completion and failed handoff behavior; section 6.1 separates the accounting fix, retained-run reconciliation and future broker-profile qualification. All five review clarifications are covered without changing the selected allocation amounts.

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

The operation's accounting identity and original admission evidence remain fixed; current broker requirements do not. Apply authoritative margin changes and scheduled eligibility/cutoff transitions to existing exposure as well as proposed entries. IBKR's 1× rule follows the currently applicable initial requirement; StoneX's internal $15,000 allocation stays fixed while its external margin constraint changes. Keep both the admission-time observation and subsequent requirement revisions. A headroom breach updates risk/admission status and invokes existing financial-owner controls; it neither rewrites historical postings nor prescribes the deferred urgent-close algorithm.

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

### 4.1 Capacity arithmetic and cached-view validity

Use the following declared model only for an isolated USD cash-only intraday scope where the same eligible equity supports IFM allocation and broker collateral. It assumes no other assets, transfers, FX or collateral haircuts. A live/portfolio-margin adapter must explicitly map its equity and collateral eligibility instead of treating these equations as universal broker calculations.

| Symbol | Definition |
|---|---|
| `C` | Cash after confirmed realized P&L, fees and cash movements under the selected accounting model. |
| `U` | Signed unrealized P&L on remaining open quantity from a valid cached mark and matched basis; no P&L already realized in `C`. |
| `E = C + U` | Eligible marked equity for this declared model. |
| `I` | Internal allocation for admitted open exposure and pending-opening commitments, counted once per obligation. StoneX uses $15,000 per contract; IBKR uses the applicable 1× initial rule. A pending close does not reserve the same position a second time. |
| `B_initial`, `B_maintenance` | Authoritative aggregate broker initial and maintenance requirements for the evaluated actual/proposed exposure and working commitments. Do not assume linear per-contract treatment where the broker supplies a portfolio requirement. |
| `R_add` | Only approved loss/stress reserves explicitly additional to the capital/collateral already covered. |
| `F_unposted` | Declared hold for fees/costs not yet in `C`; exclude fees already posted. This hold does not book an estimated fee as actual cash expense. |
| `H_other` | Other explicitly disjoint capital holds in the same scope; none may duplicate the other terms. |

For this shared-collateral model:

- Required entry capital: `K = max(I, B_initial) + R_add + F_unposted + H_other`.
- Free entry capacity: `E - K`, evaluated using the proposed post-admission totals; nonnegative capacity is necessary but does not override other risk/admission controls.
- Broker maintenance headroom: `E - B_maintenance`, separately reported. Protected internal holds still constrain IFM admission; do not call all broker maintenance headroom spendable IFM capacity.

Do not subtract `I` and `B_initial` again from `C` as fictitious cash payments. For non-overlapping/segregated collateral pools, an adapter must supply the explicit approved aggregation rather than take a global maximum. A one-position block can refuse a second entry even if its arithmetic capacity is positive.

**Illustrative StoneX arithmetic, not a margin quote or new risk policy:** Begin with $100,000 cash. After a confirmed $1 entry fee, `C = $99,999`. A 20-point adverse mark on one ES contract gives `U = -$1,000`, so `E = $98,999`. Assume solely for this example `I = $15,000`, `B_initial = $10,000`, `B_maintenance = $8,000`, and all additional holds zero. Then `K = $15,000`, free entry capacity is `$83,999`, and maintenance headroom is `$90,999`. Do not deduct the $1 fee or $1,000 marked loss again. If broker initial rises to $18,000, `K` rises to $18,000 and capacity falls to `$80,999`, while cash stays $99,999. None of the assumed broker amounts is asserted as a real StoneX requirement, and the zero additional hold is not approval of a zero reserve for implementation.

The cached view must carry scope, accounting/allocation identity, financial generation/revision, margin regime/effective time, mark time/source, required order/fill/fee coverage and validity. Initialization must identify configured freshness limits and their clock; use virtual/event time for declared replay and authoritative live time for live operation. Missing marks, expired requirements, coverage gaps or inconsistent scope make the view unavailable for new admission. A monotonically increasing revision alone is insufficient. The owner refreshes RAM asynchronously; strategy evaluation never repairs the view using SQL/broker calls. The final serialized owner checks current validity before accepting new risk. Invalid data must not prevent recording genuine outcomes or abandon independent exits.

## 5. Shared financial code and broker-aware paper stages

Both profiles use the same core accounting principles, financial processing, single-position admission and asynchronous ownership rules. Broker differences belong in explicit versioned data and adapters: margin, costs, execution assumptions, reporting and connectivity. Do not introduce different implicit principal/variation accounting merely because the broker or execution mode changes.

Pending entry, open position, pending close and Recovery Pending must continue blocking conflicting entry as required by FP-08/09. A public 15-contract program neither expands the current one-contract qualification nor permits a second strategy to open overlapping exposure. Broker netting and IFM ownership must agree.

Paper testing is required for **both IBKR and StoneX before any proposed live route**:

1. Local emulator/application backtest: explicit broker profile and pinned modeled inputs. A planned StoneX profile uses $15,000 internal allocation; any assumed external margin or fees must be visibly labeled assumptions. This document does not implement that emulator/profile.
2. Broker-provided paper/demo: validate actual connectivity, order/fill/cancel semantics, netting, account reporting and differences from live execution where access is available. Availability and access are not yet established for StoneX.
3. Separate future live-readiness decision using confirmed account terms, risk controls and reconciliation capability. Paper success alone is not live approval.

Broker/financial updates populate the cached financial view asynchronously. Strategy snapshots and evaluations remain in memory; audit and financial handoff retain their separate owners. Preserve material-operation durability and independent exits. This policy change is not a reason to add per-tick SQL or a synchronous audit drain.

### 5.1 Fee completion and handoff failure use existing owners

Apply core FP-06/09: pin an explicit fee-completion rule and evidence source for the selected scope. The controlled emulator uses its declared final fee facts per execution; broker-backed testing needs its qualified coverage/finality rule. Broker flatness, timeouts and estimates alone do not establish financial completion. Missing required fees remain reconciliation pending under existing blocking rules. A later legitimate correction is a linked, idempotent adjustment/reversal with its own revision, not replacement of an old posting or replay of the whole trade. It updates cash, net P&L and current risk state asynchronously without reopening the broker position or clearing a newer reservation. Do not invent a broker fee-finality timeout or generic accrual design as part of the binding fix.

Apply core FP-07/08 and [bridge 2.9](ES-Daily-InMemory-Financial-Bridge-Design-v1.md): rejection before owner acceptance is an explicit error, not Pending/Submitted, and cannot dispatch. Acceptance atomically reserves the slot and returns Pending; required intent/evidence becomes durable off the strategy thread before broker ambiguity. Persistence failure may release only that operation after conclusive normal non-dispatch resolution. Ambiguous commit/dispatch or a lost broker reply retains the original owner/identity and entry block for reconciliation. Never use queue failure or timeout to clear potentially executed work. Do not introduce another queue/protocol or stop existing independent exits; full process-loss recovery remains deferred.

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

### 6.1 Accounting-fix boundary and focused evidence

The immediate accounting binding fix is separate from implementing these prospective broker profiles. Reuse the original fixture's declared capital policy for its qualification; do not demand StoneX onboarding or change the $50,000 historical fixture merely to fix variation-model accounting.

Follow core section 7.1's two tracks. New isolated scopes must consistently bind and durably identify the variation model across all participating hosts and show correct opening/intermediate/closing balances. The retained mismatched scope requires a pre-execution, evidence-backed procedure for its original accounting model, exact outstanding operations, expected entries/balances and existing reconciliation owner. An already-filled close is reconciled using its original facts, without resubmission, changed hashes, injected capital or strategy replay. If that cannot be proven safely, retain it for a separately reviewed remediation decision. Neither track's success automatically qualifies the other or clears the unresolved account.

For each change, add only missing focused coverage: fixed accounting identity plus dynamic margin, marked-equity/capacity arithmetic and stale-view rejection, late/duplicate fee revisions and release isolation, pre-acceptance queue rejection, persistence failure with proven non-dispatch, and ambiguous dispatch retaining ownership. Qualify any future broker profile separately using confirmed or explicitly modeled terms. These requirements do not authorize a run now or expand the deferred full crash-recovery design.

## 7. Commission and transaction-cost rules

### 7.1 IBKR Canada — USD ES

The [IBKR Canada futures schedule](https://www.interactivebrokers.ca/en/pricing/commissions-futures.php), checked 27 December 2026, gives these broker execution charges for USD US futures:

| Monthly eligible contract volume | Tiered broker charge per contract-side |
|---|---:|
| First 1,000 | US$0.85 |
| 1,001–10,000 | US$0.65 |
| 10,001–20,000 | US$0.45 |
| Above 20,000 | US$0.25 |

The fixed broker charge is US$0.85. Applicable exchange/regulatory charges are additional for this US product. Tiers apply marginally to eligible monthly volume, not retrospectively to all executions. Confirm the account's aggregation and pricing arrangement. These are USD ES references, not the separate Canadian-market CAD futures rates. The account's actual fee reports govern confirmed charges.

Record the selected fixed/tiered plan, calendar-month volume state/reset and effective schedule. Opening and closing each contribute executed contract-sides; larger quantity contributes its executed contracts, not simply one completed trade. A standalone replay must declare its starting month-to-date volume or deliberately select a fixed modeled schedule. Do not infer the whole account's tier from this strategy's trade count alone.

A low-volume one-contract round turn has US$1.70 in broker commission alone if both sides use US$0.85. That excludes all applicable non-broker components. This document does not select an all-in ES price from a generic website example: verify the account's exchange status, fee schedule and execution/statement breakdown. Additional program/advisor, tax or other account-specific charges must be included when applicable; do not assume exemption solely from corporate status or Canadian residence.

### 7.2 StoneX — USD ES

The [public trading-cost schedule](https://www.stonex.com/en-us/trading/pricing-and-margins/), checked 27 December 2026, lists US$0.80 per standard/mini contract per side, with exchange/regulatory charges separate where applicable. This implies US$1.60 broker commission for a one-contract round turn only if that rate actually applies. [StoneX account information](https://www.stonex.com/en-us/futures/accounts/) describes negotiated pricing; no applicable Canadian corporate/US FCM desk quote has been obtained.

Treat US$0.80 as a published comparison reference, not an approved institutional emulator default or guaranteed all-in rate. Obtain the written schedule covering account/entity, platform/API, execution versus clearing/give-up arrangements, volume brackets, minimums and all external/routing charges. A lower margin program does not establish a commission discount. No assumption of identical third-party fees between StoneX and IBKR is made.

### 7.3 Common calculation, evidence and qualification

Apply core FP-04/06 and section 5.1. Store a versioned cost profile as explicit prepared configuration; the runtime reads RAM. Distinguish estimated/reserved costs from actual confirmed cost postings. If actual broker statements provide an all-in total, preserve that total and its available breakdown without charging its components twice. If component details arrive later, reconcile them against the already recorded total rather than book a second complete fee. All revisions preserve original evidence and use normal idempotent adjustment identities.

For a simple trade, sum charges on every opening and closing execution using the declared charging basis, currency and rounding. Per-order minimums or mixed-rate partial fills require their actual aggregation rule, not unconditional multiplication of one per-side number. Convert currencies only using an explicit qualified FX policy; USD ES cost references are not automatically CAD amounts because the account is Canadian. Confirm tax applicability rather than inserting a blanket tax rate.

Net trade P&L includes transaction commission, exchange, clearing, regulatory and other applicable execution charges, with rebates/credits identified separately. Report recurring market-data/platform/connectivity overhead separately unless the reporting policy explicitly allocates it; retain such expenses in portfolio reporting when modeled. Model any liquidation or other exceptional charges only when the relevant event and applicable terms exist. Do not treat a canceled unfilled order as a filled contract-side or assume cancellation has no possible contractual charge.

Before adopting a priced broker profile, confirm or explicitly model each required component, including any valid zero component, and label the status. Missing values are unknown, not zero. Keep actual contract capital allocation independent of commission: IBKR remains 1× applicable initial margin; StoneX remains $15,000 per contract. Include unposted cost holds once in section 4.1's arithmetic, replacing/releasing the corresponding hold as actual costs are posted, without subtracting both the full old estimate and the same paid fee.

Future focused checks should cover two-sided versus round-turn counting, quantity/partial fills, a marginal tier boundary and month reset where tiered pricing is used, all-in/component deduplication, configured rounding/currency, late corrected fees, unchanged capital allocation, and no hot-path I/O. Reuse existing fee/idempotency evidence where applicable. Exact historical fixture costs, the core $1-per-side example and retained broker receipts remain unchanged; changing prospective cost assumptions requires a separately versioned case/profile and explicit result comparison.

**Outstanding inputs:** The actual IBKR plan and applicable complete fee schedule, the StoneX written account/desk quote and full fee breakdown, any account-specific taxes/discounts/minimums, and the chosen future simulation profile. No broker was contacted and no new commission configuration was applied. These future profile inputs do not block implementing the narrow accounting binding fix against its original declared fixture costs.

## 8. Research slippage and cost-sensitive exits

### 8.1 Common starting assumption, separate broker fee schedules

| Prospective research profile | Entry slippage per executed contract | Exit slippage per executed contract | Round-trip slippage per contract |
|---|---:|---:|---:|
| IBKR Canada, USD ES | 1 adverse tick = $12.50 | 1 adverse tick = $12.50 | $25.00 |
| StoneX, USD ES | 1 adverse tick = $12.50 | 1 adverse tick = $12.50 | $25.00 |

This documents the user's selected initial modeling assumption; it is not measured broker execution, an actual transaction fee, a maximum adverse fill or a configured runtime change. It applies to each executed side/quantity, not each unfilled order, signal or callback. It neither assumes that StoneX executes better nor derives execution quality from either broker's margin requirement. Broker-specific calibration later needs appropriate quote/order/fill evidence for order type, size, session and execution route; raw trade prints alone cannot establish queue priority, spread, depth or fill probability.

For `SeparateCost`, with `s = 1`, tick size `t = 0.25`, multiplier `m = 50` and a fully opened/closed quantity `q`:

```text
Slippage per side = s × t × m × q = $12.50 × q
Round-trip slippage = $25 × q
Observed-price gross = direction × (observed exit − observed entry) × m × q
Net research P&L = observed-price gross − applicable transaction fees − $25 × q
```

The archived compatible prepared settings are [one tick per side and SeparateCost](../../scripts/Research/Prepare-EsDailyResearchInputs.py), with $2.25 modeled fees per side before 1 July 2026 and $2.24 from that date. Thus the original one-contract total cost is $29.50/$29.48. The field called commission in that research configuration represents its declared modeled fee amount; it must not be confused with only the published $0.85 IBKR broker component.

Using section 7's published commission references only, prospective total round-trip costs would be `$25 + $1.70 + X_IBKR` and `$25 + $1.60 + X_StoneX`, respectively. Each `X` is the applicable additional round-trip transaction cost under that account's complete profile, not an assumed zero or a common fee at both brokers. Rates/tiers can differ between executions. No exact broker all-in cost is selected until remaining components are confirmed or explicitly modeled. Historical-dated studies require historical or declared modeled fee schedules; today's public prices are not evidence of past charges.

The runner also supports [InFillPrice versus SeparateCost](../../TomasAI.IFM.Application.Backtesting.Research.Runner/ResearchReplay.cs) and [charges separate slippage only in SeparateCost mode](../../TomasAI.IFM.Application.Backtesting.Research/ResearchMetricsAccumulator.cs). `InFillPrice` raises buys and lowers sells by the configured tick allowance; its P&L already includes that adjustment. Do not also deduct $25, shift raw prices and charge the same slippage again, or apply this allowance to actual accepted fills as a fictitious fee. Switching treatment can change monitoring because the entry fill is an input to protection; the two modes are not automatically identical strategy paths.

### 8.2 Morning Bull cost-covered floor

The [adopted exponential-study source](D:/IFM/Backtesting/Research/morning-bull-exponential-tightening-v1/run.py) reads each original trade's full `Costs`, derives a floor in ES ticks, and applies that floor when the existing post-extension stop activates. Under this separate-cost observed-price convention, for one contract:

```text
C_roundtrip = modeled opening fees + modeled closing fees + $25 slippage
Floor ticks = ceil(C_roundtrip / $12.50)
Long cost-covered floor price = observed entry price + 0.25 × floor ticks
Effective post-activation stop = max(cost-covered floor, extreme anchor − current trail width)
```

The existing non-loosening ratchet and entry-locked threshold/exponential-width logic still apply. This does not activate the floor before the first qualifying extension or immediately reset the initial stop width to half the entry threshold. Preserve the accepted activation, width progression and minimum-width rules.

| Historical total cost per contract | Tick-rounded floor | Price offset from observed entry |
|---|---:|---:|
| $29.50 | ceil(29.50 / 12.50) = 3 ticks | +0.75 points |
| $29.48 | ceil(29.48 / 12.50) = 3 ticks | +0.75 points |

Prospective broker costs use their own complete `C_roundtrip`; do not substitute broker commission alone. A cost change within the same tick bucket leaves this floor unchanged; crossing a bucket can move it. At exactly $25 the formula yields two ticks, whereas any amount above $25 through $37.50 yields three. The archived source's `floor_ticks == 3` assertion is evidence specific to its frozen costs, not a valid general constraint for future broker profiles. No assertion/code is changed here.

This floor covers the declared modeled cost at the reference exit price. It does not guarantee nonnegative actual net P&L through gaps, extra costs or adverse execution. For actual or slippage-adjusted fill models, define the reference price and already-incurred versus remaining estimated cost explicitly; do not reuse a raw-price floor and add already embedded entry slippage again. Lock the selected cost estimate/profile with accepted protection terms; late actual fees update financial records and expose deviations, rather than silently rewriting the accepted floor or old strategy decisions.

### 8.3 Morning Bear DD1750 and marked-P&L convention

The preserved [DD1750 research comparison source](D:/IFM/Backtesting/Research/morning-bear-qualified-extension-entry-atr-v1/run.py) uses the original cost field unchanged. Its raw-price short calculation, expressed in USD for one contract, is:

```text
Gross open P&L = (observed entry − current observed price) × $50
Open marked P&L = gross open P&L − C_roundtrip / 2
Peak = max(previous peak, open marked P&L), initially zero
Trigger DD1750 when peak − open marked P&L >= $1,750
Closed net P&L = observed-price gross on actual research exit row − C_roundtrip
```

The archived code uses integer cents and `cost_cents // 2`; retain its exact convention, including any declared rounding, when reproducing it. Original $29.50/$29.48 means $14.75/$14.74 deducted in the open mark. This includes one modeled slippage side and the modeled half-fee charge; it is not a journal entry or proof that half of all eventual broker costs has actually been charged.

Changing costs can affect the trigger near the initial zero peak and final net/marked drawdown. Once a positive running peak is established, a constant cost offset cancels between peak and current mark; a different fee does not necessarily move every subsequent trigger. Remaining closing cost and an observed price gap can make final drawdown exceed $1,750. DD1750 remains peak-to-mark giveback, not a guaranteed fixed $1,750 maximum loss from entry. Preserve the existing Morning Bear signals, entry, DD1750 and selected profit-exit rule; this source is cited for the cost convention, not as authorization to adopt its alternative exit experiment.

Baseline-compatible broker studies retain the half-round-trip marked-cost convention explicitly. A future financial/quote-based model distinguishing actual incurred opening charges from estimated remaining closing charges is a different declared convention and must be separately specified and approved; asymmetric fees, month/tier changes or odd-cent totals must not be hidden by an unconditional half-cost assumption. No change to that convention is made here.

### 8.4 Preservation and future comparison requirements

Preserve original research source/configuration, input provenance, entries, costs, exit paths, capacity results and reports. The one-tick assumption applies initially to both prospective broker profiles without changing DR1/SB1/V33/V8 or the core financial example's $1-per-side, zero-slippage fixture. Actual retained fills, fees and accounting keep their original identities and economics.

When a new broker cost profile is implemented later, use a separately versioned case and report both the frozen baseline and broker-specific result. Re-evaluate any cost-sensitive stop/mark with its declared reference prices, traverse the affected price paths, and recalculate chronological shared capacity so changed exit times can change later admission truthfully. Distinguish a simple fixed-trades cost attribution from a complete strategy rerun. Keep ITI/source observations, entry rules and stop-rule parameters unchanged unless separately authorized; model cost effects without inventing different signals.

Add only focused missing checks for the $12.50/$25 arithmetic and quantity, adverse buy/sell signs, no double charging across treatments, floor tick boundaries, the declared DD1750 cost convention, and relevant changed exit/capacity results. Reuse existing source/history; there is no request to run new research/lifecycles now, refresh broker prices per tick, add hot-path serialization/SQL or implement crash recovery. The existing broker fee inputs remain incomplete; this documentation is not proof of live execution quality or broker readiness.
