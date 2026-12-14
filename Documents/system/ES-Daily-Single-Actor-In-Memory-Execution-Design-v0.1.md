# ES/Daily single-actor in-memory authorization and execution

**Version:** 0.3  
**Date:** 13 December 2026  
**Status:** Design baseline; allocator, minimum recovery and single-actor core partially implemented; no actor activation. See the [implementation status](ES-Daily-Single-Actor-Execution-Implementation-Status-2026-12-13.md).  
**Scope:** The four current ES/Daily futures strategies; version 0.3 is emulator-only qualification. Broker lifecycle implementation remains deferred. No options, paid data, live orders or backtesting activation. Any future live profile requires its own explicitly qualified recovery/protection capabilities.

**Deferred broker-execution requirement:** [Broker acknowledgment and reconciliation discussion](Broker-Order-Submission-Acknowledgment-and-Reconciliation-Discussion-v0.1.md) records the required two definitive outcomes: broker-confirmed acceptance for asynchronous processing, or proven refusal before processing starts. Local adapter acceptance alone is insufficient; missing acknowledgments require reconciliation rather than a fabricated rejection. Detailed broker lifecycle work remains deferred.

## 1. Required architecture

There is **one execution actor for the account’s ES/Daily lane**, with an in-memory authorization calculation and one direct broker submission call for an approved opening. It is a serialized state owner, rather than a chain of risk, fund, trade-order, execution and broker-order actors on the submission path.

The latest user requirement is explicit: **a trade-execution call arriving while this actor is processing is dropped immediately**. It is not queued, delayed, coalesced into a latest request, persisted for later execution or automatically retried. The busy check belongs before mailbox admission, not inside a handler reached after waiting in an existing actor queue.

The normal admitted path is:

```text
Completed ES/Daily strategy decision
    -> cache-only producer freezes prepared evidence (no lookup/refill)
    -> immediate atomic busy-gate attempt
    -> ONE C# Portfolio/Fund-owned execution actor
         validate producer-frozen evidence plus own resident state
         evaluate risk and reserve lane capacity in memory
         freeze one broker request
         call broker.PlaceAsync(request) ONCE
    -> broker-confirmed acceptance / definitive refusal
       missing acknowledgment -> unresolved local knowledge, no retry

Concurrent trade request -> BusyDropped, zero broker calls

Audit events -> nonblocking background publication -> existing durable history/projections
Broker observations -> separate continuous observation/cache/persistence path
```

There is no second execution actor, NATS request/reply, workflow command round trip, SQL query, SQL write, transaction commit or synchronous local journal flush from candidate receipt, including producer evidence preparation, through the broker submission outcome. The broker adapter is injected into the actor’s host and called directly. The actor must not reach the existing seven-actor opening chain through a hidden helper.

Risk authority remains with C# Portfolio/Fund ownership. The strategy producer, including a future Rust strategy core, supplies an intended trade and evidence, not permission to spend portfolio capital.

## 2. Evidence motivating the change

[Measured risk-to-submission results](../../research/EsDailyBurst/Risk-Submission-2026-12-12.md) show:

| Boundary | Measured range across five controlled cases |
| --- | ---: |
| Portfolio risk/financial authorization API | 108–240 ms in the lightweight confirmation |
| Authorization reply to broker adapter entry | 1.09–2.13 seconds in the lightweight confirmation |
| Broker adapter entry to durable emulator acceptance | 2.94–86.62 ms in the lightweight confirmation |
| Post-authorization actor processing | 17 observed processing spans across seven distinct actors in the full trace |
| Post-authorization database activity | 250–259 Npgsql spans and 32 distinct transaction-commit spans in the full trace |

Those actor calls are not 45 actors calculating concurrently. The trace shows repeated lifecycle transitions, authority reads, projection checkpoints and commits. SQL spans overlap actor elapsed time; they are not additive time budgets. The proposed change removes these submission prerequisites from this particular lane; it does not remove their business obligations or falsify their historical events.

The four-strategy calculation benchmark separately demonstrated microsecond calculation times, with queue/scheduling tails. It did not establish a hard real-time guarantee. Neither benchmark measured IBKR submission-to-fill latency.

## 3. Single owner and deployment boundary

