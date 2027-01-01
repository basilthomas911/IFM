# IFM core financial principles

**Revision:** 1.1 — broker-specific contract allocation rules, 27 December 2026.  
**Status:** Draft for user review. Requirements in this document are not claims that the current implementation satisfies them.  
**Purpose:** The common reference for any change that can affect cash, P&L, fees, positions, financial authority, margin, risk capacity, order outcomes or reconciliation. Applies to C#, the planned Rust implementation, Development, application backtesting and their financial/broker adapters. Research has the additional limitations in FP-14.  
**Change boundary:** This revision changes documentation only. It authorizes no implementation, accounting migration, financial execution, deployment or recovery clearance. Development and financial execution remain stopped; the already-running retained recovery owner and its records remain preserved. DR1, SB1, V33, original V8 and research baselines remain unchanged.

**Previous revision:** [Exact revision 1.0 archive](IFM-Core-Financial-Principles-revision-1.0-archive.md), SHA-256 `dc9d0f2a051dff9c67fe514fc1e154027ced393cf619710419f5addce3e47892`. The prospective broker allocation decision is specified in [broker contract-capital and paper-trading rules 1.0](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md). It does not change historical accounting or activate a broker profile.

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
- Pin each accepted material operation to the applicable version. A policy publication cannot silently change an outstanding order, position, fill or accounting intent.
- Recovery uses the original durable contract. If older evidence lacks an explicit policy identity, a controlled investigation must prove its original model from intact records; ambiguous evidence remains blocked. Trying a different model until reconciliation succeeds is not a general recovery policy.
- A migration requires a separately defined, auditable transition. Do not migrate an open or unresolved scope by changing configuration or re-registering a service.

The current intraday emulator model is not a specification for live IBKR account cash, overnight settlement, daily exchange variation margin or multi-asset accounting. Those require their own explicit, qualified adapters/policies under the same principles.

### FP-02 — Notional, margin, risk and cash are different quantities

For the selected intraday ES emulator model:

- Opening a futures position does not pay the full contract notional from cash.
- Notional remains exposure information. Margin and loss reserves constrain capacity under published rules; they do not become purchase-cost cash postings merely because an opening was approved.
- Actual commissions/fees affect the ledger when their confirmed evidence is received. The model recognizes closing variation from actual matched entry/exit fills and quantities.
- Unrealized marks are separate from realized P&L and spendable/settled cash. Do not convert a mark into cash without an explicit policy/event that permits that treatment.
- Reserve or consume capacity exactly as the approved model requires. Do not deduct the same margin/reserve twice through both a capacity hold and an assumed cash payment.

The user has selected prospective broker-specific allocation rules: **IBKR Canada: 1× the applicable initial margin; StoneX: fixed US$15,000 per ES contract**, as defined in the [broker rules](IFM-Broker-Contract-Capital-and-Paper-Trading-Rules-v1.md). These replace the earlier fixed $50,000 / 2× $25,000 planning rule for those future profiles only. They are not implemented by this document and do not reprice historical runs, change existing protected references or override actual broker requirements. Losses reduce equity and free headroom; margin is collateral, not an expense consumed at a fixed charge per point. Allocation is separate from permitted trade loss. Exact per-trade risk fractions and other limits must come from the approved published policy; do not reinstate an old 2% example or alter limits silently to force a trade.

### FP-03 — Economic results come from confirmed financial facts

A signal, selection, risk approval, queued handoff, broker acknowledgement or requested close is not an executed position and creates no assumed fill P&L.

Record economic effects from actual execution/fill, fee, settlement and confirmed cash-movement facts under the selected model. An externally executed fill must be recorded even when it violates an expected price, quantity or risk limit; flag the breach and let the risk owner handle it. Do not discard a real fill because it would make the test or account look worse.

Predispatch intent, order-state and capacity records are different from executed economic postings. They must become durable when required to resolve broker ambiguity, but must not book a fictitious fill, realized P&L or completed position.

### FP-04 — Exact arithmetic, units, costs and P&L definitions

Use explicit currencies, signed quantities, qualified instrument multipliers and tick sizes. Use decimal/fixed-point financial arithmetic with defined rounding; binary floating-point market calculations must not silently determine ledger amounts.

