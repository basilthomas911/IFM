# ES Daily in-memory source and financial bridge — design

**Selected resident backtesting scope (2026-12-28):** [Resident design revision 1.1](Backtesting-Resident-Financial-Runtime-and-Run-Contexts-Design-v1.md) adopts the user's **minimal C# private financial snapshots with resident 37 actors**. Reuse one container, actual executor/worker, broker/observation services, NATS group and connection owners. A fresh private database copy is permitted for financial data isolation; it is not actor/application/configuration initialization. Startup definitions/funding/prepared history are reused, and per-Run grant/financial transitions remain normally durable. Do not reset actors, recreate DI or reconfigure NATS per Run. Shared-ledger migration and zero database copies are not current acceptance requirements. Original callbacks retain their Run/database; independent exits and deferred full crash recovery remain unchanged. **2/5 tasks accepted (40%); actual Host wiring and financial profit/repeat are not yet qualified.** Preserve DR1/SB1/V33/V8 and keep Development stopped.

**Revision:** 2.9 — distinguish captured wave input from handoff outcome; define confirmed release of position blocking; full crash recovery deferred.

**Financial principles reference:** [IFM core financial principles 1.4](IFM-Core-Financial-Principles-v1.md) consolidates the financial invariants and the accounting-policy incident for review before the proper solution. This reference adds no implementation or qualification claim.

**Authority:** Documentation update requested by the user; governs the proposed bridge correction alongside snapshot design 1.6, specification 1.5, implementation plan 2.9 and startup plan 0.9. Application implementation remains paused.

**Status:** Design for review; documentation is not implementation, qualification or activation evidence. No API below is implemented or qualified by this document. Source edits, builds, services, Development and financial execution remain stopped. No per-tick-I/O exception is requested. DR1/SB1/V33/original V8 and accepted evidence remain frozen.

**Revision alignment:** This bridge adopts the user-requested revision 2.6 to align with the implementation plan; the earlier bridge used its own revision 0.1 series. [Exact bridge revision 0.1](ES-Daily-InMemory-Financial-Bridge-Design-revision-0.1-archive.md) remains preserved, SHA-256 `067594933b4d0e188a787eb61638122198c5652edf69447e94d5919fc4eb353f`. Revision 2.6 adds the narrow late-fill catch-up contract and qualification cases in sections 11.2.1 and 11.4.1. It adds no work package, new financial protocol or implementation/qualification claim.

**Revision 2.6 ownership checkpoint archive:** [Exact pre-amendment document](ES-Daily-InMemory-Financial-Bridge-Design-revision-2.6-before-portfolio-risk-recovery-ownership-archive.md), SHA-256 `11559aea5145efd21853fac0e1fd31d71e6a4fe9a644fb8b16ffe6e1507f7ea4`. Revision 2.7 changes ownership/scope documentation only; it creates no runtime recovery acceptance.

**Revision 2.7 archive:** [Exact pre-amendment document](ES-Daily-InMemory-Financial-Bridge-Design-revision-2.7-before-wave-position-state-archive.md), SHA-256 `e7d5fdf411420f3361637cc06c535a17370aec74a8a4f19a478c520357f9ac96`. Revision 2.8 adds position/admission-state contracts only; it qualifies no runtime capability.

**Revision 2.8 archive:** [Exact pre-amendment document](ES-Daily-InMemory-Financial-Bridge-Design-revision-2.8-before-wave-outcome-release-archive.md), SHA-256 `fff7e77ee1f59c0d80ac91ba588c4b1e7f1662321792c7657c853a67bc1baa61`. Revision 2.9 clarifies ordinary state/outcome semantics only; no runtime capability is qualified.

## Revision 2.9 — captured input, handoff outcome and blocking release

This amendment closes two ordinary running-state clarifications. All revision 2.8 asynchronous/cached processing and Recovery Pending contracts remain. Full crash recovery remains deferred until the current implementation is completed and approved. No code, schema, configuration, runtime state or qualification acceptance changes through this document.

### 1. Captured position input is distinct from this wave's outcome

The immutable snapshot describes the financial/admission state **observed before evaluating that wave**. For example, it can record Flat at financial revision R, then the same evaluation can produce a RiskApproved decision and an accepted opening handoff with outcome Pending. Preserve Flat/R in the input snapshot; correlate the distinct handoff outcome and original operation/evaluation identities with that wave. RiskApproved alone is not an accepted handoff, Submitted or Filled. A rejected handoff is recorded as rejected/blocked with its reason, not Pending or Submitted.

Keep the captured input, the five operator decisions and the handoff outcome distinguishable in saved evidence/query/UI. Label Flat as the position at evaluation, not the current financial status of a wave that has since submitted an order. Later broker acceptance, fill or close belongs to the separately revisioned financial view; it does not mutate an old snapshot or frozen operator result. The next wave captures the then-current immutable financial revision. A stale Flat input cannot bypass the existing atomic handoff reservation or the normal actor's current serialized admission checks.

### 2. Release position blocking only on confirmed normal outcomes

Use the existing normal financial owner's identity, coverage, cancellation, fill/accounting and closure rules. A local dispatch-task slot and the account/position admission block have different lifetimes: worker completion may free local queue capacity, but cannot declare the financial obligation resolved or permit another opening by itself. Any cached publication reflects the authoritative transition; cache expiry, UI Stop, audit success/failure, timeout or task completion cannot fabricate it.

