# IFM core financial principles

**Revision:** 1.5 — selected capped StoneX policy, preventive buffers/reductions, no loss-day lock and 15:45 ET flattening for both brokers, 27 December 2026.  
**Status:** User-selected prospective policy, documentation only. Requirements and research evidence are not claims that the current application or a live broker profile satisfies them.  
**Purpose:** The common reference for any change that can affect cash, P&L, fees, positions, financial authority, margin, risk capacity, order outcomes or reconciliation. Applies to C#, the planned Rust implementation, Development, application backtesting and their financial/broker adapters. Research has the additional limitations in FP-14.  
**Change boundary:** This revision changes documentation only. It authorizes no implementation, accounting migration, financial execution, deployment or recovery clearance. Development and financial execution remain stopped; the already-running retained recovery owner and its records remain preserved. DR1, SB1, V33, original V8 and research baselines remain unchanged.

**Previous revisions:** [Exact revision 1.4 archive](IFM-Core-Financial-Principles-revision-1.4-archive.md), SHA-256 `83c70b8503d1fb00f4165070fb89eb0f93289960dace6e013b61bdd7ee351891`; [exact revision 1.3 archive](IFM-Core-Financial-Principles-revision-1.3-archive.md), SHA-256 `24fd5885844feefc9539252c095bc54339fd55592cad191cc39c5f6880e13f4a`; [exact revision 1.2 archive](IFM-Core-Financial-Principles-revision-1.2-archive.md), SHA-256 `5422e48d13f57edec891230849d4f2800dbea59b1071ee318092f00e296aed5c`; [exact revision 1.1 archive](IFM-Core-Financial-Principles-revision-1.1-archive.md), SHA-256 `c4acf8bef0e7f18ad6edb86283186b800c5ad472a9f47e882d68d483338c6fbc`; [exact revision 1.0 archive](IFM-Core-Financial-Principles-revision-1.0-archive.md), SHA-256 `dc9d0f2a051dff9c67fe514fc1e154027ced393cf619710419f5addce3e47892`. Allocation, buffers, reductions, schedules, commission and research-slippage rules are specified in [broker rules 1.4](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md), particularly section 9. Neither document changes historical accounting or activates a broker profile.

**Revision 1.5 decision:** Retain 15:45 ET normal-session flattening for IBKR and StoneX; keep StoneX at $15,000 internal allocation and a firm 15-contract cap. Select a 10% additional allocation buffer at entry/restoration and a 5% warning buffer, normal cost-aware proactive reductions and no loss-triggered day lock. A balance above $250,000 is an institutional-review checkpoint, not automatic authority to exceed 15. The StoneX 16:30 ET broker margin transition remains provisional; 16:00 flattening and uncapped scenarios remain historical research only. These are selected policy requirements for subsequent implementation, not a configuration change. The [qualified research receipt](D:/IFM/Backtesting/Research/stonex-cap15-buffer-no-lock-flatten-2024-26-v1/final-acceptance.json) proves only the declared offline model.

**Revision 1.4 addition:** Document the user's selected initial research assumption of one adverse tick on each executed side for both broker profiles. Explain its effect on cost-covered exits and the legacy marked-P&L drawdown convention; preserve original source, cost assumptions, outcomes and protected packages. This is not an instruction to change application fills, current configuration or retained accounting.

**Revision 1.3 addition:** FP-04 now names both brokers' published commission references, requires explicit all-in cost components and distinguishes estimates from confirmed expenses. Account-specific schedules remain unconfirmed; the original $1-per-side worked example and research baselines remain unchanged.

**Revision 1.2 review closure:** The five clarifications are addressed in FP-01 (fixed semantics versus current margin), FP-02/09 (equity, capacity and valid cached state), FP-06/09 (fee completion and corrections), FP-07/08 (failed asynchronous handoff), and section 7 (new-run fix versus retained-run reconciliation). These are requirements and focused qualification points, not new runtime capabilities.

## 1. Authority and how to use this document

The stable `FP-*` identifiers below are the financial requirements to cite in designs, specifications, implementation plans, code reviews and qualification evidence. One common set of principles must govern every execution mode. An application mode, dependency-injection container, test fixture, restart or programming language must not choose different financial semantics implicitly.

There are three distinct levels:

| Level | Meaning |
|---|---|
| Core principles | Invariants such as truthful fills, balanced journals, durable material operations and consistent accounting-policy identity. These apply across modes. |
| Explicit versioned policy | The approved accounting model, instrument terms, costs, margin, risk limits and allocation rules for a particular scope. Numerical parameters can differ by approved policy; their meaning cannot change silently. |
| External adapter | Supplies actual broker facts or explicitly classified simulated facts. An adapter cannot reinterpret those facts to make a test pass. |

This consolidation preserves the user's decisions on asynchronous financial processing, immutable snapshots, best-effort realtime strategy evaluation, no strategy replay, independent exits and portfolio-risk-manager recovery ownership. Requirements for explicit persisted policy identity and consistent binding are requirements for the proper solution, not assertions about fields already implemented.

Related documents remain relevant: [financial bridge design 2.9](ES-Daily-InMemory-Financial-Bridge-Design-v1.md), [snapshot implementation plan 2.9](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md), [Portfolio/Fund design](Portfolio-Fund-High-Level-Design-v0.1.md), and [ES entry/stop risk policy](ES-Daily-Entry-Stop-Risk-Policy-v0.1.md). Where old source defaults or earlier documents conflict with these principles, identify the conflict explicitly before implementation. Do not silently change existing financial history or reinterpret an old acceptance receipt.

