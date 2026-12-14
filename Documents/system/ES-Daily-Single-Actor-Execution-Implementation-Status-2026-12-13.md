# ES/Daily single-actor execution implementation status

**Date:** 13 December 2026  
**Status:** Implementation continuing, unregistered and inactive. The user accepted the early latency result on 13 December 2026 and retained 250 µs as an optimization target, rather than a completion blocker. Original broker recovery blocker cleared for the isolated emulator. Full P0–P11 implementation/qualification is not complete.

## Authorized scope

The user authorized the minimum broker recovery capability and continued implementation of design v0.3 / plan v1.1. This adds an off-path emulator recovery read and old-submitter fence, not a replacement fill/cancel/commission lifecycle. No live orders, paid data, Development activation, backtesting restart, parameter assignments, database-history rewrites, commits or pushes occurred.

Verified toolchain: SDK 11.0.101, runtime 11.0.1, net11.0/C# 14. Pre-implementation design/plan SHA256 values were respectively `51DA9BAA5F17953D5092D92EABE28DA2CE5E3EA6C0628401339F82F53E32752B` and `667AE1510A2468B699B04E3546D3A22A53ADDD4E9BFF1C379CDAB1E378F39E32`.

## Minimum broker recovery implemented

The application and framework broker ports now expose explicit acknowledged submission and `CaptureSubmissionRecoveryAsync`. Unsupported providers fail closed by default; no live provider is qualified.

The emulator captures complete retained account order/observation history, including published closed trades and original Portfolio/Fund/Order/Trade/decision/consumption/grant identities. It does not require the caller to know order IDs and does not use the publication resume cursor as a history query. It returns broker commit and source watermarks with a coherent account snapshot.

Recovery advances a durable submission epoch under the ledger's existing transaction/lock. Old acknowledged-submission epochs cannot create orders. Legacy placement cannot bypass an exclusive epoch, although known operation receipts retain their original outcome. Caller-supplied recovery operation IDs make a lost fence reply recoverable without advancing the epoch again. Persist the recovery request off-path before use.

Explicit off-path ownership release supports rollback only with no working/replay orders or positions. The epoch is never rewound and old acknowledged submitters remain fenced. The normal legacy path is unchanged until this opt-in recovery API is invoked.

Acknowledged submission commits correlation and actual broker acceptance together. A deliberately lost acknowledgment preserves the accepted order and raises unresolved communication; it does not turn acceptance into refusal or trigger another placement. Deferred replay enqueueing cannot be returned as an acknowledged submission success.

Existing histories are retained. Invalid coverage, record limits, pending delayed replay and legacy historical-repair/quarantine cases fail visibly rather than return truncated or guessed recovery. The minimum isolated-emulator capability does not qualify those repaired ledgers, live-provider reconnects or a complete actor history/live/financial recovery bridge. Those integrated gates remain pending.

## Single-actor core implemented

`EsDailyTradeExecutionCommandActor` is an opt-in Portfolio-owned CommandActor with typed context, finite parse/validation/receive maps, concrete command extensions, pure model decisions and one authoritative `EsDailyTradeExecutionCommandState`. State changes use private source events through `state.Update`/`Apply`. Numeric MessagePack keys and explicit serialization constructors are covered by wire tests. Existing actor convention tests now include the new actor/contracts.

Infrastructure starts a dedicated waiting worker and acquires an exclusive lane file lock; it does not arm the actor. Bootstrap/business activation plus host-only prepared control are required. External outcome/control commands are rejected. The generic SQL/audit command pipeline is not called by this scoped ingress; all other actors retain their default pipeline.

An atomic gate admits one active cell. Competitors drop immediately, including while a synchronous broker call blocks or a soft deadline has passed. A deadline cannot release a still-running physical invocation. The actor invokes the distinct acknowledged broker method once and verifies correlation. Accepted/refused receipts, local rejection and unresolved local knowledge remain distinct; fills are not submission completion. Generic command Guid acknowledgments cannot become broker receipts.

The existing allocator's prewarmed pool handles supply cache-only IDs. The Portfolio-owned pure risk calculation and admission run before IDs are consumed. Partial ID acquisitions are burned; no rejected policy calculation consumes an ID. Shared input objects do not cause redundant recomputation of the same requirement hash. No allocator fallback, SQL query, source commit or journal flush is awaited by this actor's direct path. These are component-level properties, not completed real-provider SQL-counter qualification.