| Confirmed normal outcome | Position/admission consequence |
|---|---|
| Handoff rejected before acceptance, or definitive normal non-dispatch/rejection with no possible executed or still-pending opening | Release only this request's unused reservation after the normal owner establishes no remaining exposure/obligation. Another eligible wave may attempt an opening under all normal gates. Do not clear a different operation's reservation. |
| Opening cancelled and reconciled as unfilled | Release its unused blocking only after the normal fenced cancellation/coverage checks confirm no fill, unresolved dispatch or remaining opening. Cancellation request/ACK alone is insufficient. |
| Actual opening fill confirmed | Transition to Open and keep overlapping openings blocked. Discharge any local submission work without releasing the position's financial protection ownership. Any real fill dominates a presumed unfilled outcome and remains normally reconciled. |
| Closing/adjustment accepted, submitted or acknowledged, but not finally resolved | Keep its pending/conflicting-operation block and any actual exposure. An adjustment that resolves while exposure remains returns to Open; it does not grant Flat. |
| Actual close and required normal financial reconciliation completed | Release position blocking only when the normal owner confirms flat coverage, no unresolved conflicting orders/outcomes, required fills/fees/accounting reconciliation and joined close admission. Publish a new confirmed state/revision; another opening still requires Normal runtime admission and ordinary risk/authority checks. |
| Unknown, conflicting, incomplete or failed financial outcome | Retain the operation identity, actual owner and entry block. Do not retry as a new opening, presume cancellation, reset to Flat or use ordinary worker completion as clearance. |

Reuse existing actor, definitive-nondispatch, cancellation and closure components/tests. Add only missing focused assertions: captured Flat plus same-wave Pending without mutation; genuine non-dispatch/unfilled cancellation permits a later eligible wave; fill stays Open; close/adjustment ACK stays blocked; confirmed reconciled closure releases the position; unresolved outcome remains blocked. These assertions concern ordinary execution, not crash detection, reconstruction or Recovery Pending clearance.

## Revision 2.8 — per-wave position state and asynchronous financial ownership (retained contract)

This documentation-only amendment makes the position view in each ITI-triggered strategy update explicit. It applies equally to an admitted price-milestone workflow evaluation. Every trigger still captures an immutable strategy snapshot and all five operator decisions, including explained blocked/unavailable decisions; position eligibility is not a snapshot-creation gate. No strategy, risk arithmetic, exit policy, margin, cost or broker matching rule changes.

### Immutable position view per wave

Read one immutable, versioned financial/admission publication from the existing in-memory owner/cache at capture. Record its observed revision and as-of time, account/portfolio/fund/contract scope, actual position identity and signed quantity where known, related opening/closing/adjustment operation identities and last confirmed outcomes, and the reason for pending/unavailable/blocked state. Correlate the captured view to the run/source epoch, wave/trigger and evaluation identity. Do not query the broker or SQL, reconstruct history, serialize or hash to obtain this view during evaluation. Missing/stale authority is explicitly unavailable, never assumed Flat, and must not trigger a synchronous fallback read.

| Position view at evaluation | Meaning and admission consequence |
|---|---|
| Flat | No confirmed exposure and no unresolved or accepted opening/closing/adjustment operation in scope; only eligible for considering an opening when normal authority/risk checks and runtime admission also permit it. |
| Opening Pending | An opening has been accepted into the bounded financial handoff or awaits an actual outcome. Another opening is blocked even before a fill exists. |
| Open | A confirmed position exists. New overlapping openings are blocked; normal independent position monitoring/exits continue. |
| Closing/Adjustment Pending | An operation affecting the position is outstanding. Block conflicting/duplicate operations and overlapping openings; do not infer Flat from a close request or ACK. |
| Unavailable/Unresolved | Financial coverage or an operation outcome is unknown. Report the known facts/reason, retain the owner and block new entries rather than guessing a position. |

**Recovery Pending is a separate runtime admission gate**, not a replacement for these position facts and not a mutation of an old wave snapshot. For example, a view can be Open while admission is Recovery Pending. Define the gate's externally visible values as Recovery Pending, Recovering and Normal. Recovery Pending disables normal strategy entry execution; Recovering denotes the future recovery owner actively resolving financial state; Normal permits entry consideration only under the usual position/risk/authority checks. Evaluation/reporting may still explain the blocked state without submitting trades. The gate must not disable the financial owner, broker outcome processing or required independent exits.

Record the gate's captured value/revision and explanation with each wave. A flag is not proof of broker reconciliation or recovery completion. The future portfolio risk manager startup process must clear the gate before the strategy engine enters Normal after recovery. Crash detection, durable startup markers, restart classification and the algorithm/authority for that clearance remain deferred; do not implement them merely to add this state contract. A fresh isolated harness case uses existing explicit normal financial initialization and qualification gates; it does not simulate clearance of a crashed account, bypass current admission, or certify recovery. No UI Boolean or saved historical wave can grant Normal or overwrite authoritative financial state.

### Asynchronous financial updates between waves

The strategy evaluates its immutable snapshot and emits an immutable handoff reference to a bounded owner. Reserve the pending-opening slot atomically when that handoff is accepted, before the worker can dispatch, so a following wave cannot admit a second opening. Return truthful Pending; queue rejection is not Submitted. The normal single actor remains the final serialized admission authority. Pending/unknown protection is not cleared by UI Stop, an expired snapshot, an audit failure or a callback whose broker outcome is unresolved.

Actual submission results, fills, fees, cancellations/rejections, closes and accounting/reconciliation transitions update durable financial records and the versioned in-memory financial view independently of ITI arrival. Do not wait for the next wave. Retain original operation identity and correlate later facts to their initiating evaluation when available. A later fill or close never rewrites the original snapshot or five decisions: current financial status is a separately revisioned view consumed by the next wave and current-run UI/query, with stale/duplicate updates handled by existing financial identity/revision rules.

Ordinary wave snapshot/decision recording is asynchronous, best effort and reports RecordingFailure separately; it is not the durable financial ledger. Actual material intent/order/fill/fee/accounting durability remains the existing financial owner's obligation. Encoding, required financial persistence, broker interaction and cache refresh happen off the strategy hot path; only the financial owner waits for its required I/O. No global audit drain, per-wave financial SQL or per-tick persistence is introduced.

### Current scope, qualification and deferred recovery

Current bridge work records each wave's known position/admission state, asynchronous outcomes and normal pending/open-position blocking. Reuse focused cache/handoff/actor evidence and add only missing coverage: two consecutive waves while opening is pending; a fill/close/fee update with no intervening wave; immutable old rows plus the next wave's new financial revision; explicit unavailable cached state; and Recovery Pending refusing entries while financial processing remains enabled. Any switch to Normal in a component test is declared controlled initialization, not a recovery clearance claim.

