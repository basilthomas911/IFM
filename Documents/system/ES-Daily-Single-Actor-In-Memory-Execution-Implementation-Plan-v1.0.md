# ES/Daily single-actor in-memory execution: phased implementation plan

**Version:** 1.1  
**Date:** 13 December 2026  
**Status:** Partial implementation: minimum emulator recovery prerequisite cleared; core components tested; financial integration and performance qualification incomplete. See the [phase/evidence report](ES-Daily-Single-Actor-Execution-Implementation-Status-2026-12-13.md); P0–P11 are not complete or qualified.  
**Design baseline:** [Single-actor design v0.3](ES-Daily-Single-Actor-In-Memory-Execution-Design-v0.1.md)  
**Scope:** Four existing ES/Daily strategies, one shared ES contract including pending exposure, .NET 11, isolated emulator qualification. No paid data, live orders, automatic Development activation, backtesting-controller restart or automatic GitHub Actions enablement.

**Broker contract discussion input:** Preserve the [broker acknowledgment/event-sourced reconciliation requirement](Broker-Order-Submission-Acknowledgment-and-Reconciliation-Discussion-v0.1.md). The current task is the single executing submission path, not the full broker lifecycle. P0/P1/P5 must distinguish confirmed broker acceptance/refusal from unresolved communication and must not present local adapter enqueueing as the required broker-confirmed receipt. Detailed broker subsystem design remains deferred; existing emulator evidence is not live-broker acknowledgment qualification.

## 1. Required result and boundaries

Replace the per-trade authorization/execution chain for this opt-in lane with **one Portfolio/Fund-owned execution CommandActor**, prepared memory and one direct broker call per approved submission intent. A second incoming execution request while busy is dropped at ingress. It is never queued, redelivered, coalesced for later or silently routed to the old execution chain.

The zero-SQL boundary starts at candidate receipt, includes cache-only producer evidence freezing, admission, risk, ID consumption, adapter preflight and result finalization, and ends at the submission outcome. It permits no SQL, transaction commit, synchronous journal flush, remote risk request, refill or awaited persistence. Record candidate-to-broker-entry and gate-to-entry separately, followed by broker acknowledgment/return and finalization. Independent background preparation and broker-owned persistence are separately attributed; moving a query before the gate/stopwatch cannot make this path qualify. Broker subsystem durability is a separate dependency, not supplied by asynchronous risk history.

One actor owns risk consumption, pending submissions and the lane's execution state. Supporting financial authority, cache producers, persistence and broker-observation infrastructure remain outside the per-trade submission chain. They do not become additional execution decision makers. The actor key is `(Environment, AccountAlias, ES, Daily)` across strategies, funds and ES expiry changes, with one active published Portfolio/Fund assignment.

Entry/exit logic, H2, morning guards, thresholds, ATR qualification, the $2,000 morning-bearish peak drawdown and session cutoffs remain those of the [current four strategies](ES-Daily-Four-Strategy-Construction-Guide-v1.0.md). This plan optimizes execution, not strategy rules or risk limits.

## 2. Event Model Actor conventions are an implementation gate

Applicable repository conventions:

- [Actor Implementation Conventions](Actor-Implementation-Conventions.md), especially CommandActor maps, one authoritative state, explicit command inputs, handlers and lifecycle.
- [Actor Event Modeling Conventions](Actor-Event-Modeling-Conventions.md), especially `Compute`, guards, state-owned `Apply`, `state.Update(event, command)`, command identity and commit/projector ordering.
- [Actor Message Types and Delivery](Actor-Message-Types-and-Delivery-Conventions.md): `Command` uses Core NATS; committed `Event` participation uses JetStream; `Notify` is not execution authority.
- [C# extension conventions](CSharp-Extension-Conventions.md), [structured logging](Structured-Logging-Conventions.md) and existing DbContext ownership rules.

### 2.1 Mandatory structural mapping

Use the formal proposed name `EsDailyTradeExecutionCommandActor` for the design's logical `EsDailyTradeExecutionActor`. It is an ordinary business **CommandActor role with a narrowly opted-in runtime execution profile**, not a RealtimeActor that bypasses command semantics and not a new actor-type enum value.

| Concern | Required implementation |
| --- | --- |
| Owning hierarchy | Proposed `Domain.Portfolio/Execution/EsDaily/Command/{Actor,State,Model,Validation,EventProjector}`; contracts mirror that ownership in the existing Portfolio contracts project/namespace conventions |
| One authoritative state | `EsDailyTradeExecutionCommandState` owns one business-named execution definition, grant linkage, holds, intent/wave identities and event application. Do not introduce separate mutable risk/position/order aggregates inside the same actor |
| Mechanical actor | Typed context, immutable `_parseMap`, `_validationMap`, `_receiveMap`, exact concrete types and shared mapped parse/dispatch helpers. No business algorithm in `ReceiveAsync` or a command-type switch fallback |
| One handler per message | Concrete command extension class/file, C# extension blocks, business-named `Compute` output, pre-application guards, explicit event factory and one visible `state.Update` per command transition |
| State mutation | Only the state's `Apply` switch mutates its owned business values. Models are pure. Cache reducers, event consumers, repositories and watchdogs never mutate that state directly |
| Event identity | Event families start with `EsDailyTradeExecution`; every factory explicitly sets its originating `CommandId`, correct subject/entity and correlation/causation. Preserve numeric wire keys and historical event-name mappings |
| Business inputs | Own state plus explicit immutable command parameters. No other owner's state/context, read-store, query or cache lookup in handlers, models, context accessors or receive delegates |
| External effect | One named broker capability invoked once by the supervised same-actor execution continuation. It is not called from pure computation or state application |
| Results | Command acknowledgments retain the command ID. Applied-in-memory, broker dispatch accepted, durable history committed and position filled are distinct statuses |
| Lifecycle | Existing supervisor/bootstrap ownership and structured failures; no arming/business processing in constructors or infrastructure `OnStartup`; preparation/arming follows `StartApplication` readiness |
| Logging | Required typed logger/context boundaries, business error codes and one owned Error per actual failure. Busy/stale/duplicate decisions are expected outcomes, not Error logs. No disabled-level allocation or blocking success logging |

### 2.2 Freeze cache evidence at the producer, not inside the handler

The existing convention explicitly forbids fetching another owner's business state even through a cache. Preserve it while retaining zero SQL:

1. A named `EsDailyExecutionCommandProducer` freezes the already-prepared, immutable read-model evidence before constructing the execution command. This freeze operation is cache-only and inside zero-SQL instrumentation; misses reject without lazy initialization, query, allocator refill or awaited background repair. This is a producer function/capability, not another authorization actor or remote risk call.
2. The command carries a concrete, serializable `EsDailyExecutionEvidence` payload: snapshot/version/generation fences, account/position/order facts, instrument/cohort evidence and the relevant published authority references. It carries values and hashes, not services, mutable state objects or deferred lookups.
3. The receiving actor validates that evidence against its **own** grant, pending holds and intent history and makes the risk decision locally. A missing/stale/incompatible payload is rejected; it is not refreshed from a cache inside the actor.
4. Local immutable payload sharing may avoid a serialize/deserialize round trip; remote delivery still has explicit wire fields and round-trip tests. A future Rust producer must conform to this evidence contract or use the prepared C# producer boundary. It receives no authority to grant financial risk.
5. Independent observation/control infrastructure publishes immutable read evidence and runtime fences. Any business change to the execution actor still passes through a concrete mapped command/authorized same-actor continuation and `state.Update`.

The design's “read prepared cache” step is implemented as reading own resident state plus the producer-frozen evidence supplied to the command. It is not permission to hide cross-owner reads in receiving dispatch code.

### 2.3 Explicitly scoped differences from today's default pipeline

Today's default command processing reserves a durable audit ID, loads state, applies events, saves them and projects committed sources. Qualified resident pilots also retain durable commits before successful replies and currently exclude financial/order actors. They **cannot** simply be enabled to satisfy this plan.

P0 must document and register an explicit profile scoped to this execution actor/lane only:

- nonwaiting admission and one active execution cell replace the waiting mailbox for its execution ingress;
- resident own-state load and in-memory intent deduplication replace per-trade SQL audit/replay; there is no fallback to SQL;
- local event application may precede the broker call without a durable source commit; the already-disclosed crash-loss window is retained;
- asynchronous persistence receives the exact pending source facts and commits them later; a volatile command acknowledgment never claims that commit happened;
- normal public source-event/projector ordering remains **commit first, then project/publish committed events**. An uncommitted runtime fact must not be advertised as an ordinary committed source `Event`;
- ordinary financial/grant commands, all other actors and historical event schemas retain their existing pipelines and durability.

These differences implement the explicit pure-memory design. Record them as a scoped convention profile during implementation; do not claim that current conventions already allow them, suppress general convention checks or alter their defaults globally. Financial book posting, grant issuance and ledger reconciliation still use the normal enlisted durable financial transaction path; the volatile execution state is not an alternative ledger authority.

### 2.4 One command transition per handler; one physical broker effect

Separate authoritative transitions without creating additional per-trade actor calls:

1. `SubmitEsDailyOpeningCommand` or `SubmitEsDailyClosingCommand` computes/guards its proposed admission and applies one private reservation/admission event through `state.Update`. Its handler returns the standard command-ID acknowledgment; this alone proves neither broker dispatch nor durable commitment.
2. The **same actor's** supervised active-cell continuation invokes the prepared broker method once. It observes the entire physical operation, including synchronous blocking and late completion. No `IActorService.RequestAsync` or second actor is involved.
3. A concrete `RecordEsDailySubmissionOutcomeCommand`, produced from the observed broker receipt and explicitly frozen observation evidence, finalizes the result through its own mapped handler and single `state.Update`. Its command identity is deterministic for that continuation and its causation links to the original submission. Reconciliation uses a separate concrete command with explicit evidence. If a final fence or preparation error stops the attempt before `DispatchStarted`, a concrete abort/release transition records the proven-unsubmitted result in this same state; there is no direct assignment rollback. Output credits must cover reservation, result and the defined abort/failure envelopes before the initial update/effect.
4. Internal continuations are dispatched sequentially under the existing active-cell ownership, not sent through ingress or placed in a second queue. All supported types still have parse/validation/receive parity. External attempts to forge an outcome command must fail its host-origin/active-cell capability guard before state application; a serialized receipt is not trusted merely because its fields look plausible.
5. The owner clears the active cell and releases busy only after finalization, or preserves/quarantines it according to the physical-call rules. There are no unobserved handler tasks. The caller's completion handle separately reports actual correlated broker acknowledgment outcome and volatile/durable status. A standard internal command Guid acknowledgment must never be returned as the public submission receipt.

This preserves command/model/event/state separation instead of placing direct field writes around a broker call or putting the entire trade algorithm in the actor class.

## 3. Phases and exit evidence

The phase descriptions below remain the implementation requirements. Current completion status is recorded in the linked phase/evidence report. Every phase has a correctness exit gate and rollback. Implementation may continue through phases unless a concrete failed gate or missing dependency prevents it. Reuse existing foundations; do not introduce a second allocator, actor chain or broker lifecycle engine.

| Phase | Deliverable | Depends on |
| --- | --- | --- |
| P0 | Source/convention baseline, acknowledgment and recovery dependency manifest | Design v0.3 |
| P1 | Versioned contracts, exact actor maps and pure event-modeled state | P0 |
| P2 | Portfolio/Fund standing grants and existing allocator prewarming/refill | P1 |
| P3 | Single supervised actor and nonwaiting ingress | P1 |
| P4 | Cache-only producer, explicit exposure evidence and risk | P2, P3 |
| P5 | One direct broker call and correlated initial acknowledgment | P4 |
| P6 | Bounded asynchronous risk history and committed projections | P1; integrate P5 |
| P7 | Actor restart, unresolved holds and supplied recovery evidence | P2, P5, P6 |
| P8 | ES/Daily profiles, readiness and route exclusion | P4–P7 |
| P9 | Four-strategy submission integration and existing lifecycle regressions | P8 |
| P10 | Zero-SQL, busy, acknowledgment, allocator and latency qualification | P9 |
| P11 | Isolated emulator rehearsal and explicit qualification report | P10 |

Independent P2/P3 and stable P1/P6 work can proceed concurrently when implementation is authorized. Coordinate shared schemas and isolated test services using existing cleanup/concurrency limits. This document starts no agents, services or tests.

### P0 — Pin boundaries, source reuse and conventions

**Work:** Record exact design/source hashes, four strategy versions, risk policies and broker capabilities. Register the narrowly scoped runtime/convention delta from §2; ordinary financial posting and other actors retain existing durable pipelines. Inventory producer, actor, allocator, factory, logging, adapter preflight and result paths. Name the initial acknowledgment source and the separate broker durability/recovery dependency. Set candidate-to-entry and gate-to-entry budgets and allocator prewarm/low-watermark/standby/close-reserve values using expected demand/outages; no arbitrary unqualified daily capacity.

**Tests/validation:** Verify the existing `SequenceIdSettings` 100-ID increment, singleton `PostgresSequenceIdGenerator`, `SequenceIdApi`, and `PortfolioBusinessIdAllocator` namespaces. Inventory current actor-map/wire/history tests and unchanged emulator round trips. Capture the [risk/submission baseline](../../research/EsDailyBurst/Risk-Submission-2026-12-12.md). Inspect whether current `AcceptedForDispatch` proves only local handoff; do not equate it to a broker acknowledgment.

**Exit:** Layer ownership, precise zero-SQL counters, scoped convention changes, resource budgets and real-versus-mocked acknowledgment/recovery capabilities are recorded. Broker lifecycle work is explicitly deferred; a missing capability blocks its dependent integrated readiness, not an excuse to claim success.

**Rollback:** Documentation/disabled profile only; existing route stays sole owner.

### P1 — Contracts and event-modeled submission state

**Work:** Add formal actor/context/state/handler/model contracts following §2. Include arm, submit-opening/closing, record-outcome, abort and adopt-reconciliation-evidence commands with exact maps. Define private reservation/outcome facts, explicit immutable evidence, authorization and correlation. Keep runtime cell/task metadata separate from the single business state. The broker receipt has two definitive results: confirmed acceptance for processing, or refusal proving processing did not begin. Unresolved communication is a separate local knowledge disposition.

**Tests:** Exact parse/validation/receive parity; wrong types/identities/verbs reject. MessagePack append-only keys and old fixtures round-trip. Pure guards do not mutate; `state.Update`/`Apply` replay matches state hashes and CommandId. Forged internal outcome commands fail host/cell capability checks. Internal Guid ACK cannot substitute for a broker receipt. Extend existing `PortfolioCommandActorMapConventionTests`, `PortfolioCommandWireConventionTests` and `ActorMessageContractConventionInventoryTests` to discover the new profile even without the default SQL base; no broad exclusions.

**Exit:** Mechanical actor maps, pure models, one authoritative state and supervised event-modeled continuation conform to the scoped profile.

**Rollback:** Keep additive readers for any written test events; contracts remain unused operationally.

### P2 — Standing grants and reuse of the existing ID allocator

**Work:** Implement Portfolio/Fund-owned standing grant issuance/renewal/revocation/reconciliation/release under existing durable financial fences. Every relevant shared writer respects the encumbrance. Extend the existing allocator/facades with explicit cache-only Try consumption and off-path prewarm/refill; retain 100-ID database blocks and current shared order/trade sequences. No new counter or independent range authority. Use allocator-owned exclusive lane slices so legacy singleton users cannot consume guaranteed lane/close capacity.

Prewarm active plus bounded standby blocks after bootstrap in `StartApplication`, before each session and on recovery. One supervised background replenisher coordinates per-sequence low-watermark refill with retry/backoff. Cache-only consumption never waits for it, creates a task, queries a high watermark or falls back to the old async allocator. Portfolio/Fund identities already exist; openings consume OrderId/TradeId, closes consume OrderId and reuse TradeId. Validate positive Int32 capacity before installation; burn partial acquisitions and restart remainders.

**Tests:** Reuse `PostgresSequenceIdGeneratorTests`, `PostgresSequenceRecoveryTests` and `SequenceIdDbTests`, reporting fake-context versus real database coverage accurately. Preserve 101 IDs -> two range reservations, concurrent uniqueness, independent namespaces, multi-generator disjointness, database failure/cancellation and allocation-size/overflow guards. Add prewarm readiness, shared legacy/lane races, active/standby promotion, refill failure/backoff, bounded pool, slice ownership, exhaustion, protected closing budget, day rollover and process restart tests. Poison DB/refill/high-watermark dependencies during Try calls; immediate unavailable must make zero calls, even when another refill is stalled.

Grant tests race legacy/manual writers, expiry/revocation, process death and supplied pending/working/position evidence. Parent encumbrance and child utilization charge once; losses/fees reduce headroom once, confirmed gains alone restore spendable capacity. Verify durable grant transaction/restart atomicity.

**Exit:** Existing global allocator remains sole authority; grants and local guaranteed ID capacity are ready before arming, with no on-demand refill. Concurrent consumers cannot duplicate or steal lane-reserved IDs.

**Rollback:** Disarm/reconcile; retain encumbered grants and burn unused IDs. Never rewind sequences or release unknown exposure.

### P3 — Single actor, one active cell and immediate busy drops

**Work:** Implement the scoped runtime profile, exclusive lane owner, dedicated supervised worker and continuously serviced ingress callback. Atomic gate precedes cell publication; no waiting mailbox/channel, per-request Task.Run or old-route fallback. Busy includes worker wait, broker acknowledgment wait and outcome finalization. Separate control fences from business-state mutation.

**Tests:** Race actual ingress delivery with synchronous blocking and asynchronously incomplete broker methods. Exactly one winner; losers immediately drop without deferred work, redelivery or later execution. Exercise cell publication/clear races, worker faults, source expiry, duplicates, same identity/conflicting hash and changed IDs for a consumed wave. Stop/revoke fences cannot be bypassed. Observation/control delivery stays independent.

**Exit:** At most one cell/physical invocation; admission stays serviceable while broker code blocks. No unobserved task or queued trade request.

**Rollback:** Disarm/exclude owner before route changes; preserve any uncertain effect.

### P4 — Cache-only producer and Portfolio/Fund risk

**Work:** Freeze explicit immutable evidence in the producer from already prepared memory. Compute risk in pure domain models against own grant/local holds plus command values; no foreign-owner cache lookup inside handlers. Adopt normalized broker/financial exposure facts by identity and coverage fence; do not implement fill/lifecycle processors.

**Tests:** Poison query/store/audit/allocator fallback dependencies in producer as well as actor/factory. Missing/stale evidence rejects without repair. Test snapshot gaps, conflicting revisions, old generations, missing new local intent, observed/local transfer, fill-before-receipt supplied facts, delayed fees and corrections. Older evidence cannot erase holds; union-by-intent conserves usage and one-contract exposure. Policy calculation parity and all rejected paths remain zero SQL.

**Exit:** Portfolio/Fund alone authorizes; explicit facts/own state are sufficient. Snapshot producers cannot mutate actor state.

**Rollback:** Disarm on unqualified evidence; never query tables inside submission to restore readiness.

### P5 — One broker call with a real initial acknowledgment

**Work:** Implement pure cached request factory and same-actor supervised effect. Freeze unique Portfolio/Fund/Order/Trade and intent identities; map the correlated broker ID on success. Submit once, await initial acknowledgment, finalize memory state and release busy. No fill wait, Modify/Cancel chain, close heartbeat or lifecycle orchestration. Apply monotonic deadlines and unresolved-call quarantine without force-releasing a physical invocation.

**Tests:**

- Zero facade/underlying calls for busy, invalid, expired, duplicate and risk/ID rejection; exactly one of each for an approved intent. Detect hidden client retries.
- Local SDK enqueue/socket handoff/ordinary `AcceptedForDispatch` and internal Guid ACK do not produce success or release busy. Only correlated broker acceptance does; mismatched receipt identities reject/quarantine.
- Definitive refusal proves no processing began and releases only the unsubmitted hold. Missing acknowledgment, lost connection or cancellation remains unresolved, retains capacity and never resubmits.
- Synchronous/async waits, cancellation-ignoring calls, late acknowledgments, stronger supplied exposure evidence and contradictory outcomes cannot create a second submission. A soft timeout does not unlock the physical cell; a returned unresolved result leaves readiness blocked.
- Pre-dispatch fence failure uses an event-applied abort with zero calls. Post-acceptance finalization failure retains receipt/hold and quarantines. Real emulator acceptance is tied to its actual ledger/ack source, not a mocked receipt field.

**Exit:** One acknowledged call per approved intent, correct two definitive outcomes plus unresolved local knowledge, and no broker lifecycle implementation. Live adapter qualification remains separate.

**Rollback:** Disarm and reconcile any admitted effects; never retry to compensate for uncertainty.

### P6 — Asynchronous risk history, truthful durability

**Work:** Reserve bounded slots/bytes for reservation, abort and outcome before effect; include protected submission resources for caller-supplied closes. Background writer commits exact owner-sequenced facts idempotently. Ordinary public source events/projectors follow commit. No hot-path NATS/storage acknowledgment, fsync or synchronous flush. Keep this risk-state persistence separate from the broker subsystem's durable intent/ack contract.

**Tests:** SQL/NATS outages, full buffers, acceptance-before-publication failure, duplicate/reordered writer acknowledgments and commit/projector restarts. Counter tests cover finalization through receipt completion. Background retry writes facts only, never broker effects. Crash injection demonstrates lost unflushed risk evidence explicitly; do not fabricate history or claim a volatile outbox is durable. Retain historical schema readers and truthful projection identities.

**Exit:** Bounded memory, visible lag, no false durable success and committed-event ordering. Broker durability is named as a distinct unqualified/qualified dependency with evidence.

**Rollback:** Keep schemas/readers and holds; drain writer where possible without hiding missing tails.

### P7 — Actor crash recovery and external reconciliation evidence

**Work:** Restore own keyed snapshots/tails, grant references and known intent holds; burn old ID pools and prewarm fresh capacity. Consume prepared broker-owned reconciliation evidence via mapped commands. Never replay a submission or dropped candidate. Do not build a broker-wide history scanner, reconnect engine, fill/fee repair system or new recovery codec in this phase.

**Tests:** Kill isolated owner processes before/after reservation, broker invocation, acknowledgment, publication and commit. With contract fixtures, prove unknown holds survive, incomplete evidence cannot arm and complete matching evidence permits only legitimate state transitions. Include a lost local tail: known-ID reconcile/flat position alone cannot prove no unknown order. Repeat against an existing real provider only where its capabilities are independently qualified. Label mocks explicitly; no mock-only recovery claim for integrated readiness.

**Exit:** Submission component fails closed after ambiguity and never duplicates effects. Integrated rearm requires old-owner exclusion plus qualified account/order coverage from the broker owner. Missing coverage is an explicit deferred dependency/blocker, not newly authorized lifecycle development.

**Rollback:** Remain disarmed with grant encumbered; no automatic old-route fallback.

### P8 — ES/Daily parameters, readiness and route exclusion

**Work:** Add disabled-by-default emulator profile with exact account/lane/Portfolio/Fund, four policy references, grant/generation, evidence freshness, deadlines, allocator prewarm/low-watermark/standby/close-reserve, bounded output policy and acknowledgment/reconciliation contract versions. No heartbeat/protection-mode or new broker lifecycle fields are required by this phase. Shadow mode cannot reserve spendable authority or call a broker.

**Tests:** Publication/assignment wire round-trip; wrong instrument/horizon/environment, missing fields, conflicting owner/fund, stale generation, contract roll and double route reject. Required feeds/cohorts, bootstrap, grants, ID pools, output headroom and broker evidence precede readiness. Restart/session transitions prewarm off-path. Readiness cannot be inferred from allocator construction or SDK connection alone.

**Exit:** ES/Daily emulator-only route is explicit and mutually exclusive with the old route; no automatic assignment/activation.

**Rollback:** Disarm/drain/exclude/reconcile before restoring the old route, preserving all history.

### P9 — Four genuine strategy submissions and downstream regressions

**Work:** Reuse isolated strategy/NATS/emulator fixtures with real four-strategy decisions and existing published risk policies. Use legitimate allocation; synthetic clocks/quotes/prerequisites are labelled. Open and close are separate supplied submissions through the same actor, not a new order lifecycle.

**Tests:** MorningBull, MorningBear, AfternoonBullFade and AfternoonBearExtension each produce a valid automatic opening submission and a separately generated closing submission with one correlated acknowledgment each. Verify strategy/policy, IDs, ES multiplier/quantity, authorization hash, evidence and exact broker call counts. Include business rejections, busy drops and missing acknowledgments. Reuse unchanged existing automatic full-open/full-close, fills, fees, cash/P&L and position/reserve regressions when available; record whether they actually run through the new route or only validate unchanged downstream components.

**Exit:** All four submission paths qualify. Full round-trip claims require actual fills/flat positions and real evidence; accepted orders alone are insufficient. A missing downstream lifecycle capability is reported separately and remains deferred, not implemented to inflate submission completion.

**Rollback:** Disable new admission, retain exposure/history and report incomplete integration honestly.

### P10 — Adversarial guarantees and latency

**Work:** Release/.NET 11 measurements with prepared local raw-tick bursts, unchanged strategy decisions and no concurrent build. Preserve every upstream tick/source order; intentional submission drops are counted separately.

**Tests/evidence:**

- **SQL-ZERO:** poison producer, actor, Try fallback, factory, adapter preflight and finalization; instrument provider commands/transactions through outcome. A deliberate prohibited producer query and deliberate exhausted-ID async fallback each make the harness fail. Independent background and broker-internal persistence are attributed separately, never hidden by changing trace IDs.
- **BUSY-DROP:** actual callback arrival, gate win/drop, cell start/end; block acknowledgment after local handoff and prove no second winner/no replay. Include sync blocking, worker scheduling and source age.
- **BROKER-ONE-ACK:** facade and underlying dispatch counts plus correlated acceptance/refusal/unresolved proof; no local enqueue success, internal Guid receipt, hidden retry or unknown-to-rejected conversion.
- **AUTHORITY/IDS:** concurrent shared grants, stale facts, allocator slices, refill outage/standby promotion, Int32 limits and protected reserve exhaustion conserve capacity and uniqueness with zero hot refill.
- **RECOVERY:** repeat P7 process faults; actor safeguards and real broker coverage reported separately. No arming from incomplete/mocked evidence in an integrated host.
- **LATENCY:** candidate receipt, producer freeze, gate, worker handoff, risk, ID consumption, factory, broker entry, acknowledgment/return, finalization and persistence lag separately. Report candidate-to-entry and gate-to-entry with p50/p95/p99/max, allocation/GC, drop rate and backlog. Initial warmed gate-to-entry p99 target is ≤250 µs; P0 supplies the inclusive candidate budget. Broker acknowledgment and fill latency are separate.

Collect at least 10,000 warmed approved synthetic submissions across all four policies, reporting opening/closing and per-policy distributions. Do not dilute percentiles with cheap drops/rejections or claim a counting stub measures real broker acknowledgment. Supplement with actual emulator and recorded bursts, including the 1,732-trade second at actual strategy-to-intent density. Detailed OTEL and lightweight confirmation are separate passes; overlapping spans are not additive budgets.

**Exit:** Guarantees have executable assertions and raw evidence; failed correctness gates remain blockers. Per the user's 13 December 2026 instruction, 250 µs remains an optimization target: report a miss honestly without pausing P0–P11. Passing mocks cannot qualify broker crash recovery.

**Rollback:** Leave the profile disabled operationally; preserve measurements/history.

### P11 — Isolated rehearsal and final qualification report

**Work:** Publish phase status, convention audits, contract/source hashes, allocator/resource budgets, risk/broker durability separation and a startup/disarm/recovery/rollback runbook. Rehearse in isolated emulator infrastructure only; no Development or on-hold backtesting activation is implied.

**Tests:** At least a 30-minute controlled submission soak covering all policies, repeated startup/session prewarming, busy/ack delays, returned unresolved outcomes, SQL/NATS/refill outages, writer recovery and route exclusion. Counts distinguish received, dropped, rejected, broker-confirmed accepted/refused, unresolved, durably recorded and independently observed filled/closed. Run unchanged downstream lifecycle regressions where available without redesigning them.

**Exit:** P0–P10 submission gates and convention checks pass, with evidence links. Report implemented/tested/qualified/operationally enabled separately. Explicitly list any deferred broker dependency preventing integrated recovery/readiness; do not call that full platform completion. No live qualification follows from emulator evidence.

**Rollback:** Rehearsed disarm/exclude/reconcile/reassign only; retain unknown holds, committed readers and burned ID ranges.

## 4. Proof matrix

| Required guarantee | Main phases | Minimum proof |
| --- | --- | --- |
| Cache-only, zero SQL | P0, P2, P4–P6, P10 | Producer-through-outcome dependency poison/counters and negative controls, exhausted pool immediate unavailable; off-path/broker-owned persistence separately attributed |
| Drop-on-busy | P3, P5, P10 | Real callback tests, one active cell through acknowledgment/finalization, immediate losers and no deferred replay |
| One acknowledged broker call | P1, P5, P9–P10 | Exact facade/dispatch counts; correlated two definitive outcomes, no local handoff/Guid success, unknown retained without retry |
| Portfolio/Fund risk ownership | P1–P2, P4, P8 | Explicit evidence, pure policy parity, shared writer/grant conservation, own-state event application |
| Existing allocator reuse | P0, P2, P8, P10 | Existing 100-ID authority, exclusive slices, prewarm/refill races, no hot refill, multi-consumer uniqueness/restart/overflow |
| Crash safeguards | P6–P7, P10–P11 | Own-stream restore, burned ID tails, unknown holds, qualified-evidence gate; mocked vs real recovery distinguished |
| Actor conventions | P0–P1, P3–P8, P11 | Exact maps, typed context, pure models, single state, `state.Update`/`Apply`, supervised effect, truthful commit/projector order and scoped profile |

Record results in `.test-results/es-daily-single-actor-implementation/` with phase manifest, exact commands/config/source hashes, service/mock provenance, crash points, counts, state hashes and raw timings. Documentation checks do not substitute for runtime evidence.

## 5. Deferred scope and completion boundary

Broader broker order lifecycle, live-provider discovery/reconnect, fills/commissions/corrections, cancellation/modification, protective heartbeat policy and general broker resiliency remain deferred. A subsequent user instruction explicitly authorized the minimum emulator recovery capability: bounded full-history capture, durable old-submitter epochs, acknowledged submission correlation and safe ownership release. This is implemented off-path; complete integrated history/live/financial recovery is still a phase gate. Preserve the [broker acknowledgment/reconciliation requirements](Broker-Order-Submission-Acknowledgment-and-Reconciliation-Discussion-v0.1.md) as its dependency contract. This plan implements the single acknowledged submission boundary and actor-side uncertainty safeguards; it does not weaken those future broker requirements.

Current async risk history can lose its unflushed tail and does not prove broker durability. Full integrated crash recovery requires separately qualified broker evidence; a missing capability is a concrete readiness blocker. Existing downstream tests may be reused, but no new lifecycle engine is a hidden phase dependency.

The plan itself authorized no source or operational changes; subsequent user instructions authorized implementation. Track the partial implementation and unresolved prerequisite in the linked phase/evidence report. This plan does not authorize live orders, paid data, operational activation, commits or pushes. No phase is complete merely because its requirements are documented.