The factory fixes ES/Daily, the grant's exact contract, one contract, multiplier 50 and tick 0.25. The grant's conservative envelope supplies broker capital/loss amounts. State retains pending/unknown holds, consumed keys and explicit normalized exposure evidence. Actor component tests still use synthetic grants. Real PostgreSQL standing-grant issuance and retirement now have separate integration coverage; actual published-policy preparation, complete policy parity and host wiring remain pending. The core is not trading-ready.

A bounded volatile source buffer has caller-supervised background serialization/commit callbacks, truthful durable-fence reporting, retry/backpressure and cancellation-safe retention of the pending batch. It reserves slots and a maximum serialized-byte budget. The new keyed SQL repository commits each batch atomically, verifies business identity after a lost commit reply, and stores checkpoints every 32 source revisions using writer-owned replay state. A committed-publication callback follows commit and must deduplicate immutable event IDs; full downstream financial/order adoption is still pending.

Before opening admission the actor reserves three closing-output slots and one fresh exposure-output slot. A writer outage blocks openings while allowing that bounded, validated closing path. Invalid close requests retain the reserved ticket. This is one protected close attempt with finite resources, not an unlimited outage guarantee. Closing still requires fresh matched position evidence and cannot bypass pending/unknown submission holds or the busy gate.

OTEL spans preserve the captured parent context and distinguish submission, broker acknowledgment and background source commit. A real Npgsql/provider negative-control test now verifies zero direct-path PostgreSQL operations and separately attributed background source commits, including transaction commit spans. That fixture uses a supplied risk vector; the combined actual-producer/policy/provider matrix and full per-stage qualification remain pending.

## Phase status

| Phase | Current status |
| --- | --- |
| P0 | Source/convention inventory and baseline recorded; minimum emulator recovery prerequisite cleared. Full budgets/capability manifest and performance qualification incomplete |
| P1 | Core contracts, model/state, command handlers and actor maps implemented/tested; complete integration/convention inventory not yet qualified |
| P2 | Allocator pools/refill tested, including PostgreSQL. Durable grant issuance, parent cash/capacity encumbrance, authority/configuration fences and broker-fenced retirement implemented with targeted PostgreSQL coverage. Full published-policy/producer integration, grant renewal/session orchestration and allocator host wiring remain pending |
| P3 | Local actor/worker tests plus a real isolated Core NATS socket subscription: 1,000 competing invalid payloads drop before decoding while one actual emulator acknowledgment is held. Host profile/session registration remains pending |
| P4 | Explicit-input model validates complete Portfolio/Fund scope vectors with the existing capacity model and preserves one closing intent slot; Cache-only producer and mandatory Portfolio-owned evaluator now reuse existing pure stop-risk/sizing calculations, with eight four-policy/version parity cases. Actual publication loading, complete shared-grant policy envelope and exposure-transfer qualification remain pending |
| P5 | Correlated initial acknowledgment, one-call component, deadlines and retained uncertainty tested; complete fault/adapter qualification pending |
| P6 | Bounded buffer, keyed atomic PostgreSQL writer/checkpoints, lost-commit verification and protected close output implemented/tested. Full committed downstream financial/order adoption and host wiring pending |
| P7 | Minimum emulator discovery/fencing and strict checkpoint/tail restore implemented. Actor replacement remains physically disarmed and never replays submissions. Mapped lost-tail normalization/adoption and committed idempotent fence requests implemented; full financial reconciliation, host orchestration and genuine process-crash qualification remain pending |
| P8 | Default assembly discovery now explicitly excludes both opt-in owners and contexts. Parameter publication, actual readiness integration and explicit route cutover remain pending |
| P9 | Four policy-shaped supplied open/close intents reach actual emulator fills and flat positions in isolated component tests. These are test-generated intents and synthetic grants, not genuine strategy-to-ledger end-to-end qualification |
| P10 | Early 10,000-approved-submission Release probe recorded. It uses synthetic grants/broker/storage, not final P10 qualification; 250 µs remains a reported optimization target, explicitly nonblocking per the user |
| P11 | No rollout, 30-minute soak or full acceptance qualification performed |

## Verification and limits

Artifacts are under `.test-results/es-daily-single-actor-implementation/`:

- `portfolio-all-regressions.trx`: 662 Portfolio unit/convention/component regressions passed, excluding the separately selected performance probe.
- `minimum-recovery-all-broker-regressions.trx`: 112 broker regressions passed, including file restart, published closed-trade discovery, lost acknowledgments, lost fence replies, late legacy/epoch fencing and rollback refusal with exposure.
- `sequence-all-regressions.trx`: 33 sequence regressions passed in the prior allocator stage, including real PostgreSQL coexistence. The final update reran these successfully.
- `early-core-release-latency.trx` / `early-core-latency-release.json` / CSV: 10,000 warmed approved submissions spanning all four policy kinds and opening/closing, with a handwritten counting broker's first method statement as the endpoint. No mock-router overhead is included in the corrected measurement.

The initial NSubstitute callback-endpoint measurement was superseded because it included mock-dispatch interception. The corrected baseline was median 213.3 µs / p99 468.3 µs. Removing duplicate risk computation and redundant hashing reduced the recorded result to median 99.6 µs / p99 278.3 µs, still above the proposed 250 µs p99 gate. The latest source/build confirmation measured median 87.5 µs, p99 302.5 µs and maximum 24441.1 µs; `TargetMet` remains false. The latest JSON is authoritative. Maximum latency, raw samples and test/source hashes are retained; a passing benchmark test confirms sample/count invariants, not a passing latency target.

This early test is deliberately a lower-bound component probe: no real financial grants, database writer, actual strategy triggers, raw-tick burst scheduling or broker fill latency. It is not evidence that .NET cannot meet the target or that a Rust rewrite is required. The target must not be silently relaxed or a final P10 qualification claimed.

No regression count here proves full P0–P11 completion, actual strategy-driven full opening/closing, live acknowledgment or complete crash recovery. Existing legacy source/history remains unchanged; the new route is not operationally enabled.

## Remaining gate and continuation

Recorded pooled early core latency is p99 266.2 µs; the 250 µs optimization target is retained. By explicit user instruction, this miss does not pause implementation or block completion. Correctness gates remain mandatory. Financial grant/shared-writer, producer, SQL projection, full recovery, parameter-set, genuine strategy integration and soak work above still needs implementation; it is not described as completed or as a newly discovered broker lifecycle blocker.

Keep the route disabled. Future continuation must preserve one acknowledged call, immediate busy drops, cache-only submission, real Portfolio/Fund authority and conservative unknown holds. Do not use synthetic grants or a passing mock to arm Development. Reuse the existing broad broker lifecycle and preserve the minimum recovery fence on rollback until exposure is demonstrably resolved.

## Continued implementation after accepting the latency result

The grant CommandActor uses the ordinary durable financial command path, exact concrete maps and typed context. Its off-path preparation cache requires a host capability and published-source identity; no actual parameter publisher populates it yet. Issuance uses the same Portfolio financial authority lock, cash encumbrance and capacity usage as existing writers, without fictitious per-order reservations. Withdrawal cannot spend grant-held funding. Authority/configuration replacement requires prior disarm/fencing/reconciliation. Expiry alone never releases the envelope.

Retirement first persists an exact recovery request, then invokes the qualified emulator's off-path history/fence port. A lost fence reply retries the same persisted request. Working orders or positions prevent release; ledger cash must equal the fenced broker cash before financial capacity is released. Original encumbrances/events remain. New financial source readers, history and reconstruction support both issuance and retirement; duplicate projection application is guarded.

Latest completed verification before the broader suite rerun: `portfolio-complete-regressions.trx` has **674 passing unit/convention/component tests**. `standing-grant-postgres.trx` has **6 passing targeted PostgreSQL tests** before the later discovery-boundary assertion/source-reader additions. The first broader financial run passed 186/187 tests after fixing default actor discovery, with the existing UI/NATS query test blocked by unactivated business processing. That test now owns its isolated query actor over real NATS rather than activating trading services or weakening bootstrap. The broader rerun is pending; its earlier failure is retained in the evidence. None of these counts qualifies P0–P11 completion.


## Five additional controlled Release runs — 13 December 2026

The original target is 250 microseconds (0.25 milliseconds), not 250 milliseconds. Five unchanged Release-binary runs used `--no-build --no-restore`, the same benchmark, 1,000 warmup submissions and 10,000 measured approved submissions per run. Each run's JSON, CSV, TRX and log is retained; assembly hashes are recorded. No source, runtime priority, risk, busy-gate, broker acknowledgment or durability behavior changed.