The proposed `EsDailyTradeExecutionActor` is Portfolio/Fund-owned business coordination. The application host injects its broker port, own resident risk state and nonblocking event-output capability; the command producer supplies other owners’ prepared evidence. No coordination implementation belongs inside an `XXXDb` folder.

The ownership key is `(ExecutionEnvironment, BrokerAccountAlias, ES, Daily)`. It spans ES expiry changes and all four strategies, so different funds or contract months cannot accidentally obtain independent one-contract slots on the same lane. One published Portfolio/Fund assignment is active for this owner. Switching assignment, account, contract selection or policy requires an explicit configuration generation and a controlled rearm.

Version 0.3 is a **single-process, single-host execution owner** with an exclusive operating-system ownership lock. A second instance must refuse to arm. Replacing an owner requires proving that the old process is stopped, then reconciling broker/account state. A database lease alone is not broker fencing. Automatic multi-host failover and a surviving old owner that can still submit are outside this version until the broker edge can demonstrably fence it.

The runtime can use a small single-owner execution object behind a nonqueued ingress gate. Its actor identity does not require inheriting a base class that automatically performs command-audit SQL, aggregate replay, transactional snapshots or post-commit dispatch for every request. Existing actor/event-sourcing framework behavior is unchanged for other owners.

## 4. Exact busy/drop behavior

`TryExecute(candidate)` performs a nonwaiting atomic `Idle -> Busy` transition. The admitted invocation alone owns the execution slot; the single execution worker owns its mutable state until dispatch/finalization resolves. The winning transition must happen synchronously at ingress before the call yields.

| Request condition | Result | Queue / retry | Broker calls |
| --- | --- | --- | ---: |
| Actor already busy | `BusyDropped` | None | 0 |
| Actor disarmed, stale, full or unreconciled | `NotReady` or explicit rejection | None | 0 |
| Already-consumed intent or wave | `DuplicateIgnored` | None | 0 |
| Invalid candidate or insufficient budget | Reasoned rejection | None | 0 |
| Valid candidate with free capacity | One local reservation and one dispatch attempt | No automatic resubmission | 1 |

Dropping means no execution work is retained for later. A small best-effort drop diagnostic/counter is allowed; it must not become a retryable command or block admission. A remote producer may receive a nonexecuting `BusyDropped` response. A lost response is not permission to resend the same intent.

There is no waiting semaphore acquisition, channel write that waits for capacity, ordinary actor mailbox, NATS durable consumer redelivery or latest-request slot in front of this actor. A future remote Rust producer can send a candidate to a continuously serviced ingress callback; that callback immediately attempts the same gate and never waits for the actor to finish. Transport buffers still exist, so candidate source age and expiry must also be checked. This design does not claim to know network-wire arrival time from a delayed application callback.

The actor remains busy while awaiting the one broker dispatch receipt. It does **not** remain busy until a fill or until the position closes. A pending-order/position capacity hold is a separate state and continues to prevent another opening after the busy gate is released. Thus `Idle` does not imply `Flat` or `TradingReady`.

### 4.1 Nonblocking ingress and the one active execution cell

Ingress and execution have separate scheduling responsibilities but there is still only **one execution actor**:

1. The ingress callback validates bounded envelope size and attempts the atomic idle-to-busy compare/exchange. A loser immediately returns `BusyDropped`; it creates no task, execution record or deferred work item.
2. The winner transfers an immutable request into the owner's **one active execution cell** and signals its dedicated execution worker. The cell represents the already-admitted in-flight request, not a waiting mailbox. The gate is busy before the cell is published, including worker scheduling time. A second request can never occupy another cell.
3. Ingress returns a completion handle without running authorization, serialization, broker code or logging inline. No `Task.Run` per request, unbounded thread-pool submission or multi-request channel is permitted. Publishing/signalling the cell cannot wait for worker capacity.
4. The single worker consumes the active cell, checks that the candidate is still fresh, authorizes in memory and invokes the broker directly. It can encounter a synchronously blocking `PlaceAsync`; ingress reception and the busy gate remain serviceable on their independent callback/execution resources.
5. After state/outcome finalization, the cell is cleared and the gate is released in that order. Only then can another winner publish a cell. A fault after winning admission but before dispatch must clear or quarantine the cell without claiming an order was submitted.

An `async` method is not assumed to yield: the current emulator executes `ledger.Place` synchronously when constructing its completed `ValueTask`. The regression test must therefore use both a synchronously blocked adapter and an asynchronously incomplete adapter. A serial NATS subscription that awaits actor completion, or invokes the actor's broker work before returning its callback, fails this design even if its callback signature is asynchronous.