Keep current-package scoped pending-close/already-filled-close reconciliation, normal durable material operations, independent exits and truthful retained ownership in the existing qualification gates. Their receipts must identify the qualified scope and must not claim full portfolio risk manager startup/crash recovery. Full crash detection, broker-position reconciliation, recovered-position risk assessment and urgent-close/restart-clearance design remain the deferred TODO **after completion and approval of the current implementation**. No full crash recovery, historical entry replay or exact volatile stop-state restoration is added now. No existing failure is declared fixed and no execution is authorized by this revision.

## Revision 2.7 — startup recovery ownership and deferred design (retained ownership decision)

This documentation-only amendment records the user's ownership decision. The portfolio risk manager owns crash reconciliation, valid exposure/risk assessment and any required urgent close before strategy entries restart. The strategy workflow does not restore its previous execution, replay ITIs or own financial recovery. Detailed crash-recovery design is a follow-on review **after the current implementation is completed and approved**; this revision records the requirement without implementing or designing that process in full.

This amendment supersedes earlier wording that made exact restoration of every volatile trailing ratchet the only acceptable recovery route. Exact reconstruction remains an optional mechanism for later evaluation, not a mandatory new strategy subsystem. Missing protection state is uncertainty for the portfolio risk manager to resolve; it never proves a position is safe. Current component evidence, recorded failures and pending qualification remain unchanged. No startup recovery, urgent-close capability, receipt or activation is qualified by this amendment.

### Required boundary now

- On startup after a crash, keep new strategy execution/entry submission disabled until the portfolio risk manager grants explicit recovery clearance. Start the broker connection and financial reconciliation/exit owners independently; the entry gate must not prevent urgent risk reduction.
- Reconcile broker positions, working orders, executions/fills and account state with IFM's durable pre-crash financial records and original operation identities. Determine actual and still-potential exposure; a currently flat account with a pending opening is not cleared merely by a zero position quantity.
- The portfolio risk manager establishes what position is valid under the current risk policy, accounting for broker-authoritative holdings/order outcomes and known prior obligations. It must not infer a desired new trade from an old strategy signal.
- If exposure is outside tolerance or the recovery policy requires closure because protection/risk cannot be established, the risk manager owns an urgent close through the existing durable financial/single-actor/broker path. Reconcile or adopt an existing close before issuing another; do not invent a historical fill or bypass financial protection checks.
- Resume strategy entries only after actual broker/IFM reconciliation and required protective actions are confirmed. An urgent-close request or broker ACK alone is not proof of a flat account. Unknown/incomplete broker state keeps entry admission blocked and financial ownership retained.
- Keep normal running-state exits independent of strategy processing. No per-tick SQL, hot-path audit wait, historical entry-strategy replay or new financial algorithm is introduced.

### Deferred follow-on: portfolio risk manager startup/crash recovery

**TODO — design review after completion and approval of the current implementation.** Specify recovery states and clearing authority; broker/financial record sources and coverage; pending opening/close resolution; risk tolerance and unavailable-protection policy; urgent-close identity, acknowledgement/fill/fee reconciliation and unresolved outcomes; timeouts/operator escalation; restart admission; and focused crash tests. Decide which protection facts must be durable, reconstructible, broker-held or treated as uncertain. Do not prescribe exact-stop restoration, automatic liquidation of every recovered position, new tolerance values or a blanket safe-restart claim in this bridge amendment.

### Current implementation and qualification scope

Continue the scoped C# bridge/harness and existing normal material durability, independent-exit, pending/filled-close and stop/retain qualification. A fresh isolated test does not claim post-crash automatic strategy restart. Full portfolio-risk-manager crash recovery is not a new prerequisite to finish and review that bounded implementation; **restart with unresolved exposure remains disabled** until the deferred design is approved, implemented and qualified. Existing current-package financial qualification and separate execution authorizations still apply. No prior blocker or failed test is relabelled as passed; the earlier exact-protection blocker is carried into the deferred recovery design with its narrower current claims explicit.

## 1. Problem, scope and required outcome

The attempted successor bridge copied a qualification-era source wrapper that binds native input acknowledgement to serialized source hashes, original-observation journal append and SQL readback. The existing Paper protection/exit adapter also reads that journal. This introduces market-row durability and repeated I/O into a path intended to advance in memory. It is an integration contract problem; neither the typed strategy evaluator nor financial event sourcing inherently requires every tick to be stored before source progress.

Replace that coupling with an explicit ordered in-memory source/exit contract and a separate durable financial boundary. Retain the same C# strategy decisions, risk decisions, single-actor ownership, broker/emulator economics and monitoring policy. Do not bypass existing protections, label sparse rows a complete journal, or fabricate a committed source anchor. The old journal-backed adapter may remain as a clearly labelled legacy profile until the new profile is separately qualified.

This change does not attempt to finish a general production outage-resilience design. It must nevertheless make the financial responsibility and unresolved failure states explicit. A stopped or uncertain position cannot be released as flat merely because strategy processing stopped.

## 2. Proposed composition and ownership