| Run | Median µs | p99 µs | Maximum µs | p99 ≤250 µs |
| --- | ---: | ---: | ---: | --- |
| 1 | 85.9 | 281.9 | 15034.7 | Fail |
| 2 | 84.5 | 262.6 | 10240.1 | Fail |
| 3 | 83.9 | 293.9 | 6734.9 | Fail |
| 4 | 84.7 | 253.0 | 7716.0 | Fail |
| 5 | 84.7 | 218.1 | 4508.2 | Pass |

One of five runs passed the original target. The pooled 50,000 measured samples have p99 266.200 µs; 98.762% were within 250 µs. This demonstrates an individual passing run, not consistent qualification. All five benchmark count/acceptance/no-drop assertions passed. Every run also satisfies a literal 250 ms p99 limit, which is 1,000 times looser than the original goal.

Evidence: `.test-results/es-daily-single-actor-implementation/latency-five-runs-20261213-105033/five-run-summary.json`. The shared `early-core-latency-release.json` now contains run 5, not the aggregate or the worst result. Full financial, strategy, provider-SQL and P10/soak qualification remain incomplete; no new route or live trading was activated.

## Subsequent correctness and integration work

The five-run table above records an earlier binary. A later 10,000-submission component probe after input-freezing and callback-lifetime changes measured median **118.9 µs**, p99 **615.3 µs**, maximum **3864.4 µs**, with zero busy drops. It passed count/outcome assertions and missed the retained 250 µs optimization target. That probe predates the mandatory policy-evaluator addition and is not a current full-path qualification.

`EsDailySubmissionRecoveryStore` now commits the exact fence request under the ordinary financial authority lock, keyed by grant/old epoch, before calling the qualified emulator. Actual PostgreSQL/emulator tests inject both a lost SQL commit reply and a lost broker fence reply. Retry reuses the same persisted recovery ID, never submits an order and leaves parent cash/capacity encumbered. This off-path repository still requires host-side exclusion of the old physical submitter; it is not automatic session/recovery orchestration.

Closing state application now agrees with the model: disarming blocks openings while permitting an independently validated closing reservation. Its checkpoint/tail regression proves replay retains that close without arming the actor.

The actor requires an explicit Portfolio-owned risk evaluator. The new prepared adapter calls the existing pure `RiskEvaluator`, `EsDailyStopRiskModel`, `RiskSizingModel` and emulator funding calculation. The cache-only producer supplies frozen candidate inputs without allocating business IDs or approving itself. Authority, risk budget and published policy come from host preparation, not the message's claimed authority. Calculated requirements replace claimed independent vectors before admission. The adapter binds exact contract, quantity, price, decision, policy, source ordinal, generation and bounded calculation payload. Eight actual-composer cases cover the four policies at graph versions 1 and 2, matching existing risk outputs and rejecting tightened stops, changed prices, wrong generations and an insufficient owning budget. Published source IDs in these calculation fixtures are controlled evidence; they do not qualify actual publisher/assignment loading.

`EsDailyExecutionNatsSubscription` calls the actor directly from the Core NATS socket callback, with no subscription channel or actor mailbox. A real isolated NATS test holds one actual emulator acknowledgment and publishes 1,000 invalid competing payloads: all drop while busy and none deserialize. Publishing the same invalid payload when idle increments the malformed-input count, proving the decoding negative control. Exactly one emulator placement occurs. Transport origin/trace metadata is read only after admission.

Latest completed evidence at this update:

- `standing-grant-postgres.trx`: **9 passed**, including real PostgreSQL source/grant/recovery, actual NATS drop-before-decode, real provider SQL/commit negative controls and separate background source persistence. This SQL fixture deliberately supplies its risk vector.
- `published-risk-parity.trx`: **8 passed**, including the cache producer and prepared actual risk calculator across all four strategies and both graph versions.
- `portfolio-complete-regressions.trx`: **685 passed** before the latest two policy-rejection tests; the new broader rerun is in progress.
- `financial-and-execution-integration.trx`: **187 passed** at the earlier financial integration checkpoint.
- `parameter-profile-regressions.trx`: **234 passed** at the earlier parameter/profile checkpoint.

These are complementary tests, not a claim that a single genuine strategy-to-financial-lifecycle route is complete. P2/P4/P6/P7/P8 host/publication/adoption integration, genuine P9 strategy round-trips, process-kill qualification and the P11 soak remain pending. The profile remains disabled and unassigned; no Development activation, backtesting or live orders occurred.