Measure candidate receipt through producer freeze, gate, active-cell handoff and broker entry, and report gate-to-entry separately. The zero-SQL boundary includes both producer and actor through submission outcome. No hidden producer lookup or queue time is excluded. Remote ingress uses a continuously serviced, non-redelivering candidate subscription; it drains and gates delivery independently of the execution worker. Candidate age is checked using locally validated source timing and a monotonic admission deadline. Delayed transport delivery is rejected, not treated as a new current signal.

Entry deduplication uses a stable `EntryConsumptionKey` binding lane, strategy policy, contract, source epoch and DC/wave identity; a signal also has its immutable `DecisionId` and payload hash. Changing a request ID cannot create another entry for a consumed wave. A dropped entry is consumed at the producer's decision-emission boundary and is never resent. A supplied closing intent references an existing TradeId and position generation; it cannot bypass a pending or unknown competing submission. Generating closing intents and exit episodes belongs to the existing strategy/order subsystem, outside this design.

The same decision/attempt identity with an identical payload returns its known nonexecuting result; a different payload under that identity is a conflicting-intent incident, not a new authorization. Unknown original outcomes cannot be bypassed by replacing the attempt ID or owner generation.

No automatic fallback to the old execution chain is permitted for a rejected or busy request. That would turn a dropped decision into a delayed trade and risk duplicate execution.

## 5. Prepared state and cache contract

Arming assembles a coherent, versioned execution snapshot before admitting trades. Each source has an identity, revision/sequence, observation time and freshness policy. A dictionary containing the latest individual values is insufficient if those values refer to incompatible revisions.

| Prepared component | Required contents |
| --- | --- |
| Portfolio/Fund authority | Assignment, active operating state, immutable risk policy and hashes, account/environment binding, authority generation |
| Exclusive budget grant | Cash, margin, loss-capital and exposure bounds; fund/account scope; owner identity; generation; validity interval; committed source receipt |
| Exposure state | Open and working orders, fills, pending submissions, reserved capacity, positions and conservative unreconciled holds |
| Broker/account state | Connected/reconciled status, account identity, permissions/capabilities, margin/account headroom, broker generation and observation sequence |
| Instrument/execution template | Exact current ES contract, multiplier 50, tick size 0.25, route, prevalidated order shape, supported quantity and stable identifier namespace |
| Market/strategy evidence | Causal source ordinal, source time, fresh price/quote evidence, completed indicator cohort references, frozen policy/parameter versions and session/calendar |
| Controls | Armed state, stop/revoke generation, session cutoffs, freshness limits, event-output headroom and connection-health fences |

The producer freezes one immutable snapshot reference into explicit command evidence; the actor combines those values with its own pending-submission overlay. Pending local consumption must not disappear merely because an account cache has not yet observed the new order. Cache installation and consumption reconciliation use explicit generations and sequences; an old snapshot can never release a newer hold.

### 5.1 Prepared exposure evidence and local holds

An off-path producer publishes coherent immutable evidence with snapshot version, account/broker generation, contiguous coverage fence, grant revision and identity-keyed working/position usage. The command producer freezes those values in memory. Receiving handlers do not query another owner's cache or store: they use own state plus explicit command parameters.

Only the execution actor applies changes to its local submission holds through mapped commands and `state.Update`/`Apply`. A snapshot missing a new local intent cannot release it. Matching observed usage replaces, rather than adds to, the same intent's local usage; unrelated intents are never collapsed into one maximum. Older/duplicate evidence cannot roll back usage. Conflicting hashes, coverage gaps or generation changes without reconciliation disarm new openings. A fill observed before the initial receipt is stronger exposure evidence and cannot be undone by a later timeout or weaker receipt.

The existing broker/order and financial owners supply normalized exposure, terminal status and fee/correction evidence. This phase tests adoption of those supplied facts; it does not implement fill processing, position lifecycle, commissions or history discovery inside the submission actor. Retirement of a hold requires matching identity, generation and authoritative coverage. Missing evidence retains conservative capacity and blocks readiness.

Every TTL, quote requirement, supported order shape and financial limit comes from the published parameter/policy contract. A miss or stale source rejects without a fallback lookup; later background repair never replays the rejected candidate. No broker observations or market ticks are discarded through the trade-request busy gate.