## 2. Financial meaning and accounting model

### FP-01 — One explicit financial-model contract for each scope

Every admitted financial scope must have an explicit accounting-policy identity and version, tied to its book/account and applicable instruments. The contract must distinguish the accounting model from risk policy, margin requirements and execution-cost assumptions.

For the current controlled intraday ES emulator workload, the selected cash model is `IntradayEsVariationMargin.v1`. The framework also contains `LegacyPrincipal.v1`; its existence protects older/general principal-settlement behavior. It is not an acceptable implicit fallback for a new ES variation-margin scope.

All consumers of that scope must agree on the applicable contract: preparation, emulator cash simulation, financial accounting, financial caches, financial handoff, normal execution and reconciliation/recovery. Risk and capacity calculations must use compatible, explicitly versioned terms without treating their reservations as cash purchases.

Required behavior:

- Resolve and verify the contract once during financial initialization, before financial activation. Bind the same selected semantics in every dependency-injection container and process that participates in the scope.
- Make the contract identity explicit in durable financial scope/operation evidence so a successor can identify the original semantics without consulting a mode-dependent default.
- Refuse unknown, missing or conflicting policy identities before accepting new financial work. Do not discover a missing binding by submitting a trade.
- Pin each accepted material operation to its accounting semantics and original accepted risk/protection terms. A policy publication cannot silently reinterpret an outstanding order, position, fill or accounting intent.
- Recovery uses the original durable contract. If older evidence lacks an explicit policy identity, a controlled investigation must prove its original model from intact records; ambiguous evidence remains blocked. Trying a different model until reconciliation succeeds is not a general recovery policy.
- A migration requires a separately defined, auditable transition. Do not migrate an open or unresolved scope by changing configuration or re-registering a service.

**Fixed semantics do not freeze broker requirements.** Preserve the accounting-policy identity, original accepted terms and requirement observed at admission as history. Separately apply each authoritative broker margin/maintenance update and scheduled regime transition to the current exposure and cached financial view, even while a position remains open. IBKR's selected rule is 1× the currently applicable initial requirement; StoneX's internal allocation remains $15,000 per contract while actual broker requirements can change. A higher current requirement may reduce headroom or create a breach; it does not rewrite a fill or accounting intent. The financial/risk owner handles that condition under existing controls, and new risk stays blocked when requirements cannot be established. This adds no urgent-close or full crash-recovery algorithm.

The current intraday emulator model is not a specification for live IBKR account cash, overnight settlement, daily exchange variation margin or multi-asset accounting. Those require their own explicit, qualified adapters/policies under the same principles.

### FP-02 — Notional, margin, risk and cash are different quantities

For the selected intraday ES emulator model:

- Opening a futures position does not pay the full contract notional from cash.
- Notional remains exposure information. Margin and loss reserves constrain capacity under published rules; they do not become purchase-cost cash postings merely because an opening was approved.
- Actual commissions/fees affect the ledger when their confirmed evidence is received. The model recognizes closing variation from actual matched entry/exit fills and quantities.
- Unrealized marks are separate from realized P&L and spendable/settled cash. Do not convert a mark into cash without an explicit policy/event that permits that treatment.
- Reserve or consume capacity exactly as the approved model requires. Do not deduct the same margin/reserve twice through both a capacity hold and an assumed cash payment.

The user has selected prospective broker-specific allocation rules: **IBKR Canada: 1× the applicable initial margin; StoneX: fixed US$15,000 per ES contract**, as defined in the [broker rules](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md). These replace the earlier fixed $50,000 / 2× $25,000 planning rule for those future profiles only. They are not implemented by this document and do not reprice historical runs, change existing protected references or override actual broker requirements. Losses reduce equity and free headroom; margin is collateral, not an expense consumed at a fixed charge per point. Allocation is separate from permitted trade loss. Exact per-trade risk fractions and other limits must come from the approved published policy; do not reinstate an old 2% example or alter limits silently to force a trade.

For the bounded USD intraday model, define cash `C` after confirmed cash postings and fees, signed unrealized P&L `U` on the remaining open quantity, and eligible marked equity `E = C + U`. A realized close moves its matched P&L into `C` and removes that quantity from `U`; do not count both. This simple equation assumes the declared isolated cash-only scope, without unsettled transfers, FX or collateral haircuts; live account eligibility requires its qualified adapter.