1. The explicit preparation/load path supplies immutable saved configuration/history and allocates the resident typed context once. Preparation remains explicit; Run does not prepare, rescan or hash history.
2. The standard resident financial backtest uses the actual host-owned prepared RAM source directly: the same qualified C# source/hot snapshots, with trades and genuinely declared quotes. It does not start a native replay child, submit an actor source command, append a source journal or re-certify that same input through another producer. Its ordered source owner owns producer epoch/sequence, immutable publication views, clock and source-health state. Historical source provenance is established during explicit preparation. Live mode uses a genuine live-cache adapter. A native replay backend is optional and separately measured/qualified, not a prerequisite for the standard resident path.
3. ITI and selected price-milestone events enter the same serialized dispatcher. The same shared C# workflow captures an immutable snapshot and evaluates its five functions. Market rows that do not trigger workflow evaluation still advance price/extreme facts and the independent exit owner.
4. The workflow emits its typed result. RiskApproved is distinct from Submitted. A proposed trade crosses into the existing normal financial owner, which revalidates the material authority/fencing conditions and uses the normal risk, single actor and broker/emulator path. The bounded handoff reserves pending state and returns Pending without waiting for audit, SQL or broker work. Only the asynchronous financial owner awaits its required durable work; ordinary source progression and pure evaluation must not acquire its SQL dependency.
5. An independent position/exit owner consumes the same ordered RAM facts and clock. It uses the same `EsDailyMonitoring.Start/Observe` policy and actual frozen entry/fill/threshold/commission facts. Monitoring state is incremental per actual position, rather than reconstructed from the whole post-entry SQL suffix on each poll.
6. Actual financial events flow through the existing durable order/fill/accounting/reconciliation mechanisms. Strategy audit and PostgreSQL read models are separate observers. They do not become a per-market-row prerequisite for the source or exit owner.

The dispatcher serializes strategy decisions; it does not own the lifetime of an open position. UI cancellation stops admitting new strategy work. It must neither cancel a material handoff already accepted by the financial owner nor stop the required source/quote/clock processing for active positions. If those resources cannot continue, ownership is retained and an explicit recovery/protection failure is reported.

```mermaid
flowchart LR
    P["Explicit preparation / saved inputs"] --> S["Host-owned RAM source"]
    S --> W["ITI / milestone: shared five-stage C# workflow"]
    S --> X["Ordered independent position / exit owner"]
    W -->|"Material entry proposal"| F["Existing financial owner: durable intent + evidence"]
    X -->|"Material close / protection action"| F
    F --> B["Same single actor + broker / emulator"]
    B -->|"Actual receipts / fills"| F
    W -.->|"Best-effort decisions / snapshots"| A["Async audit / PostgreSQL read models / UI"]
    F -->|"Committed financial facts"| A
```

This is a data-flow boundary diagram, not a new actor hierarchy. No ordinary raw observation enters a SQL source journal, and an ordinary price update is not a five-stage workflow trigger.

## 3. Source lease and actual proof semantics

A proposed `OrderedSourceLease` is a typed ownership/ordering contract, not a renamed database receipt. Its final API is to be specified before implementation. A versioned discriminator identifies `PreparedHistorical` or `LiveNative` proof semantics. PreparedHistorical proves the actual loaded, selected and ordered host-owned prepared RAM source, not a native process or journal commit. LiveNative proves the actual live producer/cache lease, not historical preparation. Optional native replay must identify its own backend/proof version rather than silently masquerading as either profile. It should bind:

- proof kind/version, actual producer epoch/generation and owner; instrument, session and declared workload;
- last accepted sequence/ordinal in that producer's coherent coordinate domain and original event/receive/availability times;
- source clock identity, current publication revision and source-health/continuity state;
- an observed independent exit subscription/owner attached to that same stream;
- separate raw-source mappings and cold provenance, without assigning native identities to prepared rows or rebasing Wave/history coordinates independently of their producer.

A lease proves only what is actually observed in RAM. It does not prove a database commit, broker acceptance, historical completeness, or future exit availability. Publication facts must originate from the selected real producer: current host-owned prepared RAM facts for PreparedHistorical, or the genuine live-cache owner for LiveNative. A prior prepared template is not a substitute for a missing live view. Missing required producer facts still permits the best-effort strategy snapshot and operator decisions with explicit unavailable facts. Financial opening is blocked when its required source/exit authority is absent. A PreparedHistorical lease does not require a native association, and the adapter must not invent native IDs or committed anchors for it.

At a material opening boundary, the durable opening record may capture one bounded source/decision anchor and the actual protected position configuration. That record must identify its version and proof semantics. It must not be manufactured as `EsDailyCommittedExitFrame`, and existing journal continuity validators must not be weakened to accept sparse observations as a complete source stream. The alternate entry/protection adapter requires explicit qualification.

No source-row JSON, MessagePack, hash, SQL append, SQL readback or repeated history walk is added to source advancement or the synchronous snapshot/evaluator path. Cold import/provenance checks and reporting serialization remain separate. Necessary actual transport/native work must be measured and reported separately; this draft does not promise zero IPC for a native-process profile.

## 4. Source acknowledgement and broker acknowledgement

Source ACK, where the selected producer exposes an ACK, confirms that the source owner can advance beyond an input after its required in-memory consumers have accepted/processed it under the selected stream contract. The resident RAM producer may use an equivalent in-memory advancement boundary without a native ACK. It is not a broker or fill receipt. The lease must specify when a consumer has copied or consumed data so ACK cannot invalidate an outstanding immutable view. Bounded buffering/backpressure must be visible; no unbounded queue or silent overwrite of exit observations is permitted.

Source advancement must not await a future fill or any broker task whose completion requires later virtual-time prices or quotes. At a material boundary, transfer recoverable ownership durably to the financial owner, then allow the independent price/quote/exit pump to advance. A strategy call returns Pending on accepted asynchronous handoff and later observes its actual result; it must not hold the sole source pump while awaiting that result. A durable ownership transfer is not a fabricated broker ACK, Submitted result or fill. Bounded capacity/backpressure applies before accepting new material work; an accepted position's required pump remains independently owned.

Broker ACK is the normal broker protocol's acknowledgement of a material operation. Submission, acknowledgement, fill, ledger posting, close and retirement are distinct states. Source ACK must not imply any of them. Conversely, waiting for a broker operation must not force every unrelated tick into a durable source journal. Independent financial delivery/reconciliation uses operation identities and the existing normal ownership/fencing protocol.

## 5. Material durability and crash ordering

Final persistence/transaction mechanics must be checked against the existing normal financial protocol. This draft does not claim its exact ordering is already implemented. Qualification must demonstrate the following observable contract without changing trading economics:

1. Before a new externally actionable opening, closing or protective-amend command can become ambiguous, a durable operation identity and recoverable intent/state transition must identify the account, position, owner generation, operation type, approved risk/protection facts and applicable prior state. A durable request/outbox or equivalent existing protocol may provide this; the adapter must not invent a second competing order protocol.
2. The operation is submitted using that stable identity. A timeout, cancellation, process crash or transport disconnect after submission does not establish rejection. The result becomes Unknown/PendingReconciliation, with the original owner and intent retained.
3. Broker/exchange/emulator acknowledgement, fills, fees, accounting effects and reconciliation update the durable normal financial state. Completion is based on observed outcomes; callback completion alone is insufficient.
4. Recovery loads the durable financial state and reconciles the exact original operation with the broker/emulator. It may retry only according to the existing broker's idempotency/reconciliation guarantees. Where a broker cannot guarantee idempotent retry, query/reconcile first; do not promise generic exactly-once delivery.
5. Recovery never replays old ITIs, missed entry decisions or historical market-intent events. It does not rerun the strategy to recreate an order identity. An entry missed before material intent acceptance may be abandoned. An accepted/unknown material operation remains a financial recovery responsibility.

For exits, once the exit owner detects a condition, it must latch that condition, produce/reuse a stable close identity and durably transfer the close intent to the normal financial owner. A rebound, subsequent tick, repeated callback or UI cancellation cannot erase a latched close. Concurrent strategies cannot submit duplicate closes for the same position.

The portfolio risk manager owns post-crash reconciliation and risk clearance under revision 2.7 above. Durable orders, fills, fees, accounting and material intent identities remain required. A lost volatile extreme/stop/cursor is recorded as unavailable protection state for risk assessment; neither an older checkpoint nor the current price proves equivalent protection. The later recovery design will select a suitable checkpoint, broker protection, reconstruction or urgent-close policy. Do not restore a per-tick journal or replay entry strategy decisions to satisfy this deferred choice.

## 6. Independent exit processing and source gaps

The exit owner receives all observations required by the existing policy, including raw-price stop touches, relevant native extreme updates and session/time cutoffs. It must not rely solely on ITI or workflow milestones. Quotes needed by the emulator/broker remain a real ordered source dependency; neither EOF nor a timeout may invent a closing quote or mark a position flat.

Sequence gaps, epoch resets, stale or unavailable source/clock state have different consequences from an ordinary strategy NoTrade:

- Stop new entries when the required source/exit lease is not healthy. Preserve snapshot/decision explanations where evaluation is possible.
- Preserve the last safe protective state; never loosen a stop because data is missing or a source epoch changed.
- Keep the independent material owner and any actually installed broker protection alive. Do not imply the emulator has venue-held protection if it does not.
- Report an operational SourceGap/ProtectionUnavailable state, retain resources and apply the explicitly configured financial safety/recovery procedure. An automatic market close is not silently introduced by this design; if required, it needs an explicit policy and qualification.
- A gap cannot prove whether an unobserved stop was touched. Never fabricate a fill, missed-tick reconstruction, guaranteed exit or profitable recovery. Reacquisition is a new validated source lease; resuming monitoring must reconcile actual position/protection state first.

An exit durably latched before a crash is recoverable through the recorded close intent. Detection in RAM alone is not a durable latch; the detection-before-append crash window is not qualified by the current implementation. Its treatment belongs to the deferred portfolio risk manager recovery policy in revision 2.7, rather than requiring a strategy-owned reconstruction mechanism now. Do not acknowledge away the triggering input or claim responsibility transferred until the required financial intent is durably owned. A condition occurring while the system is down requires broker-held protection or a separately specified outage policy. Removing a raw journal does not solve that distinct problem, and replaying historical strategy intent is prohibited.

## 7. Audit and PostgreSQL tracking

Keep the immutable strategy snapshot and all operator decisions available to asynchronous audit/read-model writers. Serialization, hashes if retained for cold evidence, PostgreSQL projection and UI queries occur outside the calculation/source hot path. Audit failure is an operational RecordingFailure, not a fabricated business NoTrade.

Ordinary decision audit is asynchronous and best effort, including NoTrade groups. The successor material proposal must durably carry the required immutable snapshot/decisions, or the explicitly specified targeted operation evidence sufficient for risk, submission and recovery, before broker submission. Confirmation is scoped to that operation and evidence revision. It must never wait for unrelated NoTrade audit, a global audit drain or future source observations. This mandatory financial evidence is not optional best-effort audit, and a failed evidence transfer blocks that operation without preventing other strategy decisions or independent exit processing. The legacy profile retains its old pre-handoff audit rule until the successor targeted-evidence contract is qualified as equivalent for material financial safety; do not silently change old evidence or label it a successor pass.

## 8. Minimal implementation order proposed for the plan

A. Specify the alternate ordered source/exit lease and material intent/recovery state requirements; map them to existing normal APIs. Identify any genuinely missing seam before coding. No whole controller, fixture-identity graph or generic new event framework.

B. Add the smallest app-owned source/protection adapter for the standard host-owned PreparedHistorical RAM source, with original trade/quote records from the declared dataset and coherent producer coordinates. Add the LiveNative live-cache adapter separately. Do not require a native replay child, source-actor command or source journal for resident inputs already prepared/loaded. Keep optional native replay and the old journal profile explicitly separate.

C. Adapt the same monitoring policy to incremental RAM observations with a separately owned lifetime. Reuse normal close submission and reconciliation; do not introduce alternate risk or broker logic.

D. Bind targeted durable proposal/evidence and opening/close/amend/protection-state transitions to the existing financial protocol; prove crash/unknown-outcome ownership with stable identities. Ensure the independent source pump advances after durable ownership transfer rather than awaiting a future virtual-time-dependent fill. Define bounded stop/retain behavior before any actual run; full startup recovery follows revision 2.7's deferred design.

E. Qualify nonfinancial source/workflow/exit-policy behavior and performance; then separately authorize and qualify actual financial lifecycles and recovery. No service or financial release is inferred from this document.

## 9. Qualification gates and evidence limits