## 6. Why the cache can authorize safely

Today, financial capacity and Portfolio/Fund mutations share database fences. Copying those tables to memory while leaving independent writers free to spend the same cash would remove the protection against overspending.

Before arming, the existing durable authority must issue an **exclusive standing ES/Daily budget grant**. That budget is reserved from the shared financial pool. The actor can reuse capacity within that envelope as orders complete, but other writers cannot spend it simultaneously. The grant covers every required risk dimension, not merely a cash figure or an order count. Changing or releasing the grant happens outside the submission path through its owning Portfolio/Fund services.

The actor calculates eligibility and sizes the trade against this grant, current account/exposure evidence and its in-memory pending holds. Checking and reserving the required amounts is one single-owner state transition. The shared one-ES-contract rule includes pending, partially filled and open exposure.

Realized losses, fees, conservative execution costs and external account adjustments reduce available grant headroom. Being flat does not restore the original cash allowance. Gains are not credited as spendable headroom before the chosen authoritative reconciliation fence confirms them. Pending, working and position usage must be transferred rather than double-counted or released in the gaps between observations.

Other order producers must either be forbidden for this exclusive lane or participate in the same owner and budget protocol. A manual broker order or external process that bypasses it invalidates account readiness until reconciled. A lagging account cache alone cannot guarantee safety against uncoordinated external trading; version 0.3 therefore requires an exclusive controlled execution lane and verified observation continuity.

Grant expiry and revocation are checked immediately before dispatch. Administrative changes that affect this owner follow `Disarm -> fence new submissions -> drain/reconcile -> commit change -> install new snapshot -> rearm`. Revocation becomes acknowledged only after this ordering barrier is proven. An atomic stop flag cannot retroactively retract a broker call that already began. During a partition the actor stops new entries at its last proven entitlement deadline; availability cannot override expired authority.

### 6.1 Portfolio/Fund grant contracts and lifecycle

Introduce explicit proposed contracts owned by Portfolio/Fund, rather than treating today's per-order reservation as a standing grant:

- `IssueEsDailyExecutionGrant`: binds grant ID, Portfolio/Fund/book, account/environment/lane, sole owner, policy hashes, validity interval, authority generation and a dimensioned budget vector. Its durable result includes committed source/stream revisions and an initial grant revision.
- `RenewEsDailyExecutionGrant`: replaces validity/revision under the same financial authority fence after verifying owner health and accounting coverage. Renewal alone never enlarges the budget. A revised grant is installed atomically before use; background renewal cannot be awaited from authorization.
- `BeginEsDailyGrantRevocation`: moves the grant to `Revoking`, fences new openings and waits for a confirmed owner disarm/dispatch barrier. Acknowledgment is not returned while an earlier dispatch can still cross that barrier.
- `ReconcileEsDailyGrantUsage`: consumes idempotent child execution/fill/fee evidence through explicit owner and broker watermarks and atomically updates ledger effects, grant headroom and coverage.
- `ReleaseEsDailyExecutionGrant`: requires old-owner exclusion, resolved submission outcomes, reconciled working/position/fee exposure and a final durable coverage fence. Only the proven unencumbered remainder returns to the shared pool.

Grant states are `Granted -> Armed -> Draining -> Reconciled -> Released`, with `ExpiredForNewEntries`, `Revoking` and `RecoveryRequired` preventing new opening use without implying release. **Expiry is an admission deadline, not a capital-release timer.** Neither lease expiry nor process death can release capital backing working orders, positions or unknown submissions. Unknown tails retain the standing encumbrance conservatively until reconciliation proves what can be released.

A same-envelope renewal extends validity/revision within the same authority generation and unchanged limits. Existing holds retain their original authorization revisions, which remain linked to the grant's revision chain for reconciliation and protection. Budget, owner, Portfolio/Fund or policy changes require the disarm/drain and replacement protocol; they cannot be smuggled into a TTL renewal.

Grant issuance and release occur in durable Portfolio/Fund transactions before/after the hot path. The shared financial authority stores active grant encumbrances. Every relevant legacy capacity/fund/manual writer must subtract them or refuse the conflicting operation under the same authority fence; a writer that ignores grants prevents arming. Direct external ES trading is prohibited for the qualified lane. Shared account dimensions must also account for other instruments; where account-level isolation cannot be enforced, the profile requires a dedicated account rather than claiming a cache can prevent unrelated external spending.