The [broker rules, section 4.1](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md#41-capacity-arithmetic-and-cached-view-validity), define a single shared-collateral example: capital requirement `K = max(I, B_initial) + R_add + F_unposted + H_other`, and free entry capacity `E - K`. `I` is internal allocation for all admitted exposure/commitments, `B_initial` the applicable aggregate broker initial requirement, and the other terms are explicitly disjoint additional holds. Test the proposed post-admission totals; do not sum the same position's internal allocation and broker collateral, charge a fee already in `C` again, or reserve an existing position again for a close. Maintenance headroom is separately `E - B_maintenance` in that same eligible-equity scope. These are declared model equations, not a universal portfolio-margin formula. Section 9 of the broker rules now selects the additional buffer and reduction policy for the bounded prospective ES profiles; independent risk/admission controls still apply.

### FP-03 — Economic results come from confirmed financial facts

A signal, selection, risk approval, queued handoff, broker acknowledgement or requested close is not an executed position and creates no assumed fill P&L.

Record economic effects from actual execution/fill, fee, settlement and confirmed cash-movement facts under the selected model. An externally executed fill must be recorded even when it violates an expected price, quantity or risk limit; flag the breach and let the risk owner handle it. Do not discard a real fill because it would make the test or account look worse.

Predispatch intent, order-state and capacity records are different from executed economic postings. They must become durable when required to resolve broker ambiguity, but must not book a fictitious fill, realized P&L or completed position.

### FP-04 — Exact arithmetic, units, costs and P&L definitions

Use explicit currencies, signed quantities, qualified instrument multipliers and tick sizes. Use decimal/fixed-point financial arithmetic with defined rounding; binary floating-point market calculations must not silently determine ledger amounts.

For the currently selected ES terms, $50 per point and a 0.25-point tick imply $12.50 per tick. Bind those terms to the instrument/policy used by the operation; this example does not authorize hardcoded contract dates or unqualified instrument substitutions.

For a matched outright trade, gross realized P&L is signed quantity × multiplier × (exit fill − entry fill), with the approved matching/basis treatment for multiple fills. Net P&L also includes all applicable commissions, fees and other explicitly modeled costs. Slippage represented in fill prices must not be deducted again as a second expense. Separate gross/net, realized/unrealized, per-contract/portfolio and cash/return metrics in reports.

Breakeven must state whether costs are included and how tick rounding is applied. A modeled stop price does not guarantee its execution price or a nonnegative outcome through a gap.

#### Broker commissions and transaction costs

For USD ES, the published references checked 27 December 2026 are:

| Broker | Published broker-commission reference | Qualification boundary |
|---|---|---|
| IBKR Canada | US$0.85 per contract per executed side at the first tier; published USD tiered and fixed schedules differ by plan/volume. | Select the actual account's plan; add applicable external fees. The Canadian account's location does not make CME ES a CAD-denominated Canadian-market product. |
| StoneX | US$0.80 per contract per side on the public standard/mini schedule. | A public reference, not a confirmed Canadian corporate/institutional quote. Use the written account/platform/execution agreement when available. |

Sources: [IBKR Canada futures commissions](https://www.interactivebrokers.ca/en/pricing/commissions-futures.php), [StoneX trading pricing](https://www.stonex.com/en-us/trading/pricing-and-margins/) and [StoneX account pricing arrangements](https://www.stonex.com/en-us/futures/accounts/). The [broker rules, section 7](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md#7-commission-and-transaction-cost-rules), specify tier references, provenance and outstanding inputs. Published references are not configured defaults or guaranteed all-in prices.

Each cost profile must distinguish broker commission, exchange fees, clearing fees, regulatory fees, routing/execution charges, applicable taxes and any rebates/credits. Identify whether each charge is per contract per executed side, per order, per round turn, periodic or exceptional; include only charges actually applicable to that profile. A one-contract open and close normally contains two executed contract-sides, not one commission. An all-in execution/statement total must not have its included components added again. Do not assume US futures fixed broker pricing includes every external fee.

Transaction net P&L is gross matched-fill P&L minus the applicable opening and closing transaction charges, plus applicable credits. Periodic platform, data or connectivity expenses belong in separately reported operating costs unless a declared reporting policy allocates them to trades. Do not deduct slippage twice when it is already represented in fill prices. Conditional liquidation, cancellation, minimum-ticket or other charges are booked only under the applicable schedule and actual event, not silently charged on every trade.

At setup, pin the modeled cost schedule/version, currency, account/plan, effective date, volume basis and included/excluded components. For tiered studies, state starting monthly volume and apply the declared schedule as executions occur; do not grant a full month's lower rate retrospectively. If a required price/component is unknown, identify the profile as incomplete or use an explicitly selected modeled assumption; unknown is not zero and this document selects no new all-in default. Read estimates from RAM, reserve unposted costs once, and post confirmed broker/emulator cost facts asynchronously under FP-03/06. Genuine charges and later corrections remain recordable even if they differ from the estimate. No hot-path fee lookup, fee-driven strategy change or repricing of historical evidence is authorized.

#### Common research slippage and cost-sensitive exits

The initial broker-aware **research** profiles for both IBKR Canada and StoneX use **one adverse ES tick per executed contract-side**. At 0.25 points per tick and $50 per point this is $12.50 per side, or $25 per completed one-contract round turn. Quantity scales by executed contracts, not orders or ITI count. This is an explicit simulation assumption, not a broker charge, a measured execution result or a worst-case bound. Lower collateral or commission does not imply lower slippage.

For baseline-compatible research, retain observed trade-price proxies and use `SeparateCost`: net equals observed-price gross P&L less applicable transaction fees and the separate modeled slippage, each once. The legacy prepared convention is $2.25 per side before 1 July 2026 and $2.24 from that date, plus $25 round-trip slippage, giving $29.50/$29.48 total. Those historical values are frozen assumptions, not refreshed broker quotes. Prospective broker fee profiles must be separate versions; neither the original baseline nor the $1-per-side/zero-slippage financial worked example is repriced by this decision.

If a separately selected profile embeds adverse slippage in simulated fills (`InFillPrice`), buy prices increase and sell prices decrease by its declared amount; report modeled slippage for attribution but do not deduct it again. Actual accepted broker/emulator fill prices already carry their execution economics: do not append the $25 research deduction to them or post a fabricated slippage commission into the financial ledger. Any additional execution allowance requires an explicitly distinct, non-overlapping model.

Cost-sensitive strategy/protection inputs must identify their price basis, selected cost-profile version and the cost estimate used when their terms are locked. In legacy separate-cost Morning Bull research, the cost-covered long floor is observed entry plus `0.25 × ceil(total modeled round-trip cost per contract / 12.50)`. The original $29.50/$29.48 gives a three-tick, 0.75-point floor; this is a tick-rounded modeled-cost floor, not guaranteed net breakeven after actual slippage/gaps. It constrains the existing post-extension stop without replacing its locked entry-threshold width, exponential tightening or activation rule. Its executable details are documented in [broker rules section 8](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md#8-research-slippage-and-cost-sensitive-exits).

Morning Bear's legacy DD1750 research measures open marked P&L after half the full modeled round-trip cost, with its peak initialized at zero; it tests the $1,750 peak-to-mark drawdown on each observed raw price. That half-cost includes modeled slippage and is not a confirmed fee posting. Costs can therefore affect the drawdown trigger as well as final net P&L, especially before a positive peak. They do not change DD1750 into a fixed loss from entry. Preserve this convention in baseline comparisons; any alternative treatment of actual opening costs versus estimated closing costs must be separately specified, approved and versioned.

When a prospective cost-profile change can affect an exit, rerun the affected price paths, exits and chronological shared capacity before comparing portfolio results. Do not merely subtract a new fee total from the old trades and call it a strategy rerun. Preserve ITI signals, entry rules, locked thresholds, strategy stop rules and source ordering. Do not asynchronously rewrite an accepted protection instruction on a late commission callback; record actual charges and discrepancies normally, and use only existing explicit amendment/risk authority for any required action. No new strategy, broker execution model or crash-recovery behavior is implemented by these requirements.

## 3. Authority, integrity and durability

### FP-05 — Broker facts and financial records have distinct authority

The broker is authoritative for its actual orders, executions, working orders and net positions. IFM's committed events and financial ledger are authoritative for IFM's accepted intentions, postings, reservations and recorded history. Neither side can be overwritten by a convenient cached view when they disagree.

Read models, UI rows, strategy snapshots and caches are derived views. Broker flatness alone does not prove that fees, accounting, working orders and financial ownership have reconciled. A balanced ledger alone does not prove broker flatness. Reconciliation must establish both and explain differences.

For emulator qualification, the durable emulator checkpoint and original operation/fill receipts are broker evidence. A fixture's expected P&L is an independent oracle, not evidence that a fill actually occurred.

### FP-06 — Immutable, balanced, attributable financial history

Financial events and original accepted intents must remain attributable and immutable. Each posting must identify its book, portfolio/fund, currency, source operation/execution, applicable model and relevant policy/version references.

Debits and credits balance within the applicable book/currency. Reconcile cash, position/basis, fees, P&L, reservations and working commitments, not only the final headline P&L. Preserve value date, execution time and recording time as distinct facts.

Corrections use the normal auditable reversal/adjustment or migration mechanisms with original links and reasons. Do not delete a posting, replace its hash, rewrite an original command or inject balancing money to make a comparison pass.

**Fee completion and later corrections:** Each financial scope must name its fee-completion rule and evidence source at initialization. For the controlled emulator, this is the declared model's confirmed final fee facts for every execution; for a broker adapter it must be a qualified execution/fee coverage or finality rule. A timeout, flat position, estimated fee, or quiet callback stream alone is not evidence of completion. Missing or ambiguous required fee coverage remains reconciliation pending and cannot silently release the associated financial block. No new generic accrual or timeout-based release policy is introduced here.

A legitimate late fee or correction is a new attributable fact with its own identity/revision linked to the original execution, fee and any superseded fee revision. Post only the approved incremental adjustment or linked reversal/replacement through the existing accounting path. Repeating the same revision has no additional effect; conflicting content under that revision is rejected. Update cash, net P&L, reconciliation status and the financial cache asynchronously. If it arrives after a previously evidenced closure, retain both the original closure evidence and the subsequent correction; do not rewrite the old snapshot, repost the entire trade, reopen its broker position, or release a newer trade's reservation. Record any new deficit and apply existing risk/admission controls. Broader broker fee-finality and accrual designs remain outside the current emulator fix.

### FP-07 — Durable material handoff; idempotent financial effects

The asynchronous financial owner must durably record the accepted operation identity and required intent before broker interaction can become ambiguous. The strategy thread does not wait for that I/O.

An intent, order, execution and fee must have stable identities across duplicates, timeouts and recovery. Repeating an already-committed financial operation must return/verify the original result without posting again, allocating another trade or creating a replacement order merely because a reply was lost.

Rebuilding a financial read model or reconciling committed financial events idempotently is permitted. It is different from replaying historical strategy signals to create a new entry opportunity.

Validate immutable evidence before reuse. The same identity with conflicting economics is an error; a different accounting model is not a retry mechanism. Late/out-of-order fills and fee updates remain financial-owner work with explicit identities/revisions, not reasons to overwrite an old snapshot or silently discard facts.

**Asynchronous handoff failure contract:** Reuse [bridge 2.9's bounded handoff and material durability contract](ES-Daily-InMemory-Financial-Bridge-Design-v1.md), especially its per-wave ownership contract and sections 4–5. No second queue or order protocol is introduced.

| Boundary/result | Required ownership and truthful state |
|---|---|
| Queue/owner refuses before acceptance | Return an explicit handoff rejection/error, not Pending or Submitted. No dispatch is permitted. Any provisional slot is released only for that proposal by an atomic, identity-checked non-acceptance transition; do not clear another operation's block. |
| Owner accepts responsibility | Atomically acquire the pending-opening slot before dispatch can race with another wave; return Pending. This local acceptance is not yet a durable-transfer receipt, broker acknowledgement or fill. The owner continues off the strategy thread. |
| Required intent/evidence persistence fails before dispatch | Do not dispatch. If the existing protocol conclusively establishes non-dispatch and resolves any uncertain append, record the terminal failure and release only this operation's reservation through the normal owner. If commit or dispatch status cannot be established, retain ownership/blocking and report Unknown/Recovery Pending. A thrown task or timeout is not proof of non-dispatch. |
| Dispatch may have happened, reply is lost, or acceptance is uncertain | Retain the original identity and pending/unknown obligation; use existing financial reconciliation/idempotency. Do not release, invent rejection, retry with a new order identity or replay the strategy. |

Ordinary audit failure cannot take responsibility away from the financial owner. Queue capacity/backpressure must not stop an already accepted position's independent exit processing. These normal failure transitions do not claim recovery from process loss before durable acceptance; that remains within the deferred full crash-recovery design.

### FP-08 — Broker netting and one-position admission

Enforce the configured account/portfolio/fund admission scope through one authoritative serialized financial owner. The current ES workload permits one position and must not create independent overlapping Morning/Afternoon or Bull/Bear position permissions merely because different strategies or ITI waves initiated them.

Atomically reserve the pending-opening slot before an accepted handoff can dispatch. Both Pending and Open block another conflicting opening. A stale Flat snapshot cannot bypass that reservation or the single actor's current admission check.

Respect the broker's signed net-position and order semantics. An opposite-side order may reduce, close or reverse an existing position; it must not be mislabeled a new independent strategy position. Aggregate exposure across strategies and relevant shared accounts. Contract rollover does not erase exposure in the previous contract.

Position-size, account-netting and overlap changes need explicit policy/design and tests. The single-contract qualification fixtures are not permission to ignore a real unexpected quantity.

### FP-09 — State labels and release must be truthful

| State/fact | Financial meaning |
|---|---|
| RiskApproved | Strategy/risk decision only; not broker acceptance or execution. |
| Pending opening | Financial owner accepted responsibility; order dispatch/outcome is not finally resolved. Keep conflicting openings blocked. |
| Submitted/acknowledged | The evidenced submission/acknowledgement occurred; do not imply Filled. |
| Open | Confirmed executed exposure exists. Continue independent protection and financial outcome processing. |
| Closing/adjustment pending | A risk-reducing operation is unresolved. An accepted close is not a flat position. |
| Broker flat, reconciliation pending | Actual exposure is zero but financial/fee/order/ownership work remains. Do not advertise completed financial closure. |
| Confirmed reconciled closure | Broker coverage, required accounting/fees, conflicting orders and normal capacity/ownership release are confirmed. |
| Unknown / Recovery Pending | Evidence or authority is incomplete. Block new entries; preserve financial ownership and risk-reducing processing. |

A task finishing, queue slot becoming free, timeout, cancellation request, UI Stop, audit completion or cache expiry cannot release financial obligations. An actual fill takes precedence over a presumed unfilled cancellation. Only confirmed normal non-dispatch, reconciled unfilled cancellation or reconciled closure releases the corresponding block, without releasing another operation's reservation.

Publish cached financial state with its scope, generation and monotonically ordered financial revision. Duplicate/stale callbacks cannot clear a newer pending/open operation. Unavailable or discontinuous state blocks new entry admission until its financial owner restores a valid view; it does not justify a database reload on every strategy snapshot.

Cache validity also requires the correct account/policy/regime, covered position/order/fee state, mark provenance and effective/as-of times, and no known source gap or expired configured validity window. Financial initialization must identify the applicable freshness rule and clock: event/virtual time for a declared replay, authoritative live time for live operation. This revision invents no universal timeout. A cached value does not become valid simply because its revision is monotonic. The financial owner updates validity and headroom asynchronously; the strategy reads the captured status in RAM, while serialized admission checks the owner's current view. Invalid/stale data blocks new entries, never recording real fills or the continuing responsibility for exits.

## 4. Realtime operation and ownership

### FP-10 — Keep strategy evaluation in memory

Each ITI or admitted strategy-price event gets an immutable snapshot and explicit pipeline decisions. Capture cached, revisioned financial state once for that evaluation. The snapshot records the state observed before evaluation; a same-wave accepted handoff can separately return Pending without mutating its captured Flat input.

The strategy hot path must not perform SQL, broker I/O, serialization, snapshot hashing, a global audit drain or a financial-cache reload per signal/tick. Checks that establish configuration/policy identity belong at initialization or explicit policy change. Per-order/per-fill validation remains at its owning financial boundary.

Use bounded asynchronous owners for audit and financial handoff. Financial outcomes update durable records and the financial cache independently of the next ITI. Ordinary strategy audit is best effort and must report recording failure separately; it cannot authorize a trade or delay financial protection. Encoding and required durable financial writes belong off the strategy thread.

### FP-11 — Entries are best effort; financial obligations and exits are not ephemeral signals

Missed realtime entry opportunities may be skipped. Do not replay stale ITIs or historical strategy entry decisions to create trades later.

Once a material handoff/order/exposure exists, retain the obligation and process its actual outcomes. Open-position protection and required closes must continue independently of ITI availability, entry windows, the strategy workflow and ordinary audit/UI health. A risk-reducing close must not be rejected merely because a new opening is ineligible.

Market prices, ITIs and ordinary observations do not need durable per-tick SQL merely to support strategy execution. Retain necessary bounded in-memory data and persist material financial decisions/intents/outcomes at their owning boundary. If required protection or broker access is unavailable, expose the uncertainty, block new risk and retain/escalate the obligation; do not claim a guaranteed exit that did not occur.

### FP-12 — Portfolio risk owns restart reconciliation; full design remains deferred

After a failure/restart requiring recovery, entry execution stays Recovery Pending until the designated portfolio risk manager reconciles actual broker positions, orders, fills and IFM financial records and grants clearance. A pending order can represent potential exposure even when the current net quantity is zero.

That owner must assess valid exposure and risk tolerance and arrange any required urgent close through the normal durable financial path, adopting an existing close before considering another. The strategy must not reconstruct a missed entry or clear recovery by reading a saved wave/UI flag.

Full crash detection, startup markers, reconstruction policy, urgent-close algorithm, broker-held protection and clearance/escalation procedures remain a separate design after the current implementation is completed and approved. This document neither implements them nor makes them prerequisites to every isolated financial lifecycle test. Narrow retained pending-close/already-filled-close proofs must state their exact scope and cannot claim full crash recovery.

### FP-13 — Risk, capital and cash authority stay separate from strategy intent

Portfolio owns capital and aggregate financial risk; the Fund supplies its mandate and permitted allocation. The single financial actor remains final serialized admission authority. Strategy selection and order composition cannot mint capital, alter limits or spend a provisional cache balance as if capacity were reserved.

Margin, planned loss, stress exposure, drawdown, contract count, working commitments and protected reserves are distinct controls. Stops are strategy/protection instructions, not substitutes for these limits or guarantees of maximum realized loss. Always record a worse actual fill and let the risk owner respond.

Use versioned approved parameters and explain a genuine No Trade. Do not disable a check, increase capital, tighten a claimed loss or change costs solely to manufacture a happy-test result. A configuration/data failure is an error to correct, not an explained valid market No Trade.

#### Selected ES capital-buffer and reduction policy

The [broker rules, section 9](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md#9-selected-capped-policy-buffers-reductions-and-session-flattening) are the detailed numerical contract. StoneX retains $15,000 internal allocation per ES contract with at most 15 concurrent contracts, including pending-opening commitments; it does not use discounted broker margin to size larger exposure. IBKR retains 1× applicable initial allocation, without adding a StoneX-style 15-contract permission or a 2× multiplier. Each profile adds a target buffer of 10% of its per-contract allocation, with a 5% warning buffer, both rounded upward to cents. These buffers are additional reserves, not expenses, new strategy stop distances, daily-loss limits or guarantees against broker liquidation.

The financial/risk owner evaluates current cached equity and requirements independently of the strategy signal path. A warning latches one risk-reducing request. Close enough whole contracts to restore target reserve after execution costs, retaining no more than planned if prices rebound and reducing further if prices worsen. Actual fills, not the request, change exposure and realize matched P&L. Keep the remaining position's original entry basis, locked strategy threshold, extreme and stop state; do not restart its protection or add contracts during that position. The partial close retains the single-position owner and cannot admit another strategy while exposure or unresolved financial obligations remain. Ordinary audit and financial updates stay asynchronous; no per-tick SQL/serialization or strategy replay is introduced.

There is no policy-driven rest-of-day lock after a Morning Bear DD1750 exit, another normal strategy loss, a preventive full close or a modeled broker close. That does not erase real broker/account restrictions, unresolved outcomes, missing qualified risk data or Recovery Pending. Later independent opportunities can enter only when the normal funding, authority, single-position and financial-completion checks permit. A Morning Bear-only day lock is not silently retained. Emergency broker/risk exits stay active; zero broker liquidations is a research qualification result and goal, not a live guarantee.

Both profiles retain normal-session **15:45 America/New_York flat-by deadlines**, independent of ITI arrival. Known early research sessions retain 12:45 ET, with a qualified broker/session calendar required for live use. From the close-order release onward, new entries are ineligible for that session; this scheduled window closure is distinct from a loss-triggered day lock. A planned full close adopts/supersedes a pending reduction without duplicate quantity. A close request is not proof of flatness: use confirmed fills/fees and existing financial-completion rules, retain/escalate any incomplete exit and do not fabricate a timely fill. The research uses a one-second release lead; live lead/latency and partial-fill handling need their own qualification. The StoneX 16:00 comparison is archived, not selected.

## 5. Backtesting, evidence and change control

### FP-14 — Same financial code and semantics; explicit simulation assumptions

Application backtesting must reuse the selected normal C# workflow, risk, submission, single actor, emulator and accounting path. Preparation supplies explicit data/adapters; it cannot insert successful decisions, invented broker fills, fake balanced journals or a different financial model to satisfy an oracle. Rust must preserve these principles and qualified economic semantics, not silently replace them while optimizing execution.

Fresh test trading state and account identity must not reuse a prior run's positions, orders, ledger outcomes or authority. Prepared history and immutable configuration/reference inputs may be reused explicitly. Record code/package identity, policy identities, input provenance, instrument terms, costs and actual evidence for each qualification.

Classify synthetic, modeled, historical and live evidence truthfully. Preserve original timestamps/receipts; any availability model or transformation must be explicit. A synthetic lifecycle proof is not a live as-of feed/reference qualification or research-parity result.

Research may use a declared mathematical model without running the complete financial application. State capital/capacity, costs, fill assumptions and P&L definitions, and preserve the legacy baseline. Research agreement does not by itself prove broker submission, durability, reconciliation or application lifecycle correctness. Comparisons require like-for-like data, rules and cost/capital assumptions.

### FP-15 — Verify intermediate states and durability, not only final profit

For the applicable policy, qualification must establish:

1. Explicit policy agreement across all participating containers/processes; unknown/mismatched bindings fail before activation.
2. Correct opening cash, fees, basis/exposure and reserved capacity while the position is still open.
3. Pending/open overlap blocking, including a morning position remaining open into an afternoon window and broker netting.
4. Actual original order identities, acknowledged/fill/cancel outcomes, late/duplicate/out-of-order updates and fees; no duplicate posting/order on repeat.
5. Actual closing cash/P&L, balanced journals, correct matching/basis, broker/ledger reconciliation and confirmed capacity/ownership release.
6. Strict rejection of conflicting evidence and truthful retention/entry blocking when an outcome is unresolved.
7. The claimed narrow pending-close/already-filled-close reconciliation, with no strategy replay and no claim beyond the exercised failure point.
8. Hot-path independence: financial/audit work does not introduce per-tick SQL, serialization or waits for strategy evaluation.
9. For the selected broker policy, only the missing focused coverage: cap/commitment aggregation, buffer/fee boundaries, pending reduction and native-close coalescing, unchanged remaining protection/basis, correct split-fill P&L and costs, no unapproved day lock, funded later-wave eligibility and truthful session-close timing. Reuse the offline receipt as research evidence only; application durability and broker-account behavior need separate qualification.

Use focused regressions for changed behavior and reuse applicable pinned evidence. Do not turn these principles into repeated full preparation, a new production recovery framework, or hundreds of validations per market tick. A successful final P&L cannot compensate for incorrect intermediate cash, an unbalanced/duplicated posting or a mismatched model.

### FP-16 — Financial-impact review for every relevant change

Changes to code, configuration, dependency injection, serialization/identity, schemas, source mappings, costs, matching, netting, policy versions, migration or recovery must identify affected `FP-*` requirements before implementation.

Use this short record in the design/PR/evidence:

| Required item | What to record |
|---|---|
| Financial effect | Which cash/P&L, fee, position, capacity, authority or outcome could change, and why. |
| Model and scope | Original/new explicit accounting and risk identities; book/account/instrument/currency; applicable modes. |
| Ownership | Which existing owner performs admission, durable recording, broker work, accounting and reconciliation. |
| Existing obligations | How pending/open/unaccounted operations and old evidence retain their original meaning; whether migration is needed. |
| Expected results | At least relevant opening/intermediate/closing amounts and states, not only total P&L. |
| Verification | Focused test cases and actual artifacts/package identity; record failures and limits of the claim. |

An unintended mismatch blocks new financial activation and qualification. Do not work around it by changing expected P&L, clearing state, weakening identity checks or relabeling failed evidence. An intentional policy/economic change must be explicitly reviewed with its baseline impact; a documentation update alone cannot approve a migration or trading activation.

## 6. Worked ES example — economic acceptance oracle

This preserves the original controlled intraday ES example and its historical allocation assumption: initial cash $100,000, one long contract, multiplier $50/point, $1 commission per side, no slippage, configured $50,000 contract capacity requirement, no unrelated cash movements. It illustrates `IntradayEsVariationMargin.v1`, not live/overnight settlement. Its $50,000 capacity assumption is not the new broker-specific allocation rule; the illustrated fill economics remain unchanged.

| Event | Cash / result | Separate position/capacity meaning |
|---|---|---|
| Entry intent accepted | No assumed executed P&L or notional cash purchase | Pending slot and required capacity reserved. |
| Actual opening fill at 6002.25, $1 fee confirmed | Cash $99,999 | Long one; $300,112.50 notional exposure, not a cash purchase. Required margin/capacity remains independently constrained. |
| Mark reaches 6032.25 | $1,500 gross unrealized gain; no additional realized cash merely from the mark | Position remains open and protected. |
| Close accepted at 6027.25 | No assumed fill/flatness | Closing remains pending until execution. |
| Actual matched close at 6027.25, $1 closing fee | Gross gain $1,250; total fees $2; net gain $1,248; closing cash $101,248 | Confirm broker flatness and required normal reconciliation/release. |
| Alternative actual close at 5982.25 | Gross loss $1,000; total fees $2; net loss $1,002; closing cash $98,998 | Same durability, matching, balance and release requirements as a winner. |

The profit and alternative loss are separate scenarios. A trailing-stop level does not substitute for the actual fill. Additional costs, settlement events or capital movements require their explicit model and reconciliation.

## 7. Current incident and constraints on its correction

The [preserved accounting mismatch evidence](D:/IFM/Backtesting/B3-Control/financial-lifecycle-d26a091a7bf342b7bdd6e13d2ff2a3b3/ram-cases/pending-close-1e63d3eb3a18497ca4dfcbc0b197d175/accounting-policy-mismatch-readback-v1.json) records an isolated controlled run, not a live IFM account:

- Its broker scenario used configured `IntradayEsVariationMargin.v1`.
- The original RAM host omitted the financial cash-policy binding and inherited normal `LegacyPrincipal.v1` defaults. The two dependency-injection containers were not made consistent with the selected workload policy.
- Original accounting posted a $300,112.50 principal entry plus $1 fee: ledger cash became −$200,113.50 with a corresponding asset, while the variation-model broker did not pay that notional.
- The existing close subsequently filled at 6027.25. Broker cash became $101,248 and exposure was flat, but financial reconciliation/ownership release remained incomplete.
- Recovery used the configured variation policy, generated a different accounting-evidence hash and correctly rejected it against the immutable original intent. Original submission identities and fill observations had not changed.

This was a composition defect, not an approved strategy/economic change. It violates FP-01/02 and demonstrates why FP-15 requires intermediate cash checks: legacy principal entry/exit postings can return the same final round-trip P&L while producing the wrong intermediate cash model.

The proper solution must establish one explicit authoritative policy contract, bind and verify it before financial activation, preserve its identity for outstanding work, and prove normal/recovery consistency. A matching pair of runtime bindings is necessary but does not alone prove durable policy provenance, all recovery paths or deployment readiness.

### 7.1 Two separate accounting-fix tracks

| Track | Required scope and completion evidence |
|---|---|
| New isolated scopes | Bind `IntradayEsVariationMargin.v1` explicitly in every participating host/container before activation; preserve its durable identity; reject missing/conflicting identities. Prove the opening cash of $99,999 and closing cash of $101,248 for the unchanged section 6 profit example, with correct intermediate exposure, balanced journals, fees and no duplicate effects on reload. Keep the original qualification fixture's capacity policy; broker allocation-profile implementation is separate. |
| Existing retained mismatched scope | Preserve original intent/command hashes, principal postings and actual broker fills. Before any execution, prepare a bounded procedure that cites evidence for the original accounting semantics, the exact pending accounting/reconciliation operations, their original identities, expected balancing entries and final balances, and the existing owner/path that can complete them. Prove that no order resubmission or strategy replay is needed for an already-filled close. Validate the old principal accounting path can reconcile that actual close without changing original evidence; a new-run variation binding is not permission to reinterpret this scope. |

The retained procedure must independently establish broker flatness/order coverage, fee completion, zero remaining position/basis after the genuine close, balanced accounting, matching final cash and confirmed ownership/capacity release. The observed $101,248 broker cash is a comparison target supported by receipts, not permission to inject an adjustment to reach it. If original semantics cannot be proven or the existing path cannot safely complete them, retain the scope and require a separately reviewed correction/remediation decision. No such procedure is executed or certified by this document.

Qualify the tracks separately: success on a fresh run does not clear the retained scope, and a reconciled historical principal run does not qualify variation-model initialization. Add only focused missing checks for policy mismatch, intermediate cash, duplicate/reload, fee correction, capacity validity and the handoff failure boundaries above. Reuse applicable pinned evidence; do not add broker onboarding, new margin-profile activation or the full crash-recovery design as prerequisites to this narrow accounting binding fix. Conversely, no unresolved scope may be declared Normal merely to permit another test.

The retained old run must preserve its existing commands, hashes and events. Any cleanup must prove its original accounting semantics and use the existing audited financial path to reconcile the actual close. It must not retroactively relabel principal postings as variation, rewrite them, add balancing capital, replay a strategy or open a replacement trade. If that original model cannot be established safely, retain the scope for an explicit remediation decision.

Candidate fixes and regression sources prepared before this document remain unqualified. There is no new recovery pass or activation permission from this document. At this documentation checkpoint, scoped current-package recovery proofs remain **0/2**, and the broader integration plan remains **1/8 qualified (12.5%)**.

## 8. Boundaries still requiring separate design

- Full portfolio risk manager startup/crash recovery, markers, clearance authority, urgent-close procedure and broker-unavailability escalation (FP-12).
- Live IBKR and overnight/daily settlement accounting; multi-asset policy contracts and transfers/currency treatment beyond this ES intraday proof.
- Any intentional accounting-model migration, reversal/correction plan for a mismatched historical book, or unsupported partial/excess fill handling beyond already-qualified normal components.
- Application/deployment qualification and runtime binding of the selected broker rules section 9 numerical policy, plus any additional account-specific limits. The documented capped research policy does not establish deployed authority or actual broker terms.
- Future StoneX IOC order-book multi-clip execution: size and add contracts against internal available margin, reserve margin for pending clips, and reduce exposure during drawdowns against the same margin budget. See the [future execution TODO](StoneX-IOC-OrderBook-Margin-Budget-Slicer-Future-TODO.md). This is deferred work; the current candidate uses captured ask/bid limit orders with a two-second expiry, and research execution assumptions remain unchanged.

These are explicit limits, not permission to guess values, disable exits or declare an unresolved account Normal. Review this document before implementing the proper policy-binding and retained-run reconciliation solution.