Focused checks should prove: no per-row serialization/hash/SQL in the declared source profile; stable raw/native provenance; ordered exit observations and explicit source gaps; unchanged five-function decisions and stop calculations; independent exit behavior during strategy cancellation; retained owner on failure; one durable close identity after detection; unknown broker outcomes reconciled without duplicate material effects; protective-state reload does not loosen stops; and no historical strategy replay. Performance measurements must separate load/preparation, pure workflow, source/native transport and material financial costs.

Reuse SP16/SP18 results only for their qualified nonfinancial historical resident profile. Reuse V33 and TypedFinancialBridge-v1 eight-case evidence only for their original packages, controlled inputs and protocols. Existing pure successor tests establish only the specific contracts they exercised; they do not qualify this alternate source/protection path. The new financial adapter, independent exit wiring, targeted durable handoff, cancellation, gap and scoped pending/filled-close recovery behavior require requalification on one exact compatible successor package. IN01 and downstream financial gates remain unaccepted until that evidence exists.



## 10. Explicit proposed contracts for the minimal implementation

Names below are design placeholders, not existing APIs or readiness claims. Implement them as the smallest adapters over existing owners; do not create a parallel workflow, risk engine, broker protocol or generic event framework.

| Contract | Input/output and binding | Required behavior |
| --- | --- | --- |
| Source proof | Versioned `PreparedHistorical` or `LiveNative`; actual producer epoch/revision, instrument/session, clock, coordinate domain, current sequence/ordinal, health, declared trade/quote coverage; separate raw mapping | PreparedHistorical binds the actual resident loaded RAM source. LiveNative binds current genuine live cache/native producer. Never relabel one as the other or fabricate a native/journal identity. Cold provenance receipts may be referenced; no per-row serialization/hash/readback. |
| RAM observation lease | Typed immutable trade, declared quote and strategy-state view in one producer domain, event/receive/availability times, stream health and valid owner/lifetime | Source advancing cannot invalidate outstanding views. Orders/fills are separate observations from market facts. Quotes must be real selected source data; no synthesized EOF fill quote. Missing source fields remain explicit. |
| Workflow ingress | ITI or approved milestone identity plus typed source view, selected configuration/history and capture cut | One serialized shared C# entry; snapshot and all required decisions before a financial outcome. No source certification via second native replay, source actor or source SQL. Best effort realtime strategy evaluation, no strategy replay. |
| Targeted financial proposal | Stable operation/owner identity, exact result/evidence revision, required snapshot/decisions or explicitly sufficient targeted evidence, actual risk/capacity/protection/source proof facts | Existing normal risk and fencing rules remain authoritative. Before broker interaction, durably accept required intent/evidence or reject/retain explicitly. Does not wait unrelated audit or a global drain. Evidence is bound to the accepted proposal, not read later from mutable hot state. |
| Financial transfer receipt | Actual durable owner/operation identity and observed Accepted/Pending/Rejected/Unknown phase, with broker/fill states separate | Durable acceptance means the financial owner owns continuation/recovery. It is not broker ACK, Submitted or Filled. No fabricated receipt. Duplicate delivery uses original identity and normal reconciliation/idempotency rules. |
| Independent exit owner | Actual position/fill identity, policy version, frozen entry facts, recovered protective state and ordered trade/extreme/quote/clock observations from the selected source | Reuse same monitoring and normal close submission. Continue beyond UI cancellation. Latch condition once, durably transfer the same close intent, never replay strategy to recover it. Handle gaps/uncertainty without loosening protection or asserting flatness. |
| Source advancement/pump | Acceptance by required bounded RAM consumers, and required durable financial ownership transfer when a material proposal/close is accepted | Never await a future fill, broker task dependent on later virtual time, global audit or per-row source commit. Advance independent prices/quotes/exits after transfer. Pending material result is observed later; do not block its own input pump. |
| Financial completion/retention | Actual broker position, durable postings/reconciliation, capacity/protection state, drained owner work and real join status | Only observed flat/drained/joined state qualifies release. No callback-only success, fabricated close or clearing Unknown. Failed join retains same owner; recovery uses durable financial identities without new strategy execution. |
| Decision audit/read model | Immutable group result and snapshot references; optional bounded async observer state | Ordinary audit is best effort and off-path. RecordingFailure is distinct from NoTrade. A rejected/delayed audit cannot stop exit ownership. The targeted financial evidence store has a separate mandatory contract. |

The standard resident configuration selects PreparedHistorical once at setup and binds its prepared trades/quotes and policy configuration once. It must not expose a per-Run mandatory native/journal preparation stage. Fresh Run state consists of the strategy/session claims, position/material owner scope and result state required by the selected case; immutable prepared input remains reused. LiveNative integration and optional native replay keep their own explicit qualification gates, rather than expanding the minimal resident bridge silently.

The source and financial owners must also define deterministic same-time ordering: which quote/trade fact is available before a workflow or fill decision, when an accepted material proposal is visible to the next observation, and when the exit owner consumes that observation. Ordering follows actual selected input ordinals and availability; it cannot borrow a future quote, fill or cached view to complete a prior event. This contract prevents a faster implementation from silently changing emulator economics.

## 11. Precise acceptance and compatibility requirements

### 11.1 Default source, coordinates and retained memory

The standard backtesting route uses the selected resident `PreparedHistorical` source. It may decode DBN/book data with an existing decoder during explicit preparation/loading, but Run does not start a native worker or send each resident observation through a native command/ACK protocol solely to obtain a proof. Original quote/book rows are required where the unchanged emulator matching rules require executable quotes. The existing controlled datasets remain `SyntheticControlled`; authored Book rows are not relabelled genuine historical quotes. A trade-only historical tape has no implied bid/ask coverage. Report the missing coverage; do not invent quotes, fills or a matching model.

Source publication facts and all comparable Wave/observation coordinates remain in the same declared producer domain. A prepared Wave ordinal cannot be compared with a native trade ordinal after merely replacing three envelope fields. Raw-provider/prepared coordinates, optional native coordinates and mapped logical cuts are separate typed provenance. TIM03 logical UTC mapping preserves original nanoseconds and the declared 0..99ns ceiling; an ordinal-bounded view prevents exposure of a future row within that quantum.