Do not double-charge the parent grant and its child trades. Shared capacity usage contains the standing grant encumbrance; child pending/working/position consumption is utilization **inside that envelope**. The asynchronous projector must not add another full independent reservation for the same child. Reconciled losses/fees and the corresponding change in grant cash headroom are applied together at one durable ledger/grant revision. Before that fence, the actor uses conservative local deductions and the shared pool retains the original encumbrance. This prevents both premature recycling and double deduction during projection lag. Gains require authoritative confirmation before increasing spendable local headroom.

At the dispatch boundary a local atomic transition binds the request to the still-active grant/stop generation. The control plane cannot acknowledge disarm/revocation until all dispatches admitted under the previous generation have resolved or become explicit retained unknowns. It then commits the authority change and installs the new generation. This gives a defined ordering point without a SQL check per trade. Existing positions retain a separately bound close/protection entitlement even after opening authority expires.

## 7. One submission transaction

1. The cache-only command producer freezes ready evidence; ingress performs the nonwaiting busy gate. A concurrent loser is discarded without retaining execution work.
2. The Portfolio/Fund-owned actor validates assignment and bounded command evidence from memory. Its mapped handler computes financial eligibility exactly once, before any risk reservation or broker effect. Prepared IDs may be consumed first and burned on rejection; there is no database fallback or duplicated authorization calculation.
3. Consume prewarmed order/trade identifiers through the existing allocator's proposed cache-only surface. PortfolioId/FundId are existing assignment identities. An opening needs new OrderId/TradeId; a closing order needs a new OrderId referencing its existing TradeId.
4. Build a pure frozen request and authorization hash; reserve risk capacity, intent identity and bounded result slots in memory through event-modeled transitions. Recheck generation/stop/expiry immediately before dispatch.
5. Invoke one direct broker submission method once. No actor request, event-handler chain, database operation, journal flush, allocator refill or awaited persistence is a prerequisite.
6. Await the correlated initial broker acknowledgment, finalize the in-memory result and hand exact facts to the asynchronous writer. Release busy only after the physical call and local finalization complete. Unknown outcomes retain capacity and block new openings.

One call means one submission per approved order intent. Opening and closing are separate caller-supplied intents. Portfolio/Fund determines open/close eligibility; the broker request carries the instruction and unique identities, not another order's history. The actor does not wait for a fill, manage exit timing, call Modify/Cancel, or orchestrate the order lifecycle. Those responsibilities remain with existing owners and deferred broker work.

### 7.1 Reuse the existing block allocator

Verified source foundation:

| Existing component | Current behavior |
| --- | --- |
| `SequenceIdSettings.AllocationSize` | 100 IDs per reserved PostgreSQL range |
| `PostgresSequenceIdGenerator` | Atomic in-memory active-block consumption; first use/exhaustion enters a per-sequence refill gate and may perform SQL |
| `ISequenceIdApi` / `SequenceIdApi` | Existing application identity facade; current async allocation may refill; high-watermark reads use SQL |
| `PortfolioBusinessIdAllocator` | Positive Int32 business IDs using shared `Trade_OrderId` / `Trade_TradeId` namespaces |

Reuse these owners and the existing application-wide singleton. **No second allocator, independent counter, new sequence namespace or daily reset.** The current async method is not safe as an unconditional hot-path dependency because it can refill. Proposed changes, not existing functionality:

