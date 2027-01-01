# IFM broker contract-capital and paper-trading rules

**Revision:** 1.4 — capped StoneX, buffers/reductions, no loss-day lock and selected 15:45 ET flattening for both brokers, 27 December 2026.  
**Status:** User-selected policy directions, documentation only; broker/account terms and implementation remain unqualified.  
**Authority:** [Core financial principles 1.5](IFM-Core-Financial-Principles-v1.md), particularly FP-01/02/04/06/07/08/09/10/13/15. The user explicitly confirmed 1× applicable IBKR Canada initial margin and the selected policy in section 9.  
**Boundary:** No application code, runtime configuration, account, deployed risk limit or retained financial record is changed. Development stays stopped. No new financial execution or live trading is authorized. Preserve DR1/SB1/V33/V8, research baselines and the existing retained recovery owner. Full crash recovery remains deferred.

**Previous revisions:** [Exact revision 1.3 archive](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-revision-1.3-archive.md), SHA-256 `266f569aacb2c67265cf9b9ae6adc3a7c001789bea1b3c4f6317099e13211be1`; [exact revision 1.2 archive](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-revision-1.2-archive.md), SHA-256 `c94ca7271267983c16b7aa156e7417f7d788e11fcd45f49ed4a99d777c31347c`; [exact revision 1.1 archive](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-revision-1.1-archive.md), SHA-256 `05a610e9e316160ea25297992d2dde712c26a4c120cbf268f9a932e4b8ac07f7`; [exact revision 1.0 archive](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-revision-1.0-archive.md), SHA-256 `3d50bc61be51d8173e155a7665edb9522437aa1b9f804dc9e52d537f4fbbb0c2`.

**Revision 1.4 decision:** Section 9 is the selected prospective ES policy: StoneX $15,000 allocation, at most 15 contracts, additional 10% target / 5% warning buffers, cost-aware proactive reductions, no loss-triggered day lock, and normal-session 15:45 ET flattening for both brokers. StoneX 16:00 flattening and all uncapped/excess-margin alternatives remain preserved historical research, not active cases. Crossing $250,000 prompts institutional review only; the cap is not lifted automatically. The 16:30 ET StoneX broker transition remains provisional. Offline research qualified the stated model; it does not implement these rules in Development or qualify a live account.

**Revision 1.3 addition:** Section 8 selects the same one-tick-per-side starting research assumption for both brokers and specifies its interaction with cost-sensitive exits. Existing data/configuration, research results, application fills and protected packages remain unchanged.

**Revision 1.2 addition:** Section 7 documents broker commissions separately from total transaction costs. It changes neither selected contract allocation nor the original research/lifecycle fee assumptions, and does not activate a priced broker profile.

**Revision 1.1 review closure:** Section 2 distinguishes pinned accounting from changing margin; section 4.1 defines capacity and cache validity; section 5.1 incorporates fee completion and failed handoff behavior; section 6.1 separates the accounting fix, retained-run reconciliation and future broker-profile qualification. All five review clarifications are covered without changing the selected allocation amounts.

## 1. Selected rules

| Broker profile | IFM capital allocation | Meaning and scope |
|---|---|---|
| IBKR Canada, USD ES | **1× the applicable initial margin** | Use the requirement applicable to the actual Canadian account, qualified contract, side, quantity, portfolio and session regime. No additional 2× multiplier. |
| StoneX, USD ES | **US$15,000 per contract; at most 15 concurrent contracts** | Fixed internal IFM allocation plus section 9's separate buffer/cost reserves. Not a claim that StoneX charges $15,000 initial margin; the discounted broker minimum is not IFM's sizing basis. |

These prospective profiles replace the earlier fixed $50,000 / 2× $25,000 allocation assumption when separately implemented and qualified. Existing fixtures, accepted runs and protected references retain their original policy. Documentation does not migrate an outstanding position or clear an unresolved account.