Source views and snapshots own copied scalars and immutable shared history references, not mutable last-value pointers or a native buffer that will be reused after ACK. Pin only the bounded data needed by active evaluations/positions/results and respect existing result/memory limits. Do not retain an unbounded raw-price list or an ever-growing per-row proof dictionary. Source origin/proof metadata is captured immutably before evaluation so financial recording, UI/query and explicit Save materialize the same captured content and cold hashes; none may reread newer market/configuration values.

### 11.2 Ordered exit handling, buffering and timers

The same existing monitoring/exit functions process every observation required by their policy exactly once in order. Avoid recomputing the entire post-entry prefix on every poll. A last-value cache, unordered min/max pair or arbitrary coalescing is not equivalent to a price path: a new extreme followed by a stop touch differs from the reverse order. Prefer direct synchronous single-owner calls where possible. Any cross-thread buffer has explicit capacity, epoch/sequence and overflow behavior; it cannot silently discard exit observations.

The exit owner is bound to the actual account, position and held contract, not the currently selected strategy horizon/front contract or a UI view. Cutoff timers operate even without a new ITI; raw stop touches and extension updates are not gated by the entry dispatcher. UI Stop, a busy workflow, audit congestion, a new selected configuration and missing entry indicators do not cancel an already-owned position's protection.

Freeze the existing healthy-path same-time order for source/quote arrival, fill visibility, exit activation/stop tests and strategy handoff before adapting it. Do not reorder events to improve PnL. In replay, pause deterministic advancement for required current in-memory work or durable material ownership transfer, never for a fill/acknowledgement that requires a later quote or virtual-clock advance. Live ingress must remain responsive; accepted material work stays with its independent financial owner. Source consumption/retention and financial transfer status remain distinct.

For a replay source gap, exhausted required input or buffer overflow, stop new entries and the affected replay advancement, retain the exact financial scope, and report the fault. A live gap also invokes the selected normal financial protection policy while preserving ownership; do not silently keep stale coverage or invent a market-close policy. An empty tape, successful callback or returned Run result is not proof of flatness.

### 11.2.1 Late opening fill and protection handover

A delayed opening execution or commission callback must not lose the price path between actual execution and protection initialization. The existing monitor's post-fill journal catch-up is an explicit dependency to replace, not a reason to initialize the new tracker from the newest price.

1. **Retain before execution can occur.** Before submitting an opening order that can execute, the financial/source owners establish a bounded retention anchor and ownership covering the earliest possible execution cut. Retain the ordered trade/extreme/quote/clock facts required by the unchanged policy until the opening outcome is reconciled and the initialized protection tracker has accepted its handover. A fill's execution cut and its callback/commission arrival cut are distinct. Bind the actual execution identity, held contract, producer epoch and sequence/ordinal mapping honestly; a wall-clock timestamp alone cannot resolve tied observations or establish continuity.
2. **Initialize from actual facts.** Apply the existing policy's exact entry/fill, locked threshold, fee and activation rules. If required fill/commission facts are not yet available, retain coverage while normal financial reconciliation obtains them; do not substitute guessed fees or a newer source state. A provisional incremental tracker is allowed only if its equivalence under the existing policy is specified and qualified. The source pump must continue independently rather than waiting for a future fill or commission callback that needs later source advancement.
3. **Consume the retained interval once.** Freeze the existing same-time order and whether the execution-cut observation is included or excluded for each required fact. Initialize at the actual execution cut, consume the required retained interval in order and maintain an explicit last-consumed cursor. Capture a handover watermark under the same source owner so each observation belongs either to catch-up or ongoing monitoring, without a gap or double application. Concurrent arrivals, duplicate fill/commission notifications and initialization retries retain the same position/tracker identity and consumed cursor. Catch-up is bounded financial-monitor initialization, not entry-strategy replay or a repeated full-prefix scan.
4. **Use the actual source backend.** PreparedHistorical pins the required immutable source indices and version/coordinate mapping; it does not copy or serialize the whole tape per fill. LiveNative uses an explicitly bounded retained slice or a qualified equivalent tracker with declared capacity and overflow response. Neither may rely on a last-value cache, unordered extrema or fabricated native/journal receipts. Normal source advancement and retention remain in memory, with no per-observation SQL, serialization, hashing or actor-source command.
5. **Preserve a detected close.** If catch-up discovers the first policy-valid exit condition, latch the same stable close operation and transfer it through the existing durable financial path. Continue required independent prices/quotes and reconcile actual broker state. Submit any still-required close using the actual available executable market/source context; do not backdate a broker request, invent a historical fill or assume execution at the earlier touched stop. Record detection cut and actual request/fill times separately. Later rebounds, callbacks, Stop or duplicate catch-up cannot clear the close or submit a second one.
6. **Missing coverage is explicit.** An unknown execution cut, expired retained interval, source gap/epoch mismatch or overflow cannot be repaired by starting from the latest price. Retain the actual financial owner and any real protection, fence new entries and apply the declared existing financial safety/recovery policy. Report the uncertainty and actual exposure. Source reclamation, Run reset or UI cancellation cannot release the pending opening/position obligation. This contract does not promise recovery of an unavailable historical path or execution during an outage.

### 11.3 Portfolio risk manager startup recovery boundary

Apply revision 2.7's ownership and deferral above. Keep actual material-close durability and stable identities within the current bridge. Qualification of an accepted pending close or an already-filled close establishes only those durable cuts; it is not proof of full startup reconciliation or restoration of volatile monitoring state.

Carry the earlier pre-close RAM protection-state gap into the deferred portfolio risk manager recovery design. No unsafe automatic restart is permitted, but current scoped harness completion must not expand into a general crash-recovery implementation before its separate design review. Later qualification must cover pending openings that may fill during downtime, mismatched broker/IFM state, unavailable protection, risk-driven urgent close, an already-pending close, incomplete broker coverage and entry clearance only after actual reconciliation. These are follow-on qualification topics, not tests run by this document.