For the currently selected ES terms, $50 per point and a 0.25-point tick imply $12.50 per tick. Bind those terms to the instrument/policy used by the operation; this example does not authorize hardcoded contract dates or unqualified instrument substitutions.

For a matched outright trade, gross realized P&L is signed quantity × multiplier × (exit fill − entry fill), with the approved matching/basis treatment for multiple fills. Net P&L also includes all applicable commissions, fees and other explicitly modeled costs. Slippage represented in fill prices must not be deducted again as a second expense. Separate gross/net, realized/unrealized, per-contract/portfolio and cash/return metrics in reports.

Breakeven must state whether costs are included and how tick rounding is applied. A modeled stop price does not guarantee its execution price or a nonnegative outcome through a gap.

## 3. Authority, integrity and durability

### FP-05 — Broker facts and financial records have distinct authority

The broker is authoritative for its actual orders, executions, working orders and net positions. IFM's committed events and financial ledger are authoritative for IFM's accepted intentions, postings, reservations and recorded history. Neither side can be overwritten by a convenient cached view when they disagree.

Read models, UI rows, strategy snapshots and caches are derived views. Broker flatness alone does not prove that fees, accounting, working orders and financial ownership have reconciled. A balanced ledger alone does not prove broker flatness. Reconciliation must establish both and explain differences.

For emulator qualification, the durable emulator checkpoint and original operation/fill receipts are broker evidence. A fixture's expected P&L is an independent oracle, not evidence that a fill actually occurred.

### FP-06 — Immutable, balanced, attributable financial history

Financial events and original accepted intents must remain attributable and immutable. Each posting must identify its book, portfolio/fund, currency, source operation/execution, applicable model and relevant policy/version references.

Debits and credits balance within the applicable book/currency. Reconcile cash, position/basis, fees, P&L, reservations and working commitments, not only the final headline P&L. Preserve value date, execution time and recording time as distinct facts.

Corrections use the normal auditable reversal/adjustment or migration mechanisms with original links and reasons. Do not delete a posting, replace its hash, rewrite an original command or inject balancing money to make a comparison pass.

### FP-07 — Durable material handoff; idempotent financial effects

The asynchronous financial owner must durably record the accepted operation identity and required intent before broker interaction can become ambiguous. The strategy thread does not wait for that I/O.

An intent, order, execution and fee must have stable identities across duplicates, timeouts and recovery. Repeating an already-committed financial operation must return/verify the original result without posting again, allocating another trade or creating a replacement order merely because a reply was lost.

Rebuilding a financial read model or reconciling committed financial events idempotently is permitted. It is different from replaying historical strategy signals to create a new entry opportunity.

Validate immutable evidence before reuse. The same identity with conflicting economics is an error; a different accounting model is not a retry mechanism. Late/out-of-order fills and fee updates remain financial-owner work with explicit identities/revisions, not reasons to overwrite an old snapshot or silently discard facts.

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

The retained old run must preserve its existing commands, hashes and events. Any cleanup must prove its original accounting semantics and use the existing audited financial path to reconcile the actual close. It must not retroactively relabel principal postings as variation, rewrite them, add balancing capital, replay a strategy or open a replacement trade. If that original model cannot be established safely, retain the scope for an explicit remediation decision.

Candidate fixes and regression sources prepared before this document remain unqualified. There is no new recovery pass or activation permission from this document. At this documentation checkpoint, scoped current-package recovery proofs remain **0/2**, and the broader integration plan remains **1/8 qualified (12.5%)**.

## 8. Boundaries still requiring separate design

- Full portfolio risk manager startup/crash recovery, markers, clearance authority, urgent-close procedure and broker-unavailability escalation (FP-12).
- Live IBKR and overnight/daily settlement accounting; multi-asset policy contracts and transfers/currency treatment beyond this ES intraday proof.
- Any intentional accounting-model migration, reversal/correction plan for a mismatched historical book, or unsupported partial/excess fill handling beyond already-qualified normal components.
- Exact approved current risk-policy numerical versions where the deployed reference has not yet been captured/qualified. Broker-specific contract-allocation rules do not fill those gaps.

These are explicit limits, not permission to guess values, disable exits or declare an unresolved account Normal. Review this document before implementing the proper policy-binding and retained-run reconciliation solution.