- Add an explicit cache-only `Try` capability through existing identity layers: consume an already reserved ID or return unavailable immediately. No SQL, semaphore wait, lazy initialization, background-task creation or fallback to `GetSequenceIdAsync`/`GetHighWatermarkAsync` in that call.
- Add off-path prewarm/refill capabilities to the existing generator. Validate allocation size, namespace and positive Int32 range before publishing capacity. Preserve the database's 100-ID increment and global uniqueness with legacy consumers and other processes.
- During `StartApplication` preparation, startup/recovery and before each trading session, reserve enough active plus standby 100-ID blocks to satisfy published budgets. This is not a midnight-only dependency and reserves no particular IDs for reuse on the next day.
- One supervised background worker per allocator coordinates replenishment per sequence at a configured low watermark, with bounded standby capacity, retry/backoff and visible health. Publish complete blocks atomically; never replace a still-consumable block or duplicate a cursor. Failed refill leaves remaining ready capacity usable; exhaustion returns unavailable without blocking submission.
- Use allocator-managed lane subpools/slices for guaranteed lane capacity when other singleton consumers share a sequence. Slices are exclusively transferred from existing reserved blocks; an ID cannot be visible in both the global pool and a lane pool. The allocator remains the sole range authority. Preserve a published closing-order ID budget that new openings cannot consume; this reserves submission resources, not a new closing lifecycle.
- An unavailable order/trade pair rejects before broker dispatch. If only one ID was consumed before another resource failed, burn it; never roll back a cursor. Reject invalid ranges/overflow before use. On restart retire/burn unused old-process IDs; reserve fresh ranges from the same authority rather than restoring an unflushed cursor.

An off-path arm manifest records owner generation, allocator namespace/capacity provenance and policy/grant references. It is not another ID generator. Submission readiness checks local capacity; background replenishment cannot be awaited. Explicit profile fields define prewarm blocks, low watermark, standby limit, close reserve and refill health policy; P0 qualification sets their numeric values using expected burst demand and refill outages.

### 7.2 Cached authorization and request mapping

A versioned immutable `CachedPortfolioTradeAuthorization` binds Portfolio/Fund, grant/revision, owner generation, policy/input/request hashes, decision/intent, dimensioned usage and consumed order/trade IDs. Only the owning actor produces approval using published risk rules. A pure `CachedAuthorizedBrokerRequestFactory` checks account/environment, exact ES contract, multiplier 50, tick 0.25, quantity and order shape entirely in memory.

Do not fabricate an old approved `TradeOrderDefinition` to pass the current mapper. Preserve old event/hash readers; asynchronous new projections represent actual new facts, not invented Create/Approve/Ready commands. Correlation carries the unique Portfolio/Fund/Order/Trade identity, immutable submission identity and broker order ID from acknowledgment. Broker reference preservation is an interface requirement; a new broker-wide recovery codec/history implementation is deferred.

## 8. Initial broker acknowledgment and busy lifetime

The required broker submission receipt has **two definitive outcomes**:

| Definitive outcome | Required evidence and action |
| --- | --- |
| Broker-confirmed acceptance for asynchronous processing | Correlated acknowledgment with broker order identity and submitted request identity; retain pending exposure, finalize the submission and release busy after the call completes |
| Definitive refusal: no order processing started | Correlated refusal proving no processing began; release only the proven-unsubmitted hold, consume the intent and do not retry |

A pre-dispatch actor rejection makes zero broker calls and is reported separately. A local SDK enqueue, successful socket write, existing `AcceptedForDispatch` value or internal command Guid acknowledgment does **not** prove broker acceptance. The present receipt contract needs a qualified boundary before it can satisfy this design. Emulator qualification must demonstrate the actual acceptance source; no claim about live IBKR acknowledgment follows from an emulator test.

Missing acknowledgment, transport loss, cancellation or contradictory evidence is **unresolved local knowledge**, not a third definitive broker outcome and not a refusal. Retain the full hold, quarantine new openings and request reconciliation outside the direct invocation. Never call the broker again merely because the caller timed out. Observations may precede the receipt; the actor may adopt explicit stronger exposure evidence without taking over lifecycle processing.

### 8.1 Physical lifetime and timeout

Track `Admitted -> Validated -> DispatchStarted -> Returned -> Finalized`. Before `DispatchStarted`, a proven abort uses its own mapped event transition and makes zero calls. After that boundary, an exception is unresolved unless a qualified acknowledgment proves an outcome.

Use independent monotonic soft/stall deadlines, published and tested before enabling the profile. A watchdog sets readiness fences and reports a stall; it cannot mutate business holds, clear the cell, force-unlock busy or start another broker call. Cancellation is advisory. A still-running physical call remains busy even if its caller stopped waiting. A returned unresolved call can finalize locally and release its physical cell, but readiness/holds continue blocking conflicting submissions.

A replacement host must exclude the old owner and consume qualified reconciliation evidence before arming. If exclusion, outcome or coverage cannot be proven, remain unavailable. No hidden adapter/client retry loops are allowed. Neither elapsed time nor process termination proves that an already transmitted order was refused.

## 9. Independent lifecycle and control boundary