### 11.4 Code paths and measurable evidence

The replacement must change both producer and consumers: the journal-gated source wrapper/writer, journal-only protection admission, journal-reading monitor/catch-up, ordinary fact intake and monitoring hashes, and per-row fill reconciliation/coverage queries. `ObservedNativeJournalEpoch`, `ActualNativeJournalWriter` and legacy committed-frame proof types are not default dependencies of the new route. Preserve them only under a labelled, separately selected legacy profile. Removing a guard, fabricating `FramesObserved` receipts or moving the same I/O into another helper does not meet the design.

The review identified MessagePack hashing inside `FactOnlyNativeIntake` and `EsDailyMonitoring.Start/Observe` in addition to the wrapper's JSON/hash/readback. Replace hot-path delivery/dedup bookkeeping with actual owned sequence/identity and typed immutable state; financial integrity encoding/hashes remain at the required cold financial/persistence boundary. Keep exit mathematics, sizing, matching, costs, accounting and existing risk/fencing checks unchanged.

Measure source advancement separately from setup, material financial effects, best-effort audit, read models and UI/Save. Across N ordinary observations, the source/monitor path performs zero per-observation SQL reads/writes, actor commands to manufacture source history, content hashes, serialization, proof files or extra sidecar proof RPC. Shared setup, required source transport and actual financial/audit operations must be named and counted, not hidden or relabelled. Reconciliation follows real fills/outcomes and bounded owner work, not an unconditional database/broker-coverage request on every price row.

Compare a flat no-trigger tape at two observation counts: source SQL/proof counts stay zero, and normal financial setup/effect counts do not scale with raw row count. Decision audit may scale with actual ITI/milestone evaluations; it is separately tagged and never a source-progress gate. Include an open-position stream with many nonmaterial observations so an idle NoTrade-only result cannot hide a per-tick monitor dependency.

Then qualify Morning Bull profit first, loss, No Trade and repeated profit with fresh financial state and reused inputs, the same C# workflow/risk/single actor/emulator and the existing 120-second short-case ceiling. Extend to all eight cases on the exact successor package, plus narrowly affected failure/ordering tests. The historical approximately 1.3-second 90-minute result remains a nonfinancial measurement; it is not an inherited financial performance claim.

### 11.4.1 Focused late-fill qualification cases

Add these cases within existing IN01/IN05 source/protection and recovery qualification; do not add a new framework or work package. Future execution requires its normal separate authorization; this documentation does not run them.

| Case | Required evidence |
| --- | --- |
| Execution report delayed beyond an extension and a stop touch | Actual execution/source cut precedes the delayed callback; once-only catch-up preserves the expected activation, extreme, effective stop and first exit-detection cut under the unchanged policy. The eventual close has one normal durable identity and uses actual available execution data, not a backdated fill. |
| Commission visibility delayed independently of execution | Continue the ordered source while retaining the needed interval; initialize only with the policy-required actual cost facts or a qualified equivalent provisional state. Assert that the interim extension/stop path is not discarded. |
| Immediate versus delayed reporting on the same source path | Compare the policy tracker and first logical exit-detection cut for equivalent actual fill/cost facts and defined ordering. Report any real close request/fill timing and PnL difference honestly; notification delays must not be hidden by fabricated identical fills. |
| Duplicate notifications, overlapping arrival and tied timestamps at handover | Exact source ordinal inclusion, captured watermark and consumed cursor prove no skipped/double observation, no reinitialization from latest state and no duplicate close. Repeated initialization/reconciliation adopts the same financial identity. |
| Retention exhaustion, source gap, epoch mismatch or unknown fill cut | The case reports the real coverage failure, retains/fences actual financial ownership and does not announce protected/flat success, invent history or silently initialize at the newest price. Exercise both prepared-source bounds and the declared live-retention behavior where applicable. |
| Stop/cancellation during delayed initialization or catch-up | Strategy admission stops, while required source/financial/protection ownership continues; a latched exit remains recoverable and cannot be erased by UI lifetime or a later rebound. |
| Increasing nonmaterial rows during delayed visibility | At two observation counts, ordinary source/retention/catch-up performs zero per-row SQL, source-actor persistence, serialization, hashing or proof RPC. Bounds and last-consumed cursors prevent growing receipt maps and repeated prefix work; normal actual financial commits remain separately measured. |

Reuse existing independent policy fixtures and exact controlled source coordinates. Freeze the expected policy transitions and handover cut before running; a passing final flat balance alone cannot prove the interval was processed correctly. Financial recovery may reconstruct the owned monitor from qualified immutable data, but must never rerun entry operators or fabricate old executions. Existing 120-second short-case and memory scopes remain unchanged.

## 12. Governing references and present state

- [Snapshot design 1.6](ES-Daily-Strategy-Data-Snapshot-Draft-Design-v0.1.md), [specification 1.5](ES-Daily-Strategy-Data-Snapshot-Specification-v1.md), [implementation plan 2.6](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md), [startup plan 0.9](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-v1.md).
- [Exact source/ACK contract review](D:/IFM/Backtesting/ApplicationIntegration-v24/bridge-design-revision-review/source-contract-review.md) and [implementation/qualification review](D:/IFM/Backtesting/ApplicationIntegration-v24/bridge-design-revision-review/plan-and-qualification-review.md).
- [IN00 acceptance](D:/IFM/Backtesting/ApplicationIntegration-v24/in00-acceptance-v1.json): seven build roles at their frozen build-readiness scope; integration remains **1/8 qualified (12.5%)**, IN01–IN07 pending.

This revision authorizes documentation only. No application, SDK/native, test, schema or runtime configuration change; no build, test execution, services, financial setup, broker action, deployment, commit or push is performed by publication. Preserve DR1/SB1/V33/original V8, the separately accepted TFV8 financial packages, research baselines, original failures, all current IFM databases and broker data. Development and financial execution stay stopped. No controlled-case per-tick-SQL exception is approved.