For a simple outright position, StoneX's internal allocation is $15,000 × absolute contract quantity. Fifteen contracts require $225,000 allocation plus the selected $22,500 target buffer and applicable cost/other disjoint holds. The current declared research costs make the opening requirement $247,940.70 when broker initial is lower than allocation. The selected maximum is 15, not a minimum or an authorization to expand the presently qualified application/live quantity. Section 9 defines the equations and boundary.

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

Public cutoff descriptions differ: the dedicated schedule lists 07:45–15:45 US Central (ending 16:45 ET), while the general [pricing and margins page](https://www.stonex.com/en-us/trading/pricing-and-margins/) states a 16:30 ET day-to-overnight transition for most markets. The selected research uses the earlier **16:30 ET provisionally**, with internal flattening at 15:45 ET for both brokers. A desk's service hours do not by themselves establish account margin eligibility. Use written account-specific times, timezone/calendar and holidays for broker qualification; these pages alone do not qualify the intended corporation.

StoneX documents [institutional futures clearing and execution](https://www.stonex.com/en-us/business/futures/clearing-and-execution/), including electronic access and execution services. That supports considering it for the user's intended future live route. It does not establish this corporation's onboarding approval, margin concession, institutional pricing, API entitlement or paper/demo availability. No broker has been selected for immediate live activation.

## 4. Loss budget and margin are separate

For [ES contract terms](https://www.cmegroup.com/markets/equities/sp/e-mini-sandp500/specs), $50 per point and a 0.25-point tick mean $12.50 per tick. A 20-point adverse move costs $1,000 per contract before fees and execution effects at either broker. Lower required collateral does not reduce that market exposure.

Margin collateral is not spent as an expense for every point moved. Adverse marks reduce account equity and available headroom; realized cash and settlement follow the explicit accounting model. The broker may also change its required margin. Track equity, cash, collateral, reservations and maintenance headroom separately, without subtracting the same loss/reserve twice.

The user's desired open-trade risk basis is adverse point movement. A future approved policy must specify the point budget and whether it measures entry-to-worst-price loss or peak-to-trough giveback; those are different. Estimated loss exposure is adverse points × $50 × absolute contracts, plus declared costs/slippage/gap allowances. The actual maximum adverse excursion is observable during/after the trade, not knowable in advance. A modeled stop is not a guaranteed maximum fill loss.

Section 9 selects an **additional capital buffer**, not a new strategy point stop or permitted-loss percentage. $15,000 does not automatically authorize a 300-point loss. Retain existing strategy/stop decisions and independent risk controls, including Morning Bear DD1750 and the selected Morning Bull stop logic. The target/warning reserve is additional to allocation/shared broker collateral, not included inside the $15,000 amount and not a cash expense; capital and risk limits both apply. No loss-triggered day lock or Morning Bear-only daily lock is selected.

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
| Risk | Section 9 selects additional 10%/5% buffers and reduction arithmetic. Application binding, account-specific adverse-point/stress budgets, execution/gap allowances and live reduction handling still require qualification. |
| Larger size | The research cap is 15. It does not qualify that size in an application/live account. Above $250,000 is an institutional-review checkpoint; exceeding 15 needs confirmed terms and separate approval/qualification, not an automatic balance trigger. |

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

## 9. Selected capped policy, buffers, reductions and session flattening

This section records the user's decision after the buffered no-lock research. It supersedes older **prospective-policy** wording that leaves these particular buffers undefined or presents 15 contracts only as an arithmetic example. It does not alter historical research, accounting, runtime configuration, existing financial authority or protection terms. Application implementation, broker-backed paper qualification and live approval are separate steps under sections 5–6 and core FP-14/15.

### 9.1 Scope and limits

| Item | Selected direction |
|---|---|
| StoneX allocation | $15,000 USD per ES contract, plus separate target buffer and cost/other disjoint reserves. |
| StoneX maximum | 15 concurrent contracts across the scoped account/fund ES position and pending-opening commitments, not 15 per strategy or wave. Count filled open quantity plus only the unfilled remaining opening commitments, without double-counting partial entry fills. A pending reduction cannot lower counted exposure before its fills. This is not 15 trades per day. |
| IBKR allocation | 1× currently applicable initial margin for the qualified account/regime. The fixed research reference is $23,606.89 intraday; no new 2× multiplier or StoneX 15-contract permission is added. Existing application quantity authority remains unchanged. |
| Institutional checkpoint | Account balance **above $250,000** prompts review/application for institutional execution and written margin/fee terms. Record the balance's cash/equity and tax/fee status; a temporary unrealized peak is not institutional approval. The cap stays 15 until separately approved terms and qualification authorize otherwise. |
| Active research/development direction | StoneX capped-at-15 only. Uncapped, whole-position $29,000 and excess-only tier studies are preserved sensitivity evidence, not active assumptions or broker-confirmed tiers. |
| Day-lock policy | No loss-triggered portfolio-wide or Morning Bear-only day lock. Normal strategy exits remain active; a DD1750 exit does not automatically end trading for that day. |
| Session close | Both brokers: normal-session **15:45 ET flat-by**, with no new entries from close-order release onward. This scheduled entry-window closure is not a loss-day lock. |

All four existing ES strategies retain their entry/exit rules. The portfolio financial/risk owner manages aggregate capacity and reductions; the strategy does not gain financial authority. Pending/open-position blocking and broker netting remain mandatory across strategies.

### 9.2 Additional target and warning buffers

Let `A` be internal allocation per contract, `T = ceil_cent(0.10 × A)` the **additional target buffer**, and `W = ceil_cent(0.05 × A)` the **additional warning buffer**. Round upward to the nearest USD cent. The two levels provide hysteresis: admit/restore to the higher target, act when below the lower warning. They were selected as simple research-policy values before observing this run, not optimized parameters, broker requirements, strategy stop widths or guaranteed daily loss bounds.

| Profile/reference | `A` | `T` | `W` | Allocation + target, before costs | Allocation + warning, before exit reserve |
|---|---:|---:|---:|---:|---:|
| StoneX | $15,000.00 | $1,500.00 | $750.00 | $16,500.00 | $15,750.00 |
| IBKR fixed intraday research reference | $23,606.89 | $2,360.69 | $1,180.35 | $25,967.58 | $24,787.24 |

If actual broker initial or maintenance exceeds internal allocation, the corresponding higher broker requirement still governs the equations below. Do not treat the table as permission to ignore margin changes, account limits or other independent risk budgets. Store the selected policy/version once and evaluate current valid cached facts in RAM.

### 9.3 Entry sizing and cost-aware reduction arithmetic

Use section 4.1's eligible equity `E = C + U`; posted opening/closing costs are already in `C`. For the declared one-position USD scope, a proposed quantity `q` requires:

```text
Entry capital(q) = max(q × A, broker_initial(q))
                 + q × T
                 + unposted entry and exit cost reserves(q)
                 + other disjoint holds

Choose the largest whole q with E >= Entry capital(q), subject to the
StoneX 15 cap, actual broker limits and all existing admission controls.
```

With linear current requirements, no other holds and no entry cost posted yet, the research uses `floor(E / (max(A, initial_per_contract) + T + entry_cost + exit_cost))`, then applies the cap. Shared internal/broker collateral uses `max`, not a sum. Reserving capital does not deduct it from cash or NLV.

The qualified research freezes modeled all-in normal fees at $2.19 per side for StoneX **provisionally**, and $2.24 for IBKR, plus one adverse tick ($12.50) per executed side. Thus one remaining closing side is $14.69/$14.74 per contract in that research model. These are declared scenario values, not confirmed account quotes or new live fee defaults. StoneX entry target including both cost sides is $16,529.38 per contract: $50,000 funds 3; $250,000 funds 15; 15 require $247,940.70 when actual broker initial is lower than the allocation. The IBKR reference target including costs is $25,997.06, so $50,000 initially funds **one**, not two, contracts. Preserve that policy impact in comparisons.

For actual remaining quantity `q`, trigger a preventive reduction when:

```text
E < max(q × A, broker_maintenance(q))
    + q × W + unposted remaining exit reserve(q) + other disjoint holds
```

Equality alone is not a breach. Choose the largest retained whole quantity `k < q` that restores the target **after the planned closing costs**:

```text
E - estimated cost to close(q - k)
    >= max(k × A, broker_maintenance(k))
       + k × T + unposted remaining exit reserve(k)
       + other remaining disjoint holds
```

For constant per-contract maintenance `m`, a uniform remaining closing-side cost `h` and no other holds, this simplifies to `k = floor((E - q × h) / (max(A, m) + T))`, clamped to `[0, q - 1]`. The `q × h` covers closing the reduced contracts plus reserving eventual closes of the retained contracts; do not charge those estimated costs twice. Nonlinear broker requirements or different costs require the explicit inequality, not this shortcut. A retained `k = 0` is a preventive full close, not a new day-lock instruction.

### 9.4 Ownership, execution and remaining-position protection

The portfolio risk/financial owner updates equity, headroom and policy state from cached price, broker-requirement, fill and fee facts, independently of ITI arrival. No SQL, website request, snapshot hashing, serialization or global audit drain belongs in the per-price/per-signal strategy path. Financial decisions/intents/fills and accounting remain material operations under core FP-06/07/10/11; their durable processing is asynchronous to the strategy, not optional.

Latch at most one pending risk-reduction operation for the remaining exposure, with its original identity. Repeated prices/signals do not create duplicate closes. The offline model fills at the **next raw observation** after warning; a rebound cannot cancel it or retain more than originally planned, while a worse fill-time mark can require further reduction. A scheduled/native full close adopts or supersedes a pending partial reduction without closing the same contracts twice. Real execution must use actual broker order/fill/cancel evidence and handle partial or ambiguous outcomes through the existing owner; full execution of a reduction order is not proof that realistic partial-order fills have been qualified.

Only confirmed fills reduce actual quantity, release the corresponding capacity and realize matched price P&L. Keep the original entry basis and per-contract strategy threshold, extreme, stop and activation state for the remaining quantity. Do not restart the strategy position, loosen a stop, add contracts during the same position or free the single-position slot merely because part of it closed. Entry charges stay posted once; each reduced/final quantity receives its applicable closing charge once. Margin or released buffer never becomes a fictional P&L/cash posting.

An IFM-initiated preventive reduction uses the normal execution-cost profile; it is not automatically charged a broker staff liquidation penalty. The declared research retains a conditional $50 per remaining StoneX contract only for a modeled **broker** liquidation, based provisionally on a public retail procedure, not confirmed corporate/fund terms. Actual exceptional charges require their real account schedule and event. IBKR extra liquidation fees were explicitly modeled at zero, not verified as a universal account exemption.

Emergency maintenance checks and independent exits stay active. Broker intervention, adverse gaps, changing house requirements, unavailable marks or broker access can still defeat prevention; do not guarantee zero live liquidations. Uncertainty, real broker/account locks, unresolved fees/dispatch/fills and Recovery Pending still block new risk as required. **No routine rest-of-day policy lock** follows an ordinary loss, Morning Bear DD1750, preventive full close or modeled broker close; later independent qualifying waves may enter only after normal funding/authority/financial-completion checks pass. Do not invent same-wave retries, ignore a real broker restriction or bypass an unresolved owner.

### 9.5 Selected session flattener and broker transition

Both brokers retain normal-session **15:45 America/New_York flat-by deadlines**. Research uses the original session calendar, including **12:45 ET on known early-close days**. These times must be represented with timezone/DST and a qualified holiday/session calendar; an account-specific earlier deadline takes precedence. The StoneX **16:00 ET** alternative remains archived counterfactual research and is not the selected schedule.

The bounded research releases a pre-scheduled marketable close **one second before** its deadline (15:44:59 on normal days), then uses the first eligible raw-price observation. It never retrospectively selects the last tick before the deadline. Reject new entries from release onward. Normal strategy exits can close sooner. A due pre-scheduled close is processed before a same-observation modeled margin step; preserve causal ordering and avoid a second reduction/close.

A live release lead/order type must be separately qualified for latency, market liquidity, fills and the actual account calendar; one second is not a guaranteed real-market execution bound. Record requested deadline, release, actual order/fill times, remaining exposure and any lateness. Missing prices, partial fills or a failed close remain real outstanding exposure requiring financial-owner action; do not fabricate flatness, clear the owner or restart entries after the deadline.

StoneX's selected **provisional 16:30 ET day-to-overnight transition** is separate from IFM's 15:45 ET close. The general pricing page states 16:30 for most markets; another retail schedule implies 16:45, and corporate/holiday terms are not confirmed. The research used $1,450 initial and maintenance per contract up to 15 before the transition, and a modeled $29,000 reference afterward; none of the selected positions reached that overnight regime. The post-transition amount/maintenance treatment is an assumption, not an exchange/account quote. IBKR retains its own dated initial/maintenance references and explicitly modeled transition; do not infer its margin regime from StoneX desk hours. Obtain written terms before broker-backed qualification.

### 9.6 Existing research evidence and remaining qualification

The selected evidence is [buffered no-lock research acceptance](D:/IFM/Backtesting/Research/stonex-cap15-buffer-no-lock-flatten-2024-26-v1/final-acceptance.json), [independent audit](D:/IFM/Backtesting/Research/stonex-cap15-buffer-no-lock-flatten-2024-26-v1/verification.json), [all-column report](D:/IFM/Backtesting/Research/stonex-cap15-buffer-no-lock-flatten-2024-26-v1/comparison-report.md) and [trade-level cutoff comparison](D:/IFM/Backtesting/Research/stonex-cap15-buffer-no-lock-flatten-2024-26-v1/flatten-timing-changes.csv). It used the existing 499-session raw-source corpus, replaying the 482 comparable sessions while retaining the 17 legacy exclusions, and reused all 438 saved pre-capacity proposals. Original 428-trade StoneX/IBKR controls matched exactly; source/package/history baselines were preserved.

| Selected 15:45 research case | Ending balance after two years | Preventive partial reductions | Broker liquidations | Loss-day locks | Late flat-by exits |
|---|---:|---:|---:|---:|---:|
| StoneX capped15 | $388,038.87 | 3 (one contract each) | 0 | 0 | 0 |
| IBKR | $180,428.04 | 0 | 0 | 0 | 0 |

These results start at $50,000 and apply a flat **modeled 26.5% annual USD profit tax**, not an actual Canadian tax-return assessment. They retain explicit fees and one-tick-per-side slippage and are offline mathematical research, not proof of application order durability, broker execution at size, actual account eligibility or full crash recovery. The 16:00 comparison ended at $389,023.48, only $984.61 higher overall but $5,337.40 lower at Year1 end; it remains preserved rather than silently replacing the selected 15:45 schedule. All comparison columns and historical scenarios remain available; historical uncapped results are inactive.

Before application/paper activation, qualify only the missing bindings and focused cases: current cached requirements and stale-data rejection; cap including pending commitments; cost/buffer equality and cent rounding; changed entry size; delayed/duplicate/partial reduction outcomes; worsening/rebounding marks without duplicate closes; split-fill P&L/fees and unchanged remaining protection; eligible later waves without a loss-day lock; actual broker restrictions and Recovery Pending; native/scheduled close coalescing; timezone/early-session deadlines, missing prices and truthful lateness. Reuse existing evidence where applicable. No code changes, new tests/backtests, runtime startup, account action, recovery clearance or live activation are authorized by this documentation update.