Broker/order owners independently process acknowledgment observations, executions, fills, commissions, positions and financial lifecycle events. They update Portfolio/Fund state and prepared exposure evidence. There is no callback required into the completed submission invocation. The risk actor adopts current evidence only for holds, readiness and future authorizations.

Market processing remains lossless and ordered; only competing submission attempts are lossy. Controls immediately fence new admission and follow the ordinary owned command/event path for business changes. Dropped requests are never retained or replayed. Generation of a later genuinely fresh close intent belongs to existing position/strategy ownership; no heartbeat, close latch, retry scheduler, cancellation policy or broker lifecycle redesign is implemented by this submission phase.

## 10. Asynchronous risk history and separate broker durability

Only this execution profile changes the default pre-effect persistence ordering. Commands apply private reservation/outcome facts through `state.Update`/`Apply`; a bounded writer later commits exact ordered facts with owner generation, sequence, event identity and hashes. Ordinary public source events/projectors run only after commit. Command-ID acknowledgment, broker acceptance and committed history remain distinct.

Reserve bounded slots and bytes for admission, abort and result envelopes before dispatch, including protected resource capacity for supported caller-supplied closes. No awaited SQL, NATS acknowledgment, fsync or journal flush occurs in producer, actor or result finalization. On background failure retain facts/holds, stop new openings before capacity runs out and expose lag. The writer may retry persistence idempotently; it never retries the broker effect or mutates the actor state directly.

**A crash can lose the unflushed risk/authorization tail.** A memory buffer is not a durable outbox. SQL recovery cannot recreate evidence that never persisted; preserve missing-evidence status rather than inventing approval timestamps or candidate values.

This risk-history tradeoff is **not proof of broker intent/acknowledgment durability**. The separately owned broker subsystem's event-sourced acknowledgment, reconnect and reconciliation contract remains required and deferred. Its storage behavior is measured separately and may add latency inside the broker boundary. Do not claim zero SQL for that external subsystem; the zero-SQL guarantee covers this submission producer/actor/finalization and adapter preflight, with no disguised persistence prerequisite. If a proposed risk implementation requires a pre-dispatch durable append, it is a different profile and fails this design's cache-only gate.

## 11. Startup and crash recovery safeguards

Infrastructure constructs the actor disarmed. After coordinated bootstrap, `StartApplication` prepares committed Portfolio/Fund grants, allocator blocks, policy/cohort/feed readiness, exclusive lane ownership and current broker/account evidence. No business work runs in actor construction or infrastructure startup. Existing financial grant/ledger writes retain their normal durable transactions and shared-writer fences.

Restart uses keyed own-stream snapshots/tails, never a global event scan, to restore durable submission facts. Discard old process ID pools; prewarm fresh allocator capacity. Never replay broker effects or dropped candidates. An unresolved old submission keeps its grant encumbered and blocks conflicting new orders, regardless of a changed request/owner ID.

### 11.1 Recovery dependency, not new broker lifecycle work

This phase consumes an explicit prepared reconciliation-evidence contract from the broker owner: account/lane and owner generation, known submission correlation/status, current working/position exposure, coverage and completion fence, outstanding uncertainties, and whether the prior submitter can still produce an effect. Receiving it is an ordinary mapped command with guards; it is not a broker query inside submission.

Test known submissions, lost acknowledgment and missing local tails using contract fixtures. A mock can prove actor behavior, not real broker coverage. The present known-ID reconcile API and position snapshot alone cannot prove discovery of an accepted order whose local identity was lost. The user subsequently authorized the minimum emulator recovery capability. `CaptureSubmissionRecoveryAsync` supplies a bounded atomic full-history read, durable submission epochs and original submission correlation; the acknowledged submission port enforces the epoch, and off-path flat ownership release supports rollback. General live-provider discovery/reconnect, fill/fee repair and a broader broker lifecycle redesign remain deferred. Full actor history/live/financial recovery still requires integration tests; no new broad `IBrokerExecutionRecovery` engine is implied.

Without independently qualified broker coverage, the actor remains disarmed after an ambiguous crash. Record this as an integration prerequisite, rather than claiming recovery complete from mock tests or silently expanding scope. Existing qualified provider capabilities may be reused with evidence. Full integrated readiness is separate from submission-component qualification.

## 12. ES/Daily profile and unchanged strategies

Publish a new opt-in, emulator-only execution profile, disabled by default. Bind exact account/environment, Portfolio/Fund, all four existing strategy versions, ES/Daily, one contract including pending exposure, grant/generation, source freshness, physical-call deadlines, async result capacity and required reconciliation/acknowledgment contract versions. Include the allocator prewarm/low-watermark/standby/closing-reserve fields from §7.1. Missing new fields fail validation instead of silently changing historical sets.

The [four-strategy construction guide](ES-Daily-Four-Strategy-Construction-Guide-v1.0.md) remains authoritative: no changes to entries, H2, morning guards, morning bearish ATR ≥10/$2,000 peak drawdown, targets, trailing stops or flatten times. No old logistic/HMM filter is reintroduced.

Old/new submission routes are mutually exclusive. Shadowing does not spend risk or call a broker. Activation/rollback require disarm, drain, ownership exclusion and reconciliation; no fallback chain bypasses a busy/unknown outcome. This document authorizes no operational activation.

## 13. Acceptance and consistency gates

| Review area | Resolution and required proof |
| --- | --- |
| Existing allocator reuse | Existing 100-ID authority plus additive prewarm/refill/Try APIs; test concurrent legacy/lane/process consumers, disjoint slices, refill races/failure, startup, rollover, exhaustion, Int32 overflow and burned remainders |
| Complete zero-SQL boundary | Poison producer, handler, request factory, allocator fallback, adapter preflight and finalization; count actual provider commands/commits through outcome. A deliberately injected prohibited call must fail. Tag independent background work and broker-internal persistence separately |
| Drop-on-busy | Actual ingress callback tests with synchronously blocking and asynchronously pending brokers; one active cell, immediate competitors dropped, no post-release replay. Busy continues through acknowledgment and finalization |
| One acknowledged broker call | Count facade and underlying dispatches; early SDK/local enqueue cannot complete success or release busy; correlated acceptance succeeds, definitive refusal proves no processing, missing acknowledgment stays unresolved with no retry. Internal Guid ACK cannot escape as the broker receipt |
| Portfolio/Fund ownership | Pure compute/guard parity and own-state event application; shared grant writers cannot double-spend, stale evidence cannot release new holds, expiry/death do not free capital, observed/local usage transfers once |
| Scope and crash safeguards | Restore own snapshots, burn IDs, retain unknown holds, require supplied qualified evidence before rearm. Distinguish contract/mocked tests from real broker coverage; no new lifecycle/history engine |
| Risk vs broker durability | Risk-tail-loss fault tests and truthful committed-event ordering; separately document broker durability dependency. Neither asynchronous risk history nor an accepted order proves broker crash recovery |
| Actor conventions | Exact command maps, typed context, explicit producer-frozen evidence, pure models, one owned state, `state.Update`/`Apply`, supervised same-actor effect and scoped runtime exception to default durable-before-effect processing |

For each of the four genuine strategy decisions, verify a new opening submission and a separately supplied closing submission through the new actor, one acknowledged call each. Reuse unchanged full emulator open/close, financial, fill and lifecycle regressions where available; report their provenance. Creating new lifecycle machinery is outside this phase. An accepted order is not proof of a fill or full close.

Measure candidate receipt -> producer freeze -> gate -> worker -> risk -> ID consumption -> request -> broker entry, then broker acknowledgment/return, finalization, background persistence and fills separately. Report candidate-to-entry and gate-to-entry, allocations/GC, maxima, busy drops and backlog. The initial warmed **p99 ≤250 microseconds gate-to-broker-entry** target remains proposed, not measured. Include producer cost visibly and set a candidate-to-entry budget in P0. At least 10,000 approved synthetic submissions across four policies must be labelled separately from real emulator/recorded-burst runs; cheap rejections must not dilute percentiles.

Recorded burst tests preserve every upstream tick and source order while counting intentionally dropped execution attempts. No paid data, live orders or on-hold backtesting controllers are needed for qualification.

## 14. Verified design boundary

The design specifies one Portfolio/Fund-owned actor, prepared memory, existing allocator blocks, immediate busy drops and one broker-acknowledged submission call. SQL-backed preparation and asynchronous risk history remain outside the direct workflow. Initial acknowledgment is required; fills and broker lifecycle are independent/deferred. These are design requirements, not implemented or runtime-qualified guarantees.
