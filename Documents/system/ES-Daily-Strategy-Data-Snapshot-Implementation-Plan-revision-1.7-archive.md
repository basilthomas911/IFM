# ES Daily immutable strategy snapshots and shared C# workflow — implementation plan

**Revision:** 1.7 — shared serialized ITI/price dispatcher, independent exits and four-strategy research verification.  
**Status:** SP00–SP10, SP14 and SP15 are accepted for their declared scopes: **13/20 packages, 65%**. All 499 current-workflow component sessions and the 428 comparable legacy trades are verified economically/discretely; the owned research route and actual PostgreSQL audit are now qualified on one authentic Morning Bull profitable case. Strict numeric parity remains false for 20 one-ULP threshold fields across 16 sessions. Full historical intermediate parity, financial readiness/lifecycles, feed/UI and rollout gates remain open. See current checkpoint §49; §48 remains the preserved corpus checkpoint.  
**Controlling specification:** [ES Daily snapshot specification, revision 1.3](ES-Daily-Strategy-Data-Snapshot-Specification-v1.md), SHA-256 `213879dc6a2d4e8615920a75c7eb1f84fdfe260a3eaa9b97e0bbc9b52381f2cf`.  
**Design:** [ES Daily snapshot design, revision 1.4](ES-Daily-Strategy-Data-Snapshot-Draft-Design-v0.1.md), SHA-256 `72d9d895856b24f878142d7505dec6c1743c985a1263ad81971571694e07464d`.  
**Publication boundary:** The current user instruction authorizes isolated research implementation, builds, focused checks, legacy reproduction and four-strategy comparison using subagents. Preserve DR1, SB1, legacy originals and all existing candidate evidence. Development and financial lifecycle tests remain stopped. This does not authorize financial startup/submission, live rollout, commit or push. Earlier documentation-only publication boundaries remain historical records.

**Revision 1.7 governing change:** Implement and qualify SRC-09–12 with one shared bounded volatile dispatcher for both source kinds, immutable capture before enqueue, one four-target batch in flight, full-key deduplication, no retry/replay and independent raw financial/exit handling. Reuse the same primitive in normal ingress and research, with the deterministic research row barrier explicitly distinguished from live financial intake. No shadow emission flag may suppress a normal price observation without actual ITI publication evidence. Reuse exact compatible source/data/policy proofs; seal new Contracts/Core/runtime references before final four-session verification. Preserve earlier direct-loop runs as component evidence only, not proof of the new dispatcher. Compare native source events and exact entry/exit rows, prices, costs and extrema; coincident P&L cannot pass a changed trade path. Preserve [revision 1.6](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-1.6-archive.md), SHA-256 `9ca81ac31882fc96d544049a0d61b768f8324b60a212c84516de17cf1fa40c0f`. Overall accepted package count remains 12/20 (60%); no Development or financial lifecycle run is authorized.

**Revision 1.6 governing change:** The user approved ITI plus price observations as in legacy research. Implement the [approved source-trigger work](ES-Daily-Strategy-Data-Snapshot-Research-Trigger-Decision-v1.md) under specification SRC-04–08: every raw observation updates native facts; every actual ITI is retained; additional first-crossing observations enter the same four-target/five-operator C# route, without upstream eligibility or retrospective entries. Reuse the normal pure source extractor and exact genuine extension semantics. Qualified component evidence remains scoped to its captured code; requalify affected source/identity/transport bindings and record their new hashes without rerunning unrelated suites. First prove the actual December 4 crossing, then four full diagnostic sessions with independent candidate/trade comparison, then the declared complete corpus and research ownership gates. No source cadence/band or economic rule is fitted to expected outputs. Preserve [revision 1.5](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-1.5-archive.md), SHA-256 `538d69d71d89da5989ed50f4a6e62f3404c88a3eace8151ba14c7f00eca7c66b`. Overall acceptance remains 12/20 (60%) until package gates pass; extension work is not an automatic new acceptance. All subsequent financial/feed/UI/performance/rollout steps remain listed in the research companion, with the existing stops intact.

**Revision 1.5 governing change:** The [research-first execution plan and subsequent delivery sequence](ES-Daily-Strategy-Data-Snapshot-Research-Parity-Execution-Plan-v1.md) is a controlling part of this implementation plan. Complete its R0–R7 stages for Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension before returning to F3/F4. This supersedes earlier Morning-Bull-first restrictions for **research** implementation/comparison only; the Morning Bull gate still controls financial lifecycle expansion. F3 broker/native financial readiness is not a research prerequisite. No copied strategy algorithm, fitted expected output, fabricated financial authority, synthetic historical calibration or silently changed economic model is permitted. Work packages remain SP00–SP19, with **13/20 accepted (65%) following the declared-scope SP15 acceptance in section 49**; the research stages refine SP11b/SP14/SP15 and do not add acceptance. Preserve the prior plan in the [revision 1.4 archive](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-1.4-archive.md), SHA-256 `39502420463eb14c1ac444d41323bd3c469ae96756ada8299feafd8324dde64d`. Design 1.2/specification 1.1 economic and behavioral requirements remain unchanged.

**Revision 1.1 changes:** Closes all four plan-review findings. Adds SP11a bootstrap packaging before SP10, SP11b shared qualification and SP11c final lifecycle freeze; stages SP09 supervision/control with explicit W05/W10a and pinned SDK/NATS-work dispositions; adds SP13r regressions after the first profitable Morning Bull lifecycle and before the remaining seven; and specifies immutable package transitions, evidence invalidation and same-build matrix acceptance. There are still twenty work packages; suffixed stages refine execution order without adding parallel strategy implementations. Design revision 1.2 and specification revision 1.1 are unchanged. All packages/stages were NotStarted at publication; §9 records subsequent read-only assessment progress.

**Revision 1.3 governing change:** Addresses all six revision 1.2 review clarifications: fixed minimal dependencies; exact capture/source/financial ordering; an executable versioned first-case contract; explicit persistence/I/O placement; a bounded regression/rerun matrix; and proportionate latency measurement. Morning Bull profit is first. Its fresh-state repeat and focused safety/durability checkpoint precede Morning Bull loss. Only after Morning Bull is proven may the remaining work on Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension be completed and financially qualified. Existing accepted all-four component evidence remains preserved; it does not prove their full financial lifecycles. Section 2 and the revised §6 rules govern sequencing over conflicting historical entries. No financial, isolation, genuine-origin or independent-oracle safeguard is waived. Preserve the preceding plan in the [revision 1.2 archive](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-1.2-archive.md), alongside the [revision 1.1 archive](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-1.1-archive.md).

**Revision 1.4 governing clarifications:** (1) Before Morning Bull loss, qualify only the Morning Bull overlap boundary using compatible existing afternoon-policy/component evidence; defer the remaining morning/afternoon combinations until after Morning Bull proof. (2) Record and proceed with routine dependency dispositions within the agreed scope; escalate only changes to strategy behavior, financial guarantees, isolation or first-case scope. The explicit lifecycle-test stop remains in force. (3) Verify preservation of both DR1 and SB1 against their existing frozen source/package/configuration manifests at package acceptance and final qualification; never regenerate a baseline to conceal a mismatch. These clarifications govern conflicting older scheduling/checkpoint wording. Revision 1.3 is preserved byte-for-byte in the [revision 1.3 archive](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-1.3-archive.md). No application code changes, builds, tests or startup accompany this revision.

**Specification boundary:** Design 1.2 and specification 1.1 remain the economic/behavioral requirements. This revision changes implementation sequencing and harness responsibilities. Any necessary contract clarification must be recorded against those requirements before its implementation; this plan does not silently waive an incompatible requirement. Existing SP identifiers and acceptance scopes remain intact: **12/20 accepted (60%)**, first Morning Bull profitable full lifecycle **not yet qualified**.

## 1. Objective, constraints and terminology

Implement the same C# strategy workflow in Development and isolated backtesting, using unconditional immutable per-target snapshots instead of session-owner eligibility and hidden economic data reads. During healthy operation every distinct received ES/Daily ITI trigger attempts four snapshots and twenty explained operator decisions. Financial submission is a separately controlled effect after actual strategy decisions; only real owner receipts prove it occurred.

The following constraints apply to every package:

- Preserve DR1 and SB1 as immutable evidence. Work in an isolated candidate with separately owned source, build/output, configuration, resources and reference identity; never repurpose the DR1 directories or mutate their files.
- Keep best-effort realtime evaluation. Missing entries/partial reporting during failure are acceptable and visible. Do not add strategy replay, durable stale-entry work, restart completion or persistence-before-evaluation admission.
- Keep immutable snapshots and canonical decisions. Missing business data remains a captured fact, not a constructor, serializer, activation or dispatch gate. Technical encoding/routing failures are reported as technical failures.
- Preserve current financial-owner durability/recovery for already durable financial operations. Strategy projection/recovery cannot create entries, replay eligibility or issue financial commands. New broker/exit resilience remains deferred.
- Preserve original policies, numeric behavior and research evidence. No loosened trade filters, fabricated readiness/approval, altered expected results, substituted fills or test-only strategy implementation.
- Treat source integration, supplied-snapshot decisions, research comparison and full financial lifecycle as distinct claims with distinct gates. A pass in one is not evidence for another.

`SP` means **Snapshot Plan work package**. SP00–SP19 belong to this plan and do not renumber or claim completion of the older backtesting W00–W13 work packages. The existing [broader harness plan](Application-Backtesting-Data-Driven-Development-Parity-Implementation-Plan-v1.md) remains a source of reusable infrastructure/evidence, subject to compatibility review. Dependencies below are finish-to-start acceptance dependencies unless a package explicitly permits an earlier contract/stub deliverable. This plan grants no authority to start the packages during the present documentation task.

## 2. Revised delivery order — four-strategy research parity first

### 2.0 Current research priority

Execute the controlling [R0–R7 research plan](ES-Daily-Strategy-Data-Snapshot-Research-Parity-Execution-Plan-v1.md) now: reproduce the independent legacy baseline, complete causal historical snapshots, invoke the same C# five-operator workflow, model research execution explicitly, compare trades and first divergences, and deliver a reproducible all-four command. Its final section lists every subsequent implementation stage. Research-only execution is authorized; Development and financial lifecycle tests stay stopped. Missing historical inputs or economic/strategy differences are specific comparison blockers, not permission to change expected results or build unrelated financial infrastructure.

### 2.1 Three deliberately separate harness layers

| Layer | Purpose and required execution | Dependencies kept outside this layer |
|---|---|---|
| A — Shared strategy decisions | Supply immutable, declared snapshots to the same C# entry route, five operators and group resolution used by the candidate Development composition. Record all four targets and all five outcomes/explanations. | Native feed replay, history downloads, broad application startup, UI windows and broker connectivity. Collector mode cannot claim a submitted trade. |
| B — One real financial lifecycle | Layer A plus actual isolated single actor, existing emulator, financial ledger, required execution/protection owners and a small declared execution tape. Prove Morning Bull profit open, fill, protected position, genuine exit condition, close, reconciliation and supported financial reload. | Full-day/1710-record replay, all live market-data services, full research training, UI parity and whole-database archival benchmarks. Any additional dependency requires the specific evidence and disposition in §2.7; a general host requirement is insufficient. |
| C — Independent integration qualification | Real download/preparation/feed startup, native APIs, full replay, transport/resource fault tests, archive recovery, UI, research parity and wider performance tests. | This suite must not become the default inner loop for a supplied-snapshot strategy edit. Relevant affected safety checks still apply to changed infrastructure. |

A component test, a Layer A decision, a Layer B trade and a Layer C infrastructure result are different claims. In particular, the 84,796 source-verifier assertions are repeated offline checks across recorded data, not per-signal strategy conditions and not proof of trading latency.

### 2.2 Minimal execution contract

`declared/current facts -> immutable per-ITI snapshot -> same five C# operators -> proposed order -> single actor -> durable broker handoff -> fills/position/protection/close`

- Prepare immutable configuration/calibration/history once; reuse by its qualified identity. Keep it separate from fresh mutable account, order, position, journal and consumption state. Do not rerun six months of preparation or import all prior sessions merely to execute supplied snapshots.
- Capture an immutable snapshot for every received trigger without eligibility validation. Missing data remains explicit. All five operators report their decisions, including explained blocked/not-executed outcomes; no session-owner approval precedes the pipeline.
- Evaluate solely from the snapshot and explicit prior context through the existing shared C# implementation. No alternate harness formula, controller-selected trade or result-derived input is allowed.
- Keep a single logical clock, explicit original-source versus logical-UTC coordinates and one clearly owned lifecycle. Use existing owner APIs and supported adapters rather than reconstructing unrelated host services.
- Strategy/audit publication is best effort and bounded, with no strategy replay or durable stale-entry queue. PostgreSQL read-model catch-up, UI polling, archive creation and file-proof generation are outside strategy computation. Preserve the required snapshot-bearing decision events and explain recording failures. Actual financial handoff retains its required durable recording, ownership and idempotent recovery boundaries.
- Read genuine financial observation/authority once for the trigger through the existing financial owner/publication path. The single actor independently protects current exposure, pending submissions, capacity and financial identities at handoff. Never relabel authored authority as an observed account/grant.
- Keep exit/protection processing independent of entry evaluation and presentation. Preserve existing supported financial recovery. New guaranteed outage-safe exit behavior remains deferred to the separate risk-manager design; do not claim it from a happy test.

### 2.3 Financial critical path and concrete exit gates — after research

| Step | Work and reusable evidence | Exit gate before progressing |
|---|---|---|
| F0 — Freeze the reduced scope | Inventory the current candidate changes/components; preserve DR1/SB1 and all existing evidence. Select only the dependencies consumed by the first case. Classify each remaining blocker as core strategy, financial safety, or independent integration. | Reviewed dependency list and exact same-C# owner/reference set; no blanket whole-host prerequisite. No rebuild solely for this planning revision. |
| F1 — Close the input/financial contracts | Distinguish pre-run immutable template data from the final snapshot captured at the trigger. Bind genuine source origin after its acknowledgement only where the existing protection owner requires it; never infer raw ordinal = native ordinal. Reuse normal financial publication for actual scope/deployment/account authority and actual publication bounds. Specify exact TIM03 mapping and field provenance. | Named, testable ports and exact required fields; missing information remains missing. No fake Ready, fabricated grant, substituted authority or hidden economic lookup. Raise a concrete design issue if the minimal route cannot satisfy the normal handoff. |
| F2 — Prove direct shared workflow execution | Reuse accepted supplied-snapshot evidence; run only affected focused checks when implementation is later authorized. Verify the Morning Bull entry data through the same four-target/five-operator entry and actual handoff preparation. Keep the independent expected outcome separate. | Definitive operator outcomes and explanations; correct selected strategy/order/protection intent; no technical configuration stop disguised as valid No Trade. No financial trade claimed yet. |
| F3 — Package the minimal executable case | Freeze the actual consumed C# workflow, single actor, emulator/ledger, clock, execution/protection adapter, case, costs, oracle and relevant schema/configuration. Prepare fresh trading state with reusable immutable preparation. A small tape supplies actual execution/protection inputs, not fabricated fills. | Applicable isolation, financial identity, capacity/reservation, clock, real-source/protection and stop/retention checks pass for that package. First-case latency instrumentation is included. Produce a concrete readiness report; trade-dependent claims remain pending. |
| F4 — First Morning Bull profit | ONLY after explicit authorization lifts the current lifecycle stop, execute one full lifecycle. Verify real submission/acceptance, opening fill, position, protection, actual exit trigger, closing fill, accounting, flat account and supported durable readback. | Independently expected versus observed results agree, no extra orders/effects, no pending/unconfirmed obligations and actual owners safely joined. An open-and-close proof is mandatory; green decisions alone are insufficient. |
| F5 — Repeat and first-case regression checkpoint | Repeat that case with fresh trading state and reused preparation. Run the applicable focused overlap, cancellation, interrupted-run/financial-reload and duplicate-prevention checks in separate owned attempts, without strategy replay. Measure actual stage costs. | Reproducibility, financial durability and affected safety regressions accepted. No forced closing fill, fabricated reconciliation or destructive cleanup of unresolved exposure. Only then expand to Morning Bull loss. |

**Current execution stop:** F0–F5 are a revised plan, not new execution authorization. Development and lifecycle tests stay stopped. Before F4, present the frozen package/readiness report and request explicit release of the standing lifecycle-test stop. Do not ask for that release while unrelated integration work is being used to conceal an unresolved core/financial blocker.

### 2.4 First-case inputs and acceptance evidence

The first case must declare the contract/session/timezone, ITI time and horizon, complete typed market/strategy/configuration inputs, actual runtime binding rules, starting capital, $50,000-per-contract capital rule, quantity, tick value, commission/slippage, entry/exit mechanism and original protection capability. Historical dated contracts are explicit case data, not a hardcoded live front contract.

Retain the independent Morning Bull profit oracle and its provenance. The currently declared case economics are one contract, entry 6002.25, exit 6010.25, $400 gross, $2 total fees and $398 net; the $100,000 starting-capital version must be explicitly distinguished from the preserved original $50,000-capital fixture. Reconcile these exact versioned inputs during F1/F3. Never rewrite an oracle or choose input prices/configuration from an observed result to obtain a pass.

Evidence must connect trigger/action -> final immutable snapshot -> five operator results -> selected order -> actual single-actor receipt -> broker/emulator orders/fills -> protected position -> actual close -> financial journals/fees/cash -> final flat and supported reload. Maintain source, domain, event-stream, raw/apply/native and financial revisions as distinct typed coordinates. No generic assertion-count total substitutes for this chain.

### 2.5 Existing package crosswalk and deferred sequence

The twenty SP00–SP19 packages are retained. There is no reset of accepted evidence and no new package-completion claim from reorganizing work.

- F0/F1 use SP01–SP04, SP07 and SP11/SP12 as applicable; accepted components are reused subject to actual compatibility.
- F2 uses SP03, SP05–SP10 and the relevant SP11b shared-reference evidence. Requalify only affected decisions/bindings; do not rerun unrelated source/archive/UI suites for every edit.
- F3 is the scoped SP12a -> SP11c -> SP12b financial packaging/readiness path, with applicable SP09 ownership/supervision. Minimal does not mean bypassing financial safeguards or mixing artifacts from incompatible packages.
- F4 is SP13.1. F5 is its fresh-state repeat and applicable SP13r checkpoint. Neither requires blanket acceptance of SP15 research, SP16 full-feed integration or SP17 UI parity.
- After F5: prove Morning Bull loss and close the Morning Bull proof gate (§2.8). Only then complete the remaining work and profit/loss cases for Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension, in that order. Retain a same-runtime final matrix or requalify affected evidence after changes.
- Revision 1.5 puts SP15 legacy research parity first under §2.0. SP04 full source scheduling, SP16 full feed/native startup, SP17 normal UI and the optional Harness Case Editor remain separate tracks; they must not silently expand research or first-financial-case prerequisites. Editor implementation remains a TODO.
- SP18 instrumentation starts with F2/F3. Broader performance/storage qualification and SP19 final acceptance/rollback remain necessary for the eventual claimed release scope. Passing the first case does not authorize rollout or retire these obligations.

The minimum dependency rule is **an exercised requirement with evidence**, not “the complete Development host must start.” If the normal strategy/financial API forces an unrelated service dependency, record the exact call, owning assembly, required data/effect and proposed infrastructure adapter. Resolve that seam without duplicating or weakening strategy decisions.

### 2.6 Latency, simplicity and reporting gates

For the first real lifecycle, record individual stage durations, allocations and synchronous I/O for snapshot capture, each operator, group coordination, actor handoff, durable financial acceptance and emulator/broker response. One lifecycle cannot establish p95/p99. Separate logical trading time from physical runtime and distinguish startup, preparation, UI and archival costs.

Use a separately bounded, nonfinancial same-C# workflow sample for latency distributions: declare sample size, warmup, fresh identities/state, input distribution and percentile method before measurement. These are intentionally injected test inputs, not replay of missed realtime strategy work. Do not submit hundreds of financial trades to obtain percentile samples. Agree measured budgets before asserting low-latency readiness; no performance guarantee is invented here. Minimal stage instrumentation belongs before the first lifecycle; wider benchmarking is later qualification, not an extra blanket F4 prerequisite.

The routine supplied-snapshot path must not wait for history preparation, UI polling, read-model refresh, whole-database archival or per-signal disk manifests. Any retained synchronous cost needs an explicit financial/ownership requirement, named owner and measured cost. Relevant integrity checks stay at their owning boundary; do not repeatedly validate identical business data in every operator.

Report progress by accepted scope and observable milestone: first trade opened/closed, fresh-state repeat, durable reconciliation, remaining concrete blockers and actual latency. Keep offline assertion totals labeled as verification volume. Current accepted work remains **12/20 (60%)**; first profitable Morning Bull full lifecycle remains **NotQualified**. Historical entries below are evidence, not additional prerequisites or present execution authority.

### 2.7 Six clarification contracts

**1 — Fixed dependency boundary.** The first-case allowlist is the actual shared C# entry, five operators, four-target group resolver, normal risk/order handoff, isolated single actor/emulator/financial ledger, logical clock, execution/protection adapter, consumed configuration/reference/data, and the smallest event/audit/storage/transport facilities their actual calls require. F0 records exact classes, bindings, assemblies and package identities. Classify existing machinery as **Reuse** (compatible and consumed), **Simplify** (retain the required port/effect with a smaller infrastructure composition), or **Defer** (unconsumed by this claim). Do not duplicate economic logic. Every proposed addition must name the exact call, data/effect, owning component, reason it is indispensable and focused qualification; record the disposition and proceed when it remains within the agreed scope. Routine infrastructure wiring does not require separate user approval. Escalate before proceeding only when the addition changes strategy behavior, financial guarantees, isolation or the agreed first-case scope; state the exact change and reason. This does not lift the standing lifecycle-test stop. Starting the full Development host is not evidence of shared-code identity.

**2 — Capture and financial ordering.** Freeze reusable inputs before the run; they are not the final per-trigger snapshot. At receipt of each distinct normalized ITI trigger, take the declared source cut through its generating ordinal and capture four immutable strategy-specific snapshots, including actual available financial observation and explicit missing fields. No Ready/eligibility/source-ACK wait may gate snapshot creation or operator reporting. Never refresh or mutate a snapshot after evaluation begins. A deterministic tape may publish genuine source facts before injecting the trigger; preserve actual receipts and distinct raw/apply/native coordinates, never invented native IDs or raw=native aliases. If protection needs an acknowledgement unavailable at capture, retain the absence and identify whether the normal contract supports a later financial proof; do not silently add strategy data or bypass a required decision. Run the five reporting stages and group resolution, then let the normal handoff owner verify current financial authority, exposure, reservations and genuine protection/source proof. A later financial rejection is separately explained; it does not rewrite the snapshot or strategy result.

**3 — Executable fixture contract.** Before F3 readiness, pin a versioned manifest containing exact contract/calendar/timezone/session; trigger identity/time/horizon and source cut; every typed fact/configuration and missing-data status; four-target applicability; normal order type, direction, quantity and price rules; deterministic entry/exit tape and ordering; clock/timer ownership; fill/slippage/fee assumptions; original protection capability and genuine profit-exit trigger; expected receipt relationships and independent journals/cash/position arithmetic. Record unresolved fields as blockers, including any unspecified order type or protection timing; do not guess defaults. The normal owner must generate the close. Never force a fill, close, decision or outcome. Preserve the original $50,000 fixture/oracle; a $100,000 initial-cash case is a separately versioned input/oracle with independent provenance. With the declared one-contract 6002.25-to-6010.25 assumptions, gross $400 less $2 fees gives $398 net and $100,398 final cash for that version. Reconcile all assumptions before execution rather than fitting expectations to observations.

**4 — Persistence and I/O placement.** At owned startup, reuse verified preparation and package identities and perform required integrity checks once. Remove per-trigger temporary disk manifests, repeated package/source hashing, snapshot rereads and whole-database dumps from the decision path; retain targeted validation at the boundary where an actual changed/untrusted input is consumed. Capture once in memory and emit required snapshot-bearing decision events through bounded best-effort recording with visible recording failures and no strategy replay. PostgreSQL projection and UI catch-up are asynchronous, never evaluation/submission admission gates. Preserve durable/idempotent acceptance at the real financial handoff: failure must prevent an unrecorded broker effect or preserve the existing explicitly unresolved financial state for its owner. Retain genuine boundary journals/receipts and supported recovery; do not replace them with file proofs. Archive/hash aggregate evidence after the attempt outside computation. Unrelated entry/audit/UI failures must not gate existing position-protection processing. This plan does not create a new outage-safe exit guarantee.

**5 — Bounded safety and rerun scope.** Use the fixed matrix in §6.2, not every inherited harness scenario. Existing compatible overlap evidence (23 focused checks, §22) is reusable; rerun affected checks when shared owners change, and retain actual package financial-overlap proof as a distinct claim. Before first execution qualify applicable ownership/isolation, financial authority, capacity/reservations, clock and genuine source/protection boundaries. After the first profit, use separate attempts for fresh-state repeat, supported financial reload/reconciliation, duplicate prevention, cancellation/stop and interrupted-run inspection. Do not resume old strategy signals. Unrelated UI/feed/archive suites are not prerequisites. The final same-runtime eight-case matrix remains a later release obligation, distinct from the first Morning Bull milestone.

**6 — Proportionate performance evidence.** Apply §2.6: first-lifecycle stage measurements and I/O, separate bounded nonfinancial distributions, declared budgets and no percentile claim from one trade. Report computation, coordination, financial durability and broker response separately. No broad benchmark or financial-volume target is added to the first-case gate.

### 2.8 Morning Bull proof gate and subsequent expansion

Morning Bull is proven for this milestone only when its first profitable full lifecycle, fresh-state profitable repeat, applicable §6.2 safety/durability checkpoint and authentic loss lifecycle are accepted with exact independent economics, all five explained operator outcomes per target, real single-actor open/close effects, flat final account and supported durable reconciliation. Reuse prepared history and isolate fresh trading state for each attempt. NoTrade or green evidence acceptance alone is not a happy financial lifecycle.

Only after that gate may the other three **financial lifecycle** implementations/qualifications proceed: Morning Bear profit/loss, Afternoon Bull Fade profit/loss, then Afternoon Bear Extension profit/loss. Revision 1.5 explicitly permits and prioritizes research comparison for all four before that financial gate. Keep four-target evaluation/arbitration/reporting in the first financial case; only Morning Bull may produce its qualifying order. Preserve existing all-four component/research work. Final SP13 acceptance still requires eight compatible same-runtime financial lifecycles and the required repeat/checkpoints. No deployment is authorized by either sequence.

## 3. Work-package execution contract

Each package shall maintain: exact requirement IDs and scope; source/configuration/package manifest; named owner; hard dependencies; artifact paths/hashes; focused checks and expected outcomes; actual results; open blockers; reused evidence/invalidation rules; resource/cleanup outcome; and acceptance status. A check described here is future work, not a test already run.

Package acceptance requires reviewable artifacts plus relevant passing gate slices. Missing inputs/unsupported existing contracts are explicit blockers attached to affected claims. Inventory completion can be accepted with an honest missing-data register; it cannot confer the missing runtime/parity qualification. A passing component is not automatically a passing complete application.

## 4. Work packages

### SP00 — Preserve DR1, existing work and the candidate boundary

**Requirements:** SCP, ACC-02/04, APP-06. **Gates:** Q15.isolation foundation; Q11/Q16 reference provenance.

Inventory current changes, active environments, immutable DR1 sources/packages/configuration and prior qualification manifests. Record exact resolved paths, junctions, hashes and ownership; retain existing source modifications without mixing them into an assumed clean reference. Identify an isolated candidate source set and separate output/package paths. Inventory original database/resource ownership without mutating it. Reconcile older work-package evidence as Reusable, NeedsRequalification, SupersededForProfile, or OutOfScope, with reasons; never mark the old full-application work complete from this plan.

The crosswalk shall explicitly include existing W05 ordering and W10a supervision work, the isolated pinned SDK/NATS buffer-limit fixture/fork, and W13 controller/launcher/worker package compatibility. Record actual source revision, produced artifacts, observed prior results and outstanding acceptance independently; this plan assumes none of them has passed. Unfinished applicable obligations transfer to the stages below rather than disappearing with the lighter profile.

**Deliverables/exit:** Baseline/candidate manifest, DR1 and SB1 preservation reports, existing-change disposition register, owned-resource exclusions, older-plan crosswalk and rollback source/package locations. No builds or infrastructure mutations in this first package. Later candidate work must verify both baselines against their existing frozen source/package/configuration manifests before package acceptance. Reuse existing manifests and compatible verification tooling; do not rebuild, rewrite or regenerate either baseline. Missing evidence or a mismatch is an explicit preservation blocker, not an assumed pass.

### SP01 — Inventory actual source, workflow and financial compatibility seams

**Requirements:** RUN, SRC, TIM, FIN, REC, specification §14. **Gates:** Q02.source discovery, Q08 contract/catalog discovery, Q10.financial boundary inventory, Q11 bindings.

Trace actual ES/Daily publication kinds and CommandId/event identity, both detector clocks, raw crossing/extension ordinal availability and exact source-state handles. Identify session/preparation eligibility gates to remove, parameter/cache/provider calls per operator, all relevant source/clock/timer owners, current variant/protection capabilities and effective target risk policies. Trace actual Risk Management-to-submission effects and current durable financial recovery ownership separately. Inventory supported identifier/number types across messages, streams, PostgreSQL and UI/API.

**Deliverables/exit:** Source-to-field and call/effect maps; owner/clock table; exact package/configuration inventory; compatibility/blocker register with required adapter/seam, affected claim and qualification fixture. Missing crossing publication or unsupported fill-bound protection remains a blocker; do not silently change trigger semantics. Read-only investigation cannot by itself pass real source qualification.

### SP02 — Freeze v1 schemas, numeric contracts and independent fixtures

**Requirements:** ID, DAT, NUM, WIRE, APP-01, DEC/RESUL/GRP contract shapes. **Gates:** Q01, Q03.core contract portion, Q08.contract, Q13 ordering contract, Q16 vectors.

Publish exact field/type/status schemas for snapshots and four target projections, command/result/event/group values, prepared manifests and immutable cases. Implement/qualify the specified canonical encoding and opaque identity derivation in the candidate contract layer only after definitions are reviewed. Publish full reviewed bytes/IDs/hashes, lossless JSON representations and version compatibility/upcast rules. Preserve original float bits and decimal/tick values; do not convert economic calculations for convenience. Define source-to-field mappings and unsupported-version/illegal-tuple behavior without requiring populated business fields.

Define case/order/time schema, shared context and stable opportunity mapping; separate expected assertions from inputs. Author independent elementary, boundary and missing-data fixtures first, including a Morning Bull profitable scenario recipe. Full financial arithmetic expectations are finalized in SP12/SP13 against pinned execution assumptions, never learned from an accepted output being tested.

**Deliverables/exit:** Versioned contract artifacts, schema/type mappings, compatibility decisions, independent fixture catalog and accepted deterministic vectors. Dependent evaluator/storage acceptance cannot precede these artifacts. No live feeds, actor success injection or fake financial rows are needed to qualify serialization.

### SP03 — Implement unconditional capture and one shared entry route

**Requirements:** SCP-01–05, RUN, SRC, DAT-01/02/05/06, TIM. **Gates:** Q01, Q02.delivery, Q03.core entry coverage, Q10.strategy.

Create four strategy-specific immutable snapshots from each distinct received normalized trigger using original source-state handles through the generating ordinal. Capture missing data/configuration/financial facts explicitly; keep capture independent of windows, enabled assignment and preparation readiness. Deep-freeze context and copy actual producer receipts/times. Unify accepted-resident/analysis routes behind the shared command; analysis display references that evaluation. Distinguish genuine live delivery from recovery/catch-up; keep duplicates/conflicts idempotent within available live/committed evidence, without introducing durable executable work.

**Deliverables/exit:** Same live/test command route and source-view adapter; demonstrated four-target identity/capture, mutation isolation, missing-value reporting, delayed-head correctness and no dispatch from strategy replay. Actual source publication completeness remains separately qualified in SP16; known gaps stay explicit.

### SP04 — Separate authorized configuration and reusable preparation

**Requirements:** CFG, PRE, TIM, target preparation rules. **Gates:** Q08.contract/Q08.prepare, relevant Q01/Q02.source.

Implement immutable target bundle projections and independent logical preparation orchestration using existing instrument/calendar/reference, history actor/guard calculation and indicator owners. Separate authorized recipe/policy from prepared-data result publication. Resolve current ES contract/session from authoritative rollover/calendar facts; retain exact evidence, no hardcoded dated contract. Prepare six-calendar-month Morning Bull guard and separate Bull/upward versus Bear/downward H2 rosters; exclude incidental Morning Bear H2 requirements.

Schedule startup/session/source-completion/month/reference changes asynchronously. Reuse preparation by full source/recipe/fence identity; retain incomplete/late Ready states and versioned correction effectivity. A late result affects only later genuine triggers and cannot repin an active assignment silently or rerun old signals.

**Deliverables/exit:** Actual owner/publication integration, cache manifests and scheduling evidence; month/contract roll, mid-session startup, zero-wave versus missing expected session, source lineage, late Ready and correction fixtures. Prove no six-month recalculation per supplied case and no operator history lookup. Missing history blocks the affected preparation claim, not capture or another target.

### SP05 — Implement the same five operators for all four targets

**Requirements:** RUN-02/04, STR-MB/MBE/AFBF/AFBE/H2, DEC, RESUL, CFG/FIN decision rules. **Gates:** Q03.core, Q04–Q06, Q08.contract, Q11.

Move eligibility/economic decisions into the five specified operators, reading only the immutable snapshot and explicit prior contexts. Start with Morning Bull and implement the other target projections before all-four acceptance. Regime owns applicability/DC EMA, Market owns captured market/readiness, Selection owns strategy entry/guard/H2, Composition owns exact order/protection representation, Risk owns actual policy sizing/loss assessment. Eliminate hidden session acceptance and repeated source validation. All stages retain reporting paths without ready business dependencies.

Qualify exact inequalities, first-event precedence, logical versus executable price, native versus arithmetic exit, actual-fill target instructions and the distinct Up-wave/Short Bull Fade binding. Morning Bear remains ATR>=10 without pressure veto. Preserve numeric baseline and actual effective risk policy; no universal invented percentage.

**Deliverables/exit:** Shared typed evaluators and truthful stage/result/aggregate explanations; all four target rule suites, inactive/waiting/unavailable paths and legal tuple checks. Group-bound Selected and executable handoff remain unavailable until SP06/SP07 integrate; provisional assessment success is not terminal Selected.

### SP06 — Implement applicability-aware group resolution and one-shot ownership

**Requirements:** GRP, CON, ID group/opportunity keys, RESUL. **Gates:** Q07; relevant Q03.core/Q09/Q10.strategy.

Implement candidate assessment → bounded peer resolution → short live compare-and-mark → canonical Selection result. Exclude known noncontenders by decisive proof; unknown potential contenders remain unavailable. Reject simultaneous candidates without arrival-order preference, provisional Selected or controller economic choice. Use stable technical GroupId with nullable business context and final immutable evidence/consumption receipts; no group-hash dependence on later event IDs.

**Deliverables/exit:** Conflict/unknown/deadline/context fixtures; concurrent same-wave groups allow only the successful live claim; correct waiting/guard-adjustment/rejection/missed closures; policy/window changes do not reopen; late results cannot overwrite. Persist ordinary receipts as available, with no durable group barrier, recovery completion or stronger financial duplicate promise.

### SP07 — Isolate real risk decisions from external financial dispatch

**Requirements:** EFF, FIN, REC, CFG-02, APP-04/06. **Gates:** Q11 effect/access boundary, Q08 actual capabilities, Q10.financial boundary.

Implement/qualify the shared post-decision handoff seam identified in SP01. Nonexecuting profiles bind an audited collector that records the real prepared request/hash and NotDispatchedByProfile, with no fake acceptance/grant/order. ApplicationLifecycle binds actual isolated existing financial authority and emulator. If the current actor commits financial work before the seam, resolve the shared architectural dependency rather than bypassing risk or injecting RiskApproved.

Define immutable profile effect permissions and separate capabilities for allowed strategy audit writes versus prohibited financial writes. Keep existing financial recovery for original durable identities under its actual owner; collected requests cannot create such work. Inspect outstanding effects before retirement.

**Deliverables/exit:** Actual catalog/builder/protection compatibility, effect-policy/binding manifest, no-credentials/no-financial-write decision profiles, forbidden-effect audit and independent no-order/no-balance-change checks. Verify unchanged economic decisions for identical inputs across collectors/real adapters; only actual owner receipts count as financial proof.

### SP08 — Implement snapshot-bearing events, projections and query contracts

**Requirements:** EVT, PG, WIRE compatibility, DEC/GRP/RESUL persistence. **Gates:** Q09; relevant Q01/Q03.core/Q16.

Use existing event-source append conventions for initial/operator/final/incident and optional supporting group events. Carry the same full bounded target snapshot in initial and each operator event. Implement the three explicit PostgreSQL read models, canonical uniqueness, immutable content verification, status/result/query dimensions and separate source/financial checkpoints. Parent/group creation must work from a committed operator/Selection event when initial/supporting append is absent.

Prepare candidate migrations and compatibility/downstream query mappings in isolation. Rebuild from committed events into a replacement projection without evaluators/broker effects; no historical strategy reexecution to populate the new tables. Preserve unknown schema evidence, projection lag/incomplete states and original hashes. No automatic audit purge.

**Deliverables/exit:** Reviewed isolated migration/rebuild/rollback procedure, event/projection/query fixtures for reorder/duplicates/conflicts/gaps, exact type/hash preservation and visible partial groups. Validate actual index/write/payload limits before rollout; storage failure cannot be converted into false NoTrade or an executable queue.

### SP09 — Implement owned snapshot profiles, logical clocks and scheduling

**Requirements:** APP-01–03/06, CLK, EFF infrastructure, REC-02. **Gates:** Q13, Q15.isolation, Q02.delivery and Q10.strategy infrastructure.

**SP09a — SupervisionReady:** Before any integrated startup, carry forward applicable W05/W10a enforcement into a named profile/enforcing-owner matrix. Cover total/phase/I/O/no-progress/cleanup budgets; queue item and byte bounds including pre-send buffers; process memory, disk reserve, database pool and observer limits; cancellation, ownership/fencing and safe stop/join. Record resolved finite values, scope, enforcing owner and observable breach behavior. Numbers in configuration without actual enforcement do not pass. Prove limits through bounded isolated fixtures, not host exhaustion or unrelated Development resource pressure. Fixture binaries themselves use owned outputs and versioned manifests; no full application bootstrap is needed to qualify an enforcement component.

Record the pinned SDK/NATS buffer work as ReusableWithEvidence, NeedsRequalification, RequiredUnresolved, or NotUsedByProfile, with exact SDK/fork revision and package hash, call-path coverage, override/pre-send allocation behavior, fixture identity and verdict. NotUsedByProfile requires proof the profile does not instantiate or reach that transport path; it is not a waiver for a reachable buffer. A required unresolved byte limit blocks the affected runtime profile. Preserve the original fork/evidence and do not silently fall back to an unqualified SDK. This is infrastructure boundedness, not durable strategy-intent recovery.

**SP09b — ControlClockReady:** Depends on SP09a and SP07. Complete the following owned invocation/control and clock behavior, with basic stop/fencing/access checks accepted before SP11a. Runtime checks use only owned versioned packages under the qualified enforcing owners.

Extend the existing controller/worker protocol with named immutable snapshot profiles, resource recipes, cancellation/inspection, access auditing and safe retirement. Provision owned PostgreSQL/NATS scopes without touching Development. Fresh runs reset financial/trading/consumption state; immutable preparation can be reused. Do not require native ES/VX startup or history downloads for supplied snapshots.

Bind the shared clock contract per owner, retaining original/scenario/physical domains. Specify equal-time order, actual effect barriers, finite physical watchdogs and bounded terminal draining. Release the quote/broker inputs needed for a fill before waiting for position establishment; never wait on an effect whose inputs are withheld. Unsupported financial/monitoring clock behavior stays a lifecycle blocker.

**Deliverables/exit:** Stage-specific supervision proof, SDK/NATS disposition, actual owned invocation/control artifacts, clock/binding registry, causal ordering/cancel/timeout/interrupted-run cases, safe unresolved-financial-resource retention and effect-policy immutability. Do not resume old strategy evaluations after runner/process restart. Any later reachable adapter/SDK changes invalidate the associated enforcement evidence before that profile runs again.

### SP10 — Integrate first decision and stateful snapshot qualifications

**Requirements:** All decision-profile requirements; ACC-01/03/04. **Gates:** SnapshotDecision and StatefulSnapshotSequence dependencies in specification §13.1.

Execute actual integrated four-target/five-operator supplied groups in isolated candidate resources, starting with Morning Bull applicable/out-of-window/waiting/unavailable/selected cases, then the other targets. Qualify normal event/query truth, exact stage reasons, group/one-shot sequences, missing-input no-fallback access and no financial effects. Use real entry/evaluators and nonexecuting handoff, not an Accepted route.

SP10 starts only after SP09b and SP11a acceptance. Verify the consumed controller/launcher/worker paths, schema/SDK/configuration/effect/clock bindings and enforcing-owner receipts against the exact bootstrap manifest before invocation. A successful ad hoc build or an installed worker outside that manifest is insufficient.

**Deliverables/exit:** Decision/sequence acceptance report, twenty healthy terminal records per group, independent exact assertions, repeat fresh-state/prepared-data reuse, no unintended orders and a precise gate-slice register. Q02.source, Q08.prepare, Q12, Q14 and full UI are not hidden prerequisites or implied passes. Failures remain truthful incomplete/technical states.

### SP11 — Bootstrap, qualify and freeze the shared C# candidate packages

**Requirements:** APP-04/05, RUN, NUM, WIRE, ACC-02/04. **Gates:** Q11 and relevant Q01/Q16.

**SP11a — BootstrapPackageReady, before SP10:** After the implemented runtime components and SP09b focused safety checks, build the complete required bootstrap package into private versioned output. Inventory actual controller/launcher/worker/native dependencies where used, runtime/ABI/schema/encoding versions, exact SDK/fork, configuration and discovery paths. Capture source-to-package hashes, effect/clock/capability bindings and enforcement receipts. Qualify supported controller/worker/control-state combinations and rejection of mixed/unknown versions without starting a full strategy run. Earlier focused component fixtures may have their own labeled manifests; they are not integrated acceptance.

**SP11b — SharedReferenceQualified, after SP10:** On the bootstrap candidate, capture effective dependency/effect/clock bindings and shared operator/evaluator/policy hashes for Development and accepted snapshot profiles. Prove infrastructure differences are explicit and economic behavior is shared; audit providers/caches/history/parameter access including missing-field fallback. Verify the Development composition root supports the same snapshot entry in an isolated nonexecuting qualification host. Bind SP10 evidence to the package actually consumed; changed artifacts require the §6 invalidation path.

**SP11c — LifecyclePackageFrozen, after SP12a:** Package all exercised financial, broker/emulator, monitoring, oracle/verifier, controller/worker and required runtime assets after adapter implementation. Create a new immutable lifecycle manifest identifying the complete transitive consumed-artifact/configuration/SDK/schema/clock/effect closure, source/configuration/preparation recipes, case/oracle catalog and supported resource profiles. Record additions/differences from SP11b and requalify affected component/decision/enforcement checks before accepting the freeze. Only immutable input-derived resource substitutions declared in the recipe may vary per run. No late build/copy may alter that manifest's files in place. SP12b rechecks actual runtime readiness on this exact manifest before SP13.1.

**Deliverables/exit:** Separately identified bootstrap, qualified shared and frozen lifecycle manifests, reproducible compatibility/contract/evaluator evidence, exact allowed binding differences and new candidate reference identity. Runtime preparation and the eight-case matrix require their appropriate stage, not blanket completion of all SP11 stages. This is not current Development rollout: the current environment and DR1 remain unchanged. Full source/financial/UI rollout dependencies remain for SP19. No accepted DR1 manifest is rewritten.

### SP12 — Qualify actual financial lifecycle adapters and independent oracle

**Requirements:** FIN, REC, LIF-01–03, CLK, APP/EFF lifecycle permissions. **Gates:** Financial Q08/Q09/Q10/Q13/Q15; Q14 prerequisites.

**SP12a — FinancialAdaptersReady:** After SP11b, implement the following actual adapters/oracle and focused component checks. Any component runtime probe must first receive its own owned package manifest and applicable SP09 enforcement; it cannot implicitly launch the first happy lifecycle. Emit the exact artifact inventory consumed by SP11c. Trade-dependent acceptance that requires an actual lifecycle remains explicitly Pending, assigned to SP13.1/SP13r.

Use the existing real isolated single actor/emulator/ledger owners. Qualify current authority, contract/side/quantity/funding/capabilities, broker inputs, actual fills, fill-bound position/protection, later observation/native-extension adapters and shared monitoring/close path. Pin each scenario's source/execution/cost assumptions and actual baseline financial state. Add independent expected order counts, tick prices, fee/cash/journal arithmetic, final flat position and receipt/revision linkage before accepting outcomes.

Use existing supported financial reload/rehydration verification without replaying strategy or resubmitting. Missing reload support limits durability qualification and is a blocker for a full durability claim, not permission to invent a recovery protocol. Ensure fee/slippage treatment is not doubled and authority references agree with actual owners.

**SP12b — LifecycleReady:** After SP11c freezes the implemented adapters, verify actual resolved package paths/hashes, financial schema/route/isolation, effect/clock mapping, authority/catalog/policy compatibility, enforcing-owner limits and independent oracle on that exact package. Close pre-trade readiness checks; label trade-dependent assertions Pending for SP13.1/SP13r. A prior component package or pre-freeze readiness run cannot substitute. This check neither creates a happy result nor requires replaying a prior trade.

**Deliverables/exit:** Clock/adapter and real capability evidence, reviewed independent financial oracle, owned fresh-state recipe, lifecycle readiness report and supported durability check inventory. No authored expected row/exit reason/closing fill may be written as application truth. No current/live account is authorized.

### SP13 — Pass the eight actual profit/loss lifecycles

**Requirements:** LIF, FIN, target rules, ACC. **Gates:** Q14 plus all ApplicationLifecycle dependencies.

SP13.1 requires SP12b acceptance on SP11c. Run cases in the sequence below, with mandatory SP13r between SP13.1 and SP13.2. Each case is independently fresh, uses eligible immutable prepared history, executes all four target reporting chains and admits only its qualified sole winner. Complete and inspect the full financial lifecycle before proceeding to the next listed case; a failure stays attached to that case and cannot be waived by a different happy result. Every case/repeat/regression shall verify the same frozen consumed-runtime closure at start and end.

| Case milestone | Required target/outcome | Additional proof |
|---|---|---|
| SP13.1 | Morning Bull profit | First shared workflow/single-actor open/close, actual native profit exit, durable accounting |
| SP13r — separate gate, not a ninth happy case | Post-first-lifecycle regressions | Applicable cancellation, interrupted-run, reset/reuse and existing financial-durability checks; mandatory before SP13.2 |
| SP13.2 | Morning Bull loss | Authentic configured adverse/protection exit; no forced result |
| SP13.3 | Morning Bear profit | Original signal ATR>=10, no incidental H2, actual downward-extension exit |
| SP13.4 | Morning Bear loss | Actual fill/cost/high-water drawdown semantics |
| SP13.5 | Afternoon Bull Fade profit | Up-wave Short binding, actual midpoint tick translation |
| SP13.6 | Afternoon Bull Fade loss | Actual full-T trail/adverse observation path |
| SP13.7 | Afternoon Bear Extension profit | Actual-fill-minus7.5 target, correct original window |
| SP13.8 | Afternoon Bear Extension loss | Fixed15 trail, no same-wave reset across15:00 |

For every case, retain opening snapshot/result chain, actual admission/order/fill/protection, genuine later exit condition, closing order/fill, flat state, fees/cash/journals and reconciliation/reload evidence. Profit/loss sign is net under pinned costs; exact independent amounts and no extra effects are required. Repeat the first profitable case with fresh mutable state to prove preparation reuse; collect reuse/reset evidence for every subsequent case. Additional afternoon full-qualified-H2 cases and threshold rejection cases are required beyond permitted fallback coverage. All eight happy cases must reach valid actual effects; explained NoTrade is correct only in separate negative/diagnostic cases.

**SP13r — PostFirstRegressionAccepted:** Once SP13.1 proves real financial effects, execute applicable inherited runtime regressions in separate owned attempts on SP11c: cancellation/stop/ownership enforcement; interrupted-run inspection without strategy resume; genuine-new-trigger versus recovered old-trigger routing; fresh trading/financial/consumption reset with preparation reuse; actual committed financial reload/reconciliation using existing owners and original financial identities; safe retention of unsettled financial resources rather than destructive cleanup. Require no duplicate strategy-driven entry and no financial effects from nonexecuting profiles. Record trigger/attempt/effect evidence and expected-versus-observed outcomes. The successful SP13.1 attempt is not resumed or altered to run regressions.

Specify each applicable scenario, enforcing owner, prerequisite, bounds and exact assertions before execution. Scope the pre-Morning-Bull-loss overlap checkpoint to Morning Bull: while its opening is unresolved or its position remains open, applicable afternoon entry attempts must not create an additional submission, and its original attributed close must return the account to flat. Reuse compatible existing afternoon-policy/component fixtures and the 23-check evidence in §22; this does not require implementing or running afternoon happy lifecycles. Qualify the applicable financial boundary on the consumed lifecycle owners; component evidence alone is not that financial proof. Defer the remaining combinations, including Morning Bear against both afternoon policies, until Morning Bull is proven and those strategies reach their own qualification. Complete the full requested both-morning-directions/both-afternoon-policies coverage before final SP13 acceptance. Inapplicable broader-harness scenarios need an explicit profile crosswalk reason; missing required support stays blocked, not skipped. Do not introduce a new broker retry, outage-safe exit protocol or resilience guarantee to close this checkpoint. SP13.2 may start only after the required checkpoint passes. SP13.3–SP13.8 and remaining completion of the other three strategies additionally require the Morning Bull proof gate in §2.8. A defect requiring runtime changes returns to the responsible package, a new SP11c manifest and affected SP12b/first-profit/checkpoint requalification under §6.1–6.2 before matrix expansion. Do not require not-yet-started strategy cases to run merely to repair the first case.

**Deliverables/exit:** Eight individually accepted same-runtime evidence bundles, first-profit repeat, separate SP13r checkpoint report, full-history versus fallback coverage and financial-durability scope. Do not mix runs from incompatible candidate manifests into one matrix. Failure-resilient guaranteed exits or a statistical performance/skew estimate are not proven by this milestone.

### SP14 — Preserve legacy research and establish honest coverage

**Requirements:** RES-01/02/04/05, MET legacy definitions. **Gates:** Q12 preservation/coverage.

Expand the [partial inventory](backtesting-inventories/es-daily-legacy-research-reference-inventory-v1.json) into a transitive source/configuration/code/output/verifier archive manifest. Inventory raw/bar/hybrid calendars, warmup, calibration inputs, original execution costs and exact periods/strategies, including actual Morning Bear corpus. Preserve originals and their hashes before changing research execution. Map every new required field to observation, causal derivation, declared independent model or absence.

**Deliverables/exit:** Immutable reference identity, recoverability/coverage matrix and missing-data/model-assumption register. Inventory may finish with known unavailable data; affected parity remains Pending/NotQualifiedForScope. Do not regenerate references, invent Ready status, purchase/replace data implicitly or infer full Morning Bear coverage from twelve examples. This work can proceed early in parallel with candidate contracts.

### SP15 — Implement layered shared-C# research comparison

**Requirements:** RES-03–08, NUM, MET, APP/EFF research profile. **Gates:** Q12 and applicable decision/sequence/source-adapter dependencies.

Retain the untouched LegacyResearchCompatibility route. Build independent causal snapshots from preserved sources through a qualified historical adapter and run the same C# entry/operators/group rules. Keep research execution modeling explicit and isolated; it cannot fabricate real financial receipts or maintain a hidden eligibility algorithm. Implement versioned source opportunity matching, legacy identity mapping and duplicate/ambiguous/unmatched handling.

Compare first divergence through source → snapshot → stage → selection → order → execution → costs → aggregates, with exact versus tolerated versus explained/unqualified verdicts. Preserve raw/bar distinctions and original numeric/quantile/portfolio definitions. Publish per-target/mode/period scope, difference ledger and skew/tail diagnostics only for adequate source samples under declared estimators.

**Deliverables/exit:** Reproducible comparison artifacts and explicit accepted/unqualified scope. Same P&L does not pass changed decisions; modeled inputs cannot certify absent observed evidence. An absent Morning Bear reference does not block unrelated supplied-snapshot work, but does block that historical parity claim. Acceptance of a new research baseline is separate reviewed work, not replacement of the legacy archive.

### SP16 — Qualify real preparation and feed-to-snapshot integration

**Requirements:** SRC, DAT/TIM source cuts, PRE, CFG, APP FeedIntegration. **Gates:** Q02.source, Q08.prepare, Q15.feed and relevant Q01–Q11/Q13/Q16 slices.

Run the real source/indicator/detector/snapshot-builder path in owned candidate resources, defaulting to nonexecuting financial permissions. Prove both clocks, causal original crossings/extensions, source epoch/order, calendar/shortened-session/rollover, asynchronous EMA/ATR cohorts, stale/future frames, month/history boundaries and late preparation. Actual reference/publication identity must match captured fields. Raise missing trigger coverage as a source-contract blocker rather than inventing observations or catch-up entries.

**Deliverables/exit:** Actual source-to-field receipts, preparation-owner and publication evidence, correct per-trigger target snapshots/decisions and explicit source gaps. A financial integration variant additionally needs actual lifecycle permissions/gates; no automatic live broker route. Feed success cannot substitute for eight healthy financial lifecycles or historical research parity.

### SP17 — Integrate normal UI/query publication and optional case editing

**Requirements:** UI, DEC/RESUL/PG query dimensions, APP display scope. **Gates:** Q03.ui and relevant Q09/Q15.

Reuse normal query/UI publication for original DateTime, per-target stage states, exact explanations and separately linked financial effects. Append status messages; preserve Development captions and ES/VX/Market Outlook semantics. Supply independently declared chart/analytics observations for claimed UI coverage. Validate waiting, non-applicable, source/configuration unavailable, partial projection and actual submitted/filled/closed states without overwriting captured facts or presenting all-green stages as a submission receipt.

**Deliverables/exit:** UI/query integration evidence and native UI observations for declared scope. UI can be developed/qualified against genuine persisted fixtures before financial cases; final lifecycle receipt presentation requires actual SP13 evidence.

**Retained TODO — Harness Case Editor:** Keep the earlier requested editor as an explicit future item. It shall author/version the SP02 immutable case contracts, show provenance/required versus conditional fields and separate input from expected assertions. Editing creates a new case revision and never mutates a running case, snapshot, policy or reference outcome. It cannot add alternate strategy logic or grant financial effect permission. Editor implementation is not required for the first accepted case or core plan completion; do not silently remove this TODO when reconciling the older plan.

### SP18 — Measure performance, persistence cost and repeated-run reuse

**Requirements:** PER, MET, PG retention/storage, NUM fidelity. **Gates:** Q16 and storage portions of Q09.

Use instrumentation added in earlier packages to measure separate startup/setup, capture/serialization, operators, group wait/claim, SQL/event projection, emulator/monitoring, reconciliation, UI and shutdown costs. Record SQL/transaction/message counts, retained bytes, queue/idle waits, cache hits/calculations and latency distributions, with exact manifests/profile/source scope. Compare repeated fresh runs with reused preparation, not warmed mutable trading state.

**Deliverables/exit:** Actual decision/lifecycle/feed/research timings for scopes completed, hotspot evidence, transport/payload/index/storage qualification and justified budgets. Only narrow fixes preserving accepted semantics/financial checks are allowed; rerun affected gates after changes. No promised five-minute/six-minute replacement target, arbitrary SLA, automatic purge or hidden persistence removal. Missing measurement scope is explicit, not zero cost. Financial and distribution metrics use actual declared inputs/costs; happy-case samples do not support empirical skew claims.

### SP19 — Assemble scoped acceptance, compatibility and rollout dossier

**Requirements:** ACC, SCP preservation, all claimed profile requirements. **Gates:** Complete claimed matrix with dependencies/reused evidence.

Compile exact candidate source/package/configuration/contract hashes, DR1 and SB1 preservation checks against their existing frozen source/package/configuration manifests, ownership and migration/rollback artifacts, effective policies/catalog/clock/effect bindings, package evidence, legacy coverage, gate verdicts and known blockers. Verify no forbidden economic reads, duplicated strategy routes, stale executable queues, restart strategy completion or overwritten evidence. Record preserved existing financial recovery separately from deferred new resilience.

**Deliverables/exit:** Reviewable release candidate and gate register by claim, not an unqualified single green badge. A Development rollout requires actual source/preparation/financial-boundary/UI/migration/rollback evidence; a research claim additionally requires SP15's exact declared scope. Missing historical data may leave research scope unqualified without pretending all requested work passed. Preserve current environment until separately authorized rollout; qualification/start/cutover commands belong to a concrete reviewed execution procedure, not this documentation task. No commit, push or deployment is implicit in plan acceptance.

## 5. Complete qualification-gate ownership

The specification §13.1 controls profile prerequisites; this table assigns production and verification responsibility. Each gate/slice remains Pending until actual evidence exists. Pass/Fail/Pending/NotApplicableToClaim are technical qualification states; research ExactMatch/ExplainedDifference/NotQualifiedForScope are separate comparison verdicts.

| Gate | Primary package(s) | Independent acceptance checks / important scope limit |
|---|---|---|
| Q01 capture/schema/numeric | SP02–SP03, SP08 | Four immutable targets, lossless encoding/version vectors, no completeness admission or later-head substitution |
| Q02.delivery | SP03, SP09–SP10 | Identity/duplicate/conflicting/recovery invocation behavior; no old entry |
| Q02.source | SP01 discovery, SP16 proof | Genuine both-clock publication/crossing coverage, not supplied-case assumption |
| Q03.core | SP05–SP06, SP08, SP10 | Twenty real results, legal tuples, dependency explanation, truthful finalization and financial dimensions |
| Q03.ui | SP17 | Actual append/captions/charts/Outlook and timestamps; no false submission |
| Q04 Morning Bull | SP05, SP10, SP13.1/2 | Guard/crossing boundaries, missing evidence, extension precedence and real lifecycle protection |
| Q05 Morning Bear | SP05, SP10, SP13.3/4 | ATR boundary/no H2, original crossing, actual high-water/cost/native exit |
| Q06 afternoon policies | SP05, SP10, SP13.5–8 | Up/Short binding, exact target/trail, two window semantics and full versus fallback H2 |
| Q07 group/consumption | SP06, SP10 | Unknown peers/conflicts/races, final-only Selected, no reopening |
| Q08.contract | SP01–SP02, SP04–SP05, SP07 | Effective policies, exact manifests/rosters and actual catalog/protection compatibility |
| Q08.prepare | SP04, SP16 | Genuine coordinator/owner/history/publication schedule, not a fabricated Ready fixture |
| Q09 events/SQL | SP08, SP10; SP12a/b and SP13.1/SP13r financial scope | Immutable projections/checkpoints/rebuild; actual financial receipt/durability links where claimed |
| Q10.strategy | SP03, SP06, SP09a/b–SP10, SP13r | Best-effort faults/incomplete evidence, bounded enforcement, no restart strategy replay |
| Q10.financial | SP01, SP07, SP12a/b, SP13.1/SP13r | Existing financial recovery stays enabled under original owners; actual first-case durability evidence; no new resilience guarantee |
| Q11 shared C#/access/effects | SP07, SP10, SP11a/b/c | Exact consumed manifests, no hidden economic reads, fail-closed effect permissions and no fake receipts |
| Q12 research | SP14–SP15 | Recoverable baseline/coverage, causal input mappings, layered parity/ambiguity/difference ledger |
| Q13 clocks/causality | SP02, SP09–SP10, SP12, SP16 | Profile-specific clock owners, equal-time order, bounded waits, no circular fill barrier/future leakage |
| Q14 eight lifecycles | SP12b, SP11c, SP13.1, SP13r, SP13.2–SP13.8 and repeat | Eight actual opens/closes on one frozen runtime, regression barrier, fresh state/reused history and financial durability |
| Q15.isolation | SP00, SP09a/b, SP12a/b, SP13r, SP19 | Early supervision/enforcement, candidate/run/resource/credentials isolation, cancellation, safe financial-aware cleanup and preserved DR1 |
| Q15.feed | SP16 | Actual source-builder integration, separate from supplied snapshot/UI fixtures |
| Q16 performance/contracts | SP02, SP09a, SP11a/b/c, SP18 | Canonical vectors, SDK/buffer and owned-resource enforcement, scoped timings/storage budgets and immutable evidence identities |

Acceptance of an entry-rule component does not require running its full monitoring/lifecycle checks; those remain mandatory for the corresponding lifecycle claim. A package may reuse qualified component evidence under ACC-04 only with exact compatibility/invalidation analysis. Do not rerun complete feed startup merely to qualify an independent supplied snapshot, or skip source proof when claiming live integration.

## 6. Artifact, test and change-management rules

Keep planned artifacts in a separately owned candidate evidence root, with a manifest pointing to originals rather than moving/deleting them. Each run bundle records profile/CaseId, code/bindings/policies/contracts, input/expected/actual hashes, preparation lineage/cache result, baseline/reset state, scenario/physical clocks, actual events/projection checkpoints/financial receipts, gate verdicts, independent arithmetic, resource retirement and observed limitations. Secrets never enter case/snapshot/evidence files.

Focused contract/component checks precede integrated profiles. A failing case is diagnosed at the earliest divergence before repeatedly rebuilding or rerunning the complete application. Rerun gates invalidated by an actual change and their affected integration descendants; unrelated preserved evidence remains reusable with a recorded argument. Whole-suite reruns are required for the final claimed scope when shared changes invalidate that scope; before Morning Bull proof, rerun the affected first-case slices in §6.2 and defer unstarted cases. Full lifecycle tests remain stopped until a later authorized implementation phase reaches SP11c/SP12b readiness and the concrete execution scope is available. SP09a enforcement and SP11a packaging precede every integrated startup, even a smoke probe; earlier bounded component fixtures have separately identified packages and their applicable guards.

### 6.1 Immutable package transitions and matrix invalidation

Package promotion creates a new immutable manifest/identity and points to retained immutable artifacts; it never overwrites a previously qualified directory. Each manifest records exact transitive consumed artifacts, dependencies, configuration, schema/SDK/native compatibility, effect/clock bindings and enforcement/case/oracle relationships. Per-run namespaces/credentials are resolved only through the declared owned recipe and are not secret values embedded in evidence.

| Transition/change | Required qualification action |
|---|---|
| Focused fixtures → SP11a bootstrap | Verify real discovery paths and full consumed package/ABI/control compatibility plus SP09a/b enforcement before SP10. Component proof alone is not integrated readiness. |
| SP11a → SP11b | Bind actual SP10 results to unchanged consumed hashes; any implementation/package change produces a new manifest and requalifies affected SP09/SP10 checks before shared-reference acceptance. |
| SP11b + SP12a → SP11c | Include implemented financial/monitoring/verifier additions, record compatibility deltas, rerun affected decision/enforcement checks and perform SP12b readiness on the new frozen package. Do not label SP11b's earlier package as already containing those additions. |
| Change to a consumed runtime artifact/binding/SDK/codec/shared execution policy | Create a new SP11c manifest and qualify affected compatibility/enforcement, decisions and SP12b boundaries. During Morning Bull-first work, rerun affected started Morning Bull lifecycle/checkpoint evidence; do not launch unstarted strategies. For final eight-case acceptance, all eight lifecycles and the required repeat/checkpoint must refer to the compatible final runtime; invalidated earlier attempts remain archived and cannot fill its matrix slots. |
| Change only to one case's input/assertion/oracle manifest | New immutable case identity/hash; rerun that case and every dependent case/checkpoint/comparison identified in the recorded input dependency graph. A changed shared preparation/execution-assumption bundle invalidates all consuming cases. Preserve unaffected proofs only after exact identity/dependency review. |
| Later SP15/SP16/SP17 profile/UI artifact not consumed by the accepted lifecycle runtime | Create an explicit profile package and qualify its own scope; retain lifecycle evidence only if the consumed closure and relevant contracts/bindings are demonstrably unchanged. If it changes a lifecycle dependency, apply the runtime-change rule above. |
| Documentation not consumed as runtime/case/configuration input | Review document links/traceability; no runtime identity or qualification changes merely from prose editing. |

Each invalidation record shall name old/new manifests, changed source/artifact/input, affected gate slices/cases, retained evidence with compatibility rationale, required reruns and actual results. Never rewrite old verdicts. SP19 verifies that final claimed release components correspond to evidence for those actual consumed versions; incompatible package runs cannot be merged into a single pass. A composite release may reference distinct profile artifacts only with an explicit compatibility manifest, not an unsupported claim that every profile used one identical whole-application package.

Changes to economic policy, trigger semantics, numeric algorithms, current assignment, financial recovery protocol or new resilience guarantees require a separately explicit design/specification disposition; a work package cannot hide them as test fixes. Every package closes with unresolved compatibility issues stated, DR1 and SB1 preservation verified against their existing frozen source/package/configuration manifests and remaining claims accurate. Retain verification results and report any missing evidence or mismatch without altering either baseline. Package acceptance is not approval to publish or deploy.

### 6.2 First-case regression and rerun matrix

| Point/change | Required bounded evidence | Reuse/defer rule |
|---|---|---|
| Before F4 | Consumed-owner isolation/ownership/stop guards; real account/authority; capacity/reservation; clock; genuine source/protection contract; same-C# four-target/five-operator and independent fixture checks. | Reuse exact compatible accepted checks. No blanket host/feed/UI/archive certification. |
| After first profit, before Morning Bull loss | One fresh-state profit repeat with reused preparation; supported durable financial reload/reconciliation; no duplicate entry/effect; cancellation/stop and interrupted-run inspection/retention in separate owned attempts; Morning Bull overlap boundary and original close-to-flat proof. | Reuse compatible 23-check overlap component and existing afternoon-policy evidence; qualify the Morning Bull financial boundary on consumed owners without requiring afternoon happy lifecycles. Defer remaining direction/policy combinations until after Morning Bull proof, completing them before final SP13 acceptance. No recovery replay of strategy work. |
| Economic operator/schema/input mapping change | Affected operator/encoding/missing-data/group vectors and affected started Morning Bull outcomes. | Reuse unchanged infrastructure evidence; no unrelated infrastructure suites. |
| Financial/execution/protection/ownership change | Affected pretrade boundaries, open/close/reload/duplicate/stop/overlap checks and started Morning Bull lifecycles whose evidence is invalidated. | New immutable package/readiness; explain retained evidence. Required support cannot be marked inapplicable merely to pass. |
| Case data/cost/oracle-only change | New immutable case identity; affected independent arithmetic, case and declared input dependents. | No runtime rebuild unless consumed artifacts changed. Preserve original fixture/oracle. |
| UI/feed/archive change outside consumed closure | Its own profile checks. | No first-case rerun unless the recorded dependency/contract analysis shows an effect. |
| Final SP13/release claim | Eight lifecycles, required repeat/checkpoint and relevant wider gates on the final compatible consumed runtime. | First Morning Bull proof is scoped acceptance, not the final matrix or rollout. |
| This documentation revision | Verify revision, archive, links and consistency. | No builds, application changes or test launches. |

For each selected check record its enforcing owner, input/expected result, bounded attempt, reused evidence or exact invalidation reason. Escalate only an exercised unresolved safety/contract requirement; do not turn every historical harness check into a new prerequisite.

## 7. Requirement-family traceability and deferred scope

| Specification family | Implementing/qualifying packages |
|---|---|
| SCP / preservation and best effort | SP00, SP03, SP06, SP09–SP11, SP19; applies to all packages |
| REC / existing financial recovery | SP01, SP07, SP09, SP12–SP13, SP19 |
| RUN / same C# entry/owners | SP01–SP03, SP05–SP07, SP10–SP11 |
| ID / identities | SP02–SP03, SP06, SP08–SP10, SP15 |
| SRC / actual publications | SP01, SP03, SP16 |
| DAT / snapshot inputs | SP02–SP05, SP08, SP10, SP16 |
| NUM / original numeric fidelity | SP02, SP05, SP08, SP11–SP13, SP15 |
| WIRE / canonical schemas/compatibility | SP02, SP08, SP11, SP19 |
| TIM / freshness ownership | SP01–SP05, SP09–SP10, SP16 |
| STR-MB/MBE/AFBF/AFBE/H2 | SP02, SP04–SP06, SP10, SP12–SP16 |
| DEC / RESUL / legal truthful decisions | SP02, SP05–SP06, SP08, SP10, SP17 |
| GRP / CON / one-shot arbitration | SP02, SP06, SP08, SP10, SP13, SP15 |
| CFG / PRE / preparation | SP01–SP02, SP04–SP05, SP07, SP16 |
| FIN / current authority | SP01, SP05, SP07, SP12–SP13 |
| EVT / PG / persisted read models | SP02, SP08, SP10, SP12–SP13, SP17–SP18 |
| OPS / failure/cancel/ordering | SP03, SP06, SP09–SP10, SP12, SP16 |
| UI / normal display | SP08, SP17 with actual financial observations from SP13 |
| RES / independent research | SP14–SP15 |
| APP / case/profile/ownership | SP02, SP07, SP09–SP13, SP16–SP17 |
| CLK / causal clocks | SP01–SP02, SP09–SP10, SP12–SP13, SP16 |
| LIF / eight actual lifecycles | SP12–SP13 |
| EFF / allowed effect boundaries | SP01, SP07, SP09–SP13, SP15–SP16 |
| MET / PER / metrics and measured cost | SP02 instrumentation contracts, SP13–SP15, SP18 |
| ACC / scoped completion | SP10–SP11, SP14–SP19 |

Deferred: new portfolio risk-manager broker/exit resilience; multi-contract policy/scaling; learned ML calibration beyond a research TODO; Rust port and separate language parity; later retention-policy changes; optional Harness Case Editor implementation. Core acceptance does not silently include these promises. Development remains the shared C# target; isolated backtesting is not permission for a separate strategy implementation.

## 8. Revision 1.1 review-gap closure

| Reviewed gap | Explicit plan disposition | Required future evidence |
|---|---|---|
| Bootstrap packaging was after integration | SP11a precedes SP10; SP11b follows actual integrated evidence | Exact owned controller/launcher/worker package paths/hashes, ABI/schema/control compatibility and enforcing-owner receipts |
| W05/W10a supervision and SDK/NATS work were insufficiently carried forward | SP00 crosswalk; SP09a enforcement/SDK disposition before SP09b and bootstrap runtime | Actual bounded limit checks, enforcing-owner/resource matrix and pinned fork/fixture evidence or demonstrated unused path |
| No post-first-trade regression barrier | SP13r follows SP13.1 and blocks SP13.2–SP13.8 | Separate same-runtime cancellation/interruption/reset/reuse/existing-financial-durability results, no strategy resume or new resilience promises |
| Financial additions/final matrix package were not explicitly frozen | SP12a → SP11c → SP12b → SP13; §6.1 governs later changes | Final lifecycle manifest, exact readiness/first-profit/regression/matrix identities and append-only invalidation/rerun ledger |

The four findings have plan dispositions, not completed implementation evidence. There are twenty work packages with explicit staged exits. Initial publication had all NotStarted; the subsequent read-only SP00/SP01 checkpoint is below. Design revision 1.2 and specification revision 1.1 remain unchanged.

## 9. SP00 / SP01 read-only checkpoint

The [SP00/SP01 assessment](backtesting-inventories/2026-12-18/snapshot-sp00-sp01/SP00-SP01-Assessment.md) records preservation/change inventory and static compatibility analysis, performed with three subagents. Fresh DR1 checks verified all 18,293 materialized source files and 1,161 package files, plus the original 43 pending main-source files, without mismatches. The existing dirty harness candidate was located and inventoried separately from main and frozen DR1. Its SDK source/component closure matches, but new runtime/package/history/profile qualifications remain pending.

SP00 inventory and SP01 static assessment are recorded; this does not accept a new combined source set, authorize broad adoption, resolve the named runtime blockers or pass any new application qualification gate. SP02 and dependent application implementation remain NotStarted. The already-running Development applications were gracefully shut down at the user's instruction and absence of remaining application processes was verified. No application code/configuration/schema changes, builds, tests, lifecycle runs, direct database access, Docker changes or deployments accompanied the assessment. Existing financial recovery and immutable originals were preserved; no strategy replay occurred.

**Source-baseline recommendation follow-up:** [SB1-a91d0deec37c](backtesting-inventories/2026-12-18/snapshot-source-baseline/Source-Baseline-Recommendation.md) fixes the recommended source recipe before SP02: frozen DR1 base, existing candidate infrastructure, nineteen explicit later Development deltas, candidate readiness-mask correction and the selected SupervisedSdkRuntime owner graph. Per-file hashes/dispositions and exact current component pins are recorded. This is a recommendation only, not materialization or acceptance of existing runtime packages. Affected Core/Portfolio dependencies require a later attributable build, and the ambient wildcard dependency bag is not an accepted closure. SP02 remains NotStarted; Development/lifecycle tests remain stopped and no application source changed.

## 10. Authorized SB1 baseline materialization/build checkpoint

The later [SB1 baseline receipt](backtesting-inventories/2026-12-18/sb1-materialization/SB1-Baseline-Receipt.md) supersedes §9's recommendation-only progress state. SB1 was materialized at `C:/Users/basil/.codex/worktrees/ifm-snapshot-sb1/ifm`, detached from the DR1 base commit with the authenticated selected working-source layers. All **19,378 source inputs** match after builds. No application/project fixes or new snapshot code were needed to compile the recipe.

All **fourteen roles / 1,965 file entries** built and passed read-only package integrity checks. The normal Core and selected infrastructure Core are distinguished, both consume the rebuilt Portfolio, all twenty selected owner copies match, native artifacts match Cargo and eGui passes the static PE audit. Source-to-DLL/PDB checks match the four inspected key assemblies and their 1,686 physical documents. Nine managed configuration roles and seventeen UI settings were captured through actual provider/reader code with secrets redacted; runtime catalog/session selection and harness case allocation remain unobserved.

Fresh audits preserve main62, original candidate1,168, DR1 source18,293 and DR1 package1,161 inputs. Development and lifecycle tests are stopped; no IFM host, UI, database operation, history preparation, deployment or tests were started. Configuration-only external inspectors and static file/metadata checks are distinct from application execution.

This closes the authorized static baseline build/capture task, not SP11a BootstrapPackageReady or runtime acceptance. The snapshot schemas, capture/entry refactor, economic operator changes, new case/access/history qualification and aggregate supervision still require their planned packages. SP02 remains NotStarted until explicitly requested. DR1 remains frozen; best-effort realtime evaluation, immutable snapshots and no strategy replay remain controlling.

## 11. SP01 closure against the actual SB1 baseline

The [SP01 SB1 closure/handoff](backtesting-inventories/2026-12-18/sp01-sb1/SP01-SB1-Closure-and-SP02-Handoff.md) completes the static source-to-field, call/effect, owner/clock and adapter inventory with three read-only subagent reviews. It records fourteen conditional data blocks, thirteen required adapter seams and the ten stable SBC dependencies with exact SB1 sources and qualification ownership. Source/static package attribution and the earlier masking correction are closed portions; history, exact first-event retention/publication, snapshot-only stage reads, pre-financial effects, case/profile access, new event/SQL/query models, monitoring and installed-runtime evidence remain explicit implementation/qualification work.

The existing wave checkpoint lacks exact first .15/.25/half-crossing and extension tuples. A snapshot profile must preserve original typed indicator/status evidence and cannot reuse accepted-state/latest-read helpers unchanged. Decision-only handoff must precede prepared entry commit, reservation and authorization, not only broker send. These are concrete dependencies for SP02–SP17, not newly implemented capability.

The independent Morning Bull oracle's ten rule-source pins match SB1; economic assertions can be reused with separately authored opening facts, later scenario observations and expected results. No new case/schema was created. A fresh read-only audit verified SB1 source19,378/package1,965, DR1 source18,293/package1,161, main62 and candidate1,168 without mismatches. No application source/configuration changes, builds, tests, database access, history preparation or application startup occurred in this assessment.

SP01 static inventory is complete with named dependencies, permitting SP02 contract authoring when authorized. Runtime compatibility is not qualified. Development/lifecycle tests remain stopped, DR1 is preserved, and SP02 remains NotStarted. Best-effort realtime evaluation, immutable snapshots and no operational strategy replay are unchanged.

## 12. Authorized SP02 contract implementation checkpoint

The [SP02 qualification/handoff](backtesting-inventories/2026-12-18/sp02-contracts/SP02-Contract-Qualification-and-Handoff.md) supersedes the earlier NotStarted progress state. Three subagents implemented isolated snapshot contracts, twelve schemas, source mappings, exact canonical encoding/identities and independent Morning Bull profit input/scenario/assertion artifacts. The new checkout derives from authenticated SB1; DR1, SB1 and original pending main/candidate source are preserved.

Focused qualification built the actual shared contracts assembly and passed 21 unit tests, nineteen snapshot schema cases, 770 legal/illegal result combinations, eighteen elementary canonical vectors, four identity sets, four complete snapshot byte/hash vectors and twenty-seven below/equal/above numeric-input vectors. All 325 declared fact fields across fourteen blocks have source mappings. Missing business facts remain encodable; structural absence normalization, raw float bits, strict versions and persistence-roundtrip hashes are qualified without economic admission checks.

The Morning Bull fixture is SyntheticControlled and carries an independent $398 expectation, with opening inputs separated from future scenario observations and expected assertions. This is a schema/encoding/scenario recipe qualification, not a completed workflow or financial lifecycle. Missing normal producer/policy/catalog/preparation bindings remain explicit future work; no fabricated operator, authority or financial receipts were introduced.

Fresh checks preserved all 42,027 original source/package entries, with no existing SB1 source file modified in the implementation checkout. Development and lifecycle tests remained stopped; no host, database operation, history preparation, deployment or operational strategy replay was started. New contracts do not qualify downstream runtime packages, SP11a or financial durability. SP03 and later packages remain unimplemented by this checkpoint; best-effort realtime evaluation, immutable snapshots and no strategy replay remain controlling.

## 13. SP03 capture/shared-entry component qualification

The [SP03 qualification/handoff](backtesting-inventories/2026-12-18/sp03-capture-entry/SP03-Qualification-and-Handoff.md) records unconditional four-target capture, exact retained source views, original numeric/time evidence, missing-prefix handling, one command route, bounded concurrent target dispatch and suppression of the separate resident-accepted opening route. Actual raw-input recovery provenance is now non-executable; no strategy replay or durable executable queue was introduced.

Seventy-three focused checks pass across shared contracts, actual Core composition, producer/WAL/event/completion transport and the actual native session-command retention hook. Common auxiliary/policy regression slices are included without claiming whole SP04 acceptance. The fresh frozen-baseline audit passed all 42,027 entries. Development/full lifecycle tests remained stopped; no financial submissions occurred. Parallel implementation continues under SP04/SP05/SP06/SP08; installed source coverage, full operators, financial effects, persistence and runtime-package qualification retain their own gates.

**Progress reporting:** Percentage is completed work packages divided by twenty, not elapsed time or a count of individual tests. Current completed packages are SP00–SP03. Every remaining package needs its own implementation and qualification evidence. Routine defects are fixed without stopping; a verified dependency/permission/source-contract blocker stops only dependent work while independent authorized work continues.

**Plan completion criteria:** All twenty packages require reviewed dispositions/artifacts, evidence for every claimed mandatory gate, and explicit missing-data/unsupported scopes. A blocked historical or technical scope stays blocked rather than being marked passed to close the plan. This checkpoint completes only the stated SP03 component scope.

## 14. SP08 audit persistence component qualification

The [SP08 qualification receipt](backtesting-inventories/2026-12-18/sp08-audit/qualification.json) records fifteen component checks, seven private PostgreSQL integration checks and eleven bounded audit-sink checks, all passing. Actual existing event-source append, ordinary projection descriptors, committed-source discovery and isolated read-model rebuild were exercised without strategy evaluation, financial effects or application startup. SQL checks cover immutable canonical content, duplicate/conflict/gap handling, rollback, unknown schema checkpoints, actual indexes, payload refusal and server statement timeout. The bounded writer records finalization only after five confirmed terminal appends; audit errors do not suppress operator evaluation.

Integration exposed and corrected actual source-reader defects: committed event bytes require the existing event-log envelope codec, and source rows carry their true stream revision in Event.StreamVersion rather than the checkpoint SourceRevision column. Fixtures now mirror those real storage conventions. The temporary database was retired successfully; existing IFM databases were not targeted.

This closes SP08's isolated component scope. Installed package/bootstrap, query cutover and rollout readiness remain under SP11/SP17; no normal initializer or Development host was started. Existing financial recovery was retained, no strategy replay was introduced, and DR1/SB1 remain preserved. Current qualified work packages are SP00–SP03 and SP08: **5/20, 25%**. Independent implementation continues.
## 15. SP14 legacy research preservation and coverage qualification

The [SP14 preservation receipt](backtesting-inventories/2026-12-18/sp14-research-preservation/qualification.json) pins an independently verified archive of 23,340 original paths, 21,382,488,840 source bytes and 19,087 unique content blobs. Original declared source hashes have zero mismatches; copied bytes have zero read/copy faults. The immutable baseline index SHA-256 is `6818e56332cb50ac3d01716149ea3f4eb75f184f732979a8b174559f2b73fc50`. A separate 31-project/5,652-file verifier source graph is preserved without claiming that current original-main sources equal historical compiled assemblies.

Coverage retains all 756 plans, separating 257 Bars and 499 Ticks plans and preserving calendars, warmup, source order/ranges and preparation paths. The actual full Morning Bear corpus is present: 83 candidate paths, 73 accepted saved trades; the combined four-strategy reference contains 428 saved trades. These are archived-array counts, not fresh strategy or financial results. The recoverability matrix covers all 325 snapshot fact properties and six known extensions. Missing historical quote/depth/feed/knowledge receipts, financial authority and original runtime dependencies remain explicit Pending/NotQualifiedForScope entries.

No research or verifier was executed, no expected output was regenerated, and no original research bytes or ACLs were changed. This completes SP14's preservation/inventory scope, which permits explicitly unavailable historical data. SP15 must separately qualify causal historical adaptation and layered comparison; no parity verdict is granted by this archive. The content blobs remain under the isolated candidate archive path recorded in the receipt and must be retained.

Current qualified work packages are SP00–SP03, SP08 and SP14: **6/20, 30%**. Development and full lifecycle tests remain stopped; implementation continues on independent authorized scopes.

## 16. SP09 owned resource component checkpoint

The [SP09 profile resource checkpoint](backtesting-inventories/2026-12-18/sp09-profile-resources/SP09-Profile-Resource-Component-Checkpoint.md) records **71 passing focused resource checks** and **14 actual private PostgreSQL-only checks**. Two fresh namespaces were provisioned, authenticated, archived, decoded and retired, with independent database/principal absence checks. No NATS process was started. The owned PostgreSQL process exited successfully and its process and port are absent. Existing IFM databases were not targeted.

This is component evidence, not whole SP09, SP11a bootstrap or SP10 decision acceptance. The database fixture exercised authenticated NoBusinessAdmission retirement; an actual strategy worker must separately prove its joined exit, preserved audit materials and independently verified no-financial-effects state. The exact source/evidence manifest records these limitations. Progress remains **6/20, 30%**. Every progress notification reports completed packages out of twenty; only a verified blocker stops dependent work while independent authorized work continues.

## 17. SP04 preparation owner/component closure

The [SP04 qualification/handoff](backtesting-inventories/2026-12-18/sp04-preparation/SP04-Qualification-and-Handoff.md) closes preparation to its stated component scope. The root independently verified 43 sealed source copies and seven original test receipt hashes. Latest qualification passes 22 preparation/calendar/authoritative-contract-to-Composition checks, alongside seven separately labeled partial SP16 fact-only checks. Actual owner scheduling, current contract/month discovery, exact history reuse, independent Guard/H2 readiness, missing/zero-wave distinctions, correction effectivity and source-to-consumer interoperability are covered through controlled source/API inputs.

Observed feed integration, installed runtime configuration, historical parity, financial execution and full lifecycles retain their separate gates. No Development host or financial lifecycle started. DR1 and SB1 remain frozen. Current qualified packages are SP00–SP04, SP08 and SP14: **7/20, 35%**. Independent implementation continues.

## 18. SP05 / SP06 shared operator and coordination closure

The [SP05/SP06 qualification/handoff](backtesting-inventories/2026-12-18/sp05-sp06-operators/SP05-SP06-Qualification-and-Handoff.md) closes the shared C# operator and process-local ownership scope. Current results pass 111 operator/coordination checks, 13 original arithmetic/helper checks and 11 actual Core factory/boundary/controlled producer compatibility checks. The root verified and retained 68 qualified source copies, four supporting sources, six evidence receipts and the exact consumed Core/Domain owners. Concurrent newer build outputs do not replace the original qualified binaries.

Coverage includes all four target rule families, minimum conditional reads, original numerical boundaries, twenty actual shared-factory results, final-only group selection, applicability-aware exclusion, unknown/conflict/deadline behavior and one-shot opportunity consumption without strategy replay. Actual financial execution, supervised worker/SQL integration, genuine feeds, UI and immutable runtime packaging retain their independent gates. No financial submission or full lifecycle ran. Current qualified packages are SP00–SP06, SP08 and SP14: **9/20, 45%**. Development remains stopped and DR1/SB1 remain frozen.

## 19. SP07 financial-effect boundary component closure

The [SP07 qualification/handoff](backtesting-inventories/2026-12-18/sp07-effect-boundary/SP07-Qualification-and-Handoff.md) closes the grant-free post-decision boundary, explicit effect capabilities and actual nonfinancial binding/isolation component scope. Eighteen actual private worker/resource checks pass. The cleared-environment worker constructs the real Core factory/Selection/nonexecuting handoff, evaluates no strategy and publishes no integrated readiness. Read-only row/schema/sequence fingerprints, an exact ownership marker and meaningful canary mutations establish unchanged database state across the worker. Actual joined originals are preserved; both private namespaces and the owned PostgreSQL process retire successfully.

The root verified five source copies, twenty-six fixture receipts and all 291 immutable ComponentOnly package files. Current separate Core source/boundary qualification passes sixty checks. Separately pinned component builds are not a single bootstrap acceptance: SP09b, immutable SP11 packaging, SP10 strategy/SQL integration, financial clock/fill-monitor adapters and actual lifecycle tests remain gated. Unsupported financial execution still rejects before effects. Current qualified packages are SP00–SP08 and SP14: **10/20, 50%**. DR1/SB1 remain frozen; Development and full lifecycle tests remain stopped.

## 20. SP09 supported nonfinancial control/supervision component closure

The [SP09 qualification/handoff](backtesting-inventories/2026-12-18/sp09-supervision-control/SP09-Qualification-and-Handoff.md) accepts finite physical supervision, pinned SDK dispositions, immutable profiles/effects/resources/control, scenario clocks, original deadlines and safe owned nonfinancial resource handling to their component scopes. Independent verification checks 3,597 indexed pins, six preserved historical copies and zero unresolved hashes. Actual controller/worker static checks pass for three supported profiles; mixed profiles and unknown versions reject before effects. Controller guard regressions pass 26 checks; actual readonly SQL observer suites pass 34 plus six separate profile checks. Native PG descendant observation authenticates actual SQL backend membership, and exact shutdown is proven.

This closes SP09 for the supported nonfinancial component scope. ApplicationLifecycle timers/monitoring and the actual FeedIntegration driver remain explicitly refused under SP12/SP16. Separate immutable SP11a admission and actual SP10 controller/workflow/SQL/drain/retirement remain required; no strategy or financial lifecycle was invoked. Current qualified packages are SP00–SP09 and SP14: **11/20, 55%**. DR1/SB1 remain frozen and Development/full lifecycle tests remain stopped.

## 21. SP11a bootstrap and first SP10 opening decision

The isolated v8 controller/worker package has passed its explicit nonfinancial bootstrap admission. The first actual Morning Bull SnapshotDecision invocation completed through CaseController, the shared C# factory and five operators, source-owned PostgreSQL projection, nonexecuting prepared-intent collection, physical worker exit and owned-resource retirement. Independent frozen Opening verifier v3 accepted all four target snapshots and twenty operator records, their canonical chains/group claim, the actual Long-one ES20261218 intent at 6002.25, and before/after absence of financial mutation. Twenty-eight source events and four finalizations were retained. No financial adapter submitted a trade; fills, closing position and PnL remain unqualified.

The exact input/evidence pins and acceptance report are recorded in `backtesting-inventories/2026-12-18/sp10-integration/first-opening-accepted-v1.json`. Earlier failed integration attempts and the first reader's JSON-casing rejection remain preserved; neither is relabeled successful. Qualified infrastructure corrections include exact profile transport limits, attempt-versus-store revision, ordinary-effect-versus-reset budget identity, epoch-fencing capability version, bounded evidence policy, early prepared-original preservation and an explicit 30-second audit drain budget. Strategy/economic Core and Domain owners remain unchanged in this slice.

SP10 remains in progress: the fresh-state repeat, all-target decision/stateful matrix and afternoon boundary cases require actual invocation and separate independent acceptance. SP11b has not started. Package progress remains **11/20, 55%**; DR1/SB1 and stopped Development/full financial lifecycle tests are preserved.

## 22. Focused morning/afternoon overlap component qualification

The requested [overlap regression](backtesting-inventories/2026-12-18/sp12-overlap/Focused-Overlap-Qualification.md) passes all four morning-direction/afternoon-policy combinations through the actual single actor and in-memory emulator. Both unresolved opening and adopted exposure reject additional entries without effects; the original attributed morning close leaves broker and actor flat. All 23 runtime tests pass, with zero skips; no production code changed. Controlled authority/exposure inputs mean this is component evidence, not scheduler, financial database durability or full lifecycle acceptance. SP13r now explicitly includes this regression against the qualified consumed lifecycle package. Progress remains **11/20, 55%**; DR1/SB1 and stopped Development/full application lifecycle tests are preserved.

## 23. Parallel integration preparation and retained SP10 cleanup failures

The isolated candidate contains new SP17 readonly query/presentation components (38 passing checks, including genuine retained four-target/twenty-result readback) and SP15 preserved-source tooling (15 passing checks and twenty matched selected original Raw12 tuples). The root verified all 284 pinned files in these two component receipts and the overlap receipt. These remain component/source evidence: normal query transport, native UI, actual historical workflow comparison and financial parity are not qualified. Candidate receipts are `.artifacts/sp17/readonly-query-components-v1/manifest.json` and `.artifacts/sp15/preserved-source-tool-components-v1/manifest.json`; legacy research originals remain unchanged.

Normal-reference preparation now includes a finite nonfinancial selection/collector/physical-clock role, actual public-root registration with all hosted descriptors removed before resolution, guarded executor/cache resolution, truthful idle audit lifecycle, deferred cache/emulator-store singleton construction and a readonly configured account-identity seam. The normal workflow projector also needed its advertised event types to derive from its actual descriptors; its hardcoded legacy-only override prevented audit-enabled startup. Focused qualification is retained under `.artifacts/sp11b/`. These are candidate infrastructure changes requiring new immutable reference/package qualification, not a Development rollout or SP11b closure. Actual normal committed audit delivery additionally needs owned PostgreSQL and NATS with the genuine projector lifecycle; the supplied worker's in-process delivery cannot substitute for it.

Actual v9 and v10 decision batches each accepted their fresh opening repeat independently, then stopped on the stateful case's private-resource retirement deadline. The stateful workflow/source observations are complete, but controller execution remains failed; fourteen remaining cases in each batch were not executed. Their complete failure evidence and independent verifier results remain retained under `.artifacts/sp10/offline-v9-batch-verification-v1/` and `.artifacts/sp10/offline-v10-batch-verification-v1/`. Owned private PostgreSQL was stopped after both failures. Coalescing restore output alone did not qualify the larger retirement; further controller-fence measurement and focused fixes precede a new admitted attempt. No timeout, durability, ownership or integrity check is waived to pass cleanup. SP10 remains pending and progress remains **11/20, 55%**; DR1/SB1 and stopped Development/full application lifecycle tests are preserved.

## 24. Retained v11 outcomes and admitted v12 integration

The v11 controller fixed private retirement without weakening ownership, hashes or timeouts: the opening decoded 23.27 MB in 1.477 seconds and the larger stateful case decoded 89.17 MB in 5.623 seconds. Full original persistence tests passed 88 checks alongside 37 control and 78 resource checks. The measured fix uses atomic authoritative control reads and bounded 256 KiB restore reads; it adds no authority/hash cache. Evidence is retained under `.artifacts/sp18/fence-final/` and `.artifacts/sp18/v11-first-cleanup-observation-v1/`.

The actual v11 batch stopped at Afternoon Bull Fade after synchronous projection exceeded the source-append budget. Its incomplete output remains a failure. Independent post-run verification with the separately reviewed pricing-oracle supplement accepts seven cases, rejects that incomplete case, and records eight as not executed. Five short-price expected leaves were corrected using pinned inputs and the original signed-debit rounding rules; no raw case, strategy output, original expectation file or financial lifecycle oracle was changed. Both the earlier rejected expectations and the new supplement remain preserved. Override guard tests pass 13 checks. The pinned post-run wrapper is `.artifacts/sp10/offline-batch-verifier-execution-v4-oracle/manifest.json`, SHA256 `370bbc086ae5c8580c028103aee879e03cce0b3984afdeb28c0f7420cae6082a`.

The admitted v12 worker separates source persistence from bounded, non-durable FIFO projection, matching the normal queued delivery boundary. Source and projection each receive 256 MiB of the same 512 MiB total budget. Original append and drain timeouts remain unchanged. Completion requires both queues drained, source/projection counts reconciled and owned workers joined. Root qualification passes 43 runtime checks and five identity checks, with one explicitly unexecuted private-database fixture; separate queue/profile and worker checks pass 13 and 23 checks. The actual v12 sixteen-case invocation stopped at case seven during control-head publication after worker readiness, before business admission. The preserved revision-nine head temporary identifies the attempted WorkerRunning commit; a transient Windows replacement failure is under investigation. Independent frozen verification accepts the six completed cases, fails the seventh and records nine unexecuted. The exact batch is `.artifacts/w04/private/components/sp10-batch-bcbe240f79a045918f0f237a7006272c/`; verification is `.artifacts/sp10/offline-v12-batch-verification-v1/`. Its owned worker joined and PostgreSQL stopped. This is not complete matrix acceptance. Normal audit/query/native presentation and financial lifecycle acceptance retain their independent gates. Progress remains **11/20, 55%**, with DR1/SB1 frozen and Development/full financial lifecycle tests stopped.
## 25. Atomic head publication and baseline preservation

The v12 control-head denial was reproduced on Windows by holding a reader without delete sharing; releasing the reader permits the same atomic replacement without changing ACLs. The isolated persistence fix rechecks the original head, immutable temporary/snapshot bytes and live owner while reusing the original two-second mutation-lock budget. Permanent denial, changed head, corrupted content and nonreplaceable targets fail closed; failed temporary materials remain preserved. Bounded aggregate, last-contention and last-failure diagnostics survive later successful commits and are included in both controller evidence paths.

Focused publication tests pass ten checks, the unchanged original persistence suite passes 88, and controller regressions pass 37, with zero failures or skips. Root independently verified seventeen qualification pins in `.artifacts/sp18/head-publication-v13/qualification-v2.json` and retained `.artifacts/sp18/head-publication-v13/root-review.json`. Root binary comparison of 167 worker DLLs and 95 controller DLLs shows only persistence and controller diagnostics changed from v12; no DLL was added or removed. The new immutable v13 package is admitted for the sixteen-case nonfinancial decision batch; actual matrix acceptance remains pending.

Fresh verification of DR1/SB1 source and package manifests passes all 40,797 indexed file checks across seventeen scopes, with no mismatches. The receipt is `.artifacts/sp18/preservation-after-overlap-v1/verification.json`, SHA256 `c2e6e5ec5aafb12f46b7cff3f4fad335b660091dcc9eff01c270d3fc782cd668`. No Development or full financial lifecycle ran. Package progress remains **11/20, 55%**.
## 26. SP10 supplied-snapshot decision/sequence closure

The [qualification receipt](backtesting-inventories/2026-12-18/sp10-integration/decision-sequence-qualification-v1.json), SHA256 `8876668cdaa2a7be0f3bdb6ae25ddd921fc906c73bfb03d64b3565552619a5d4`, accepts all sixteen cases on frozen v13 binary owners and declared profiles: 26 groups, 104 snapshots and 520 operator decisions. Independent post-run verifiers check source/SQL recording, exact outcomes/explanations, group claims, prepared requests, worker join, preserved originals and owned-resource retirement. An identical opening repeat has distinct run/database/principal, empty starting rows and the same case/profile/package and starting schema/financial fingerprints. This is nonfinancial decision qualification.

The original batch completed fourteen cases, then rejected a wrongly assigned cross-window profile before evaluation; that failure remains preserved. The two corrected-profile cases and repeat ran in fresh owned resources on the same immutable binaries. A new pre-infrastructure case/profile guard prevents recurrence. Acceptance selects explicit accepted attempts and never relabels the failed original batch successful.

Separate immutable oracle supplements independently correct five signed-debit price leaves and one Regime tuple's two leaves. All 100 Regime rows across fifteen cases were audited: 15:00 belongs to Afternoon Bear's second window, but the captured Up wave requires NotEligible/RD.WAVE_DIRECTION. The other 499 matrix tuples, raw inputs, group/claim expectations and original financial oracle remain unchanged. The boundary verifier admits only exact original/qualified source seals and reviewed price identities; 102 checks pass. Separate pricing and tuple override guards pass thirteen and eighteen checks. Expected results are never executing strategy inputs.

SP11b normal-host delivery, SP11c/SP12 financial packaging/adapters, SP13 financial lifecycles and real feed/UI/research claims remain separately gated. DR1/SB1 remain preserved; Development and full financial lifecycle tests remain stopped. Current progress: **12/20, 60%**.

## 27. Continued integration after the overlap regression

The overlap regression remains qualified only at the component scope in §22. Root verified 49 frozen pins for the financial-protection component and 1,283 frozen pins for the owned native-source component. Neither result enables financial execution or proves actual native/feed integration.

The owned nonfinancial normal-audit v4 attempt (`sp11b-normal-01a145d0538f4b09b33ad9d3c26ae741`) failed because synchronous disposal of the async-only projector masked its primary driver failure. New v5 fixes asynchronous disposal under the original cleanup budget and retains primary versus cleanup failures. Its real-projector and failure-retention regressions pass; root verified 656 package/source/evidence pins.

The actual v5 attempt (`sp11b-normal-efbb0d72c8f44abf99c3877452084a6c`) then exposed the original missing MicrosoftDI-to-SimpleInjector binding for the actual normal workflow projector. Both failed attempts retained their original evidence, completed owned preservation/retirement, joined their children and owner, and have root OS receipts confirming owned processes and ports absent. Neither is normal-audit acceptance evidence. The next normal-only compatibility bridge must resolve the same genuine normal singleton, declare the binding difference, and qualify the full audit-service graph; the current candidate shared factory correction requires its own later reference qualification.

No additional work package is closed here. Progress remains **12/20, 60%**. DR1 and SB1 remain frozen. Development and full financial/application lifecycle tests remain stopped.

## 28. SP11b owned normal-audit delivery accepted

The v6 owned nonfinancial normal-audit attempt completed and retired successfully. [Independent offline verification](backtesting-inventories/2026-12-18/sp11-normal/actual-normal-v6-offline-verification-v1.json) accepts all 28 original source events, four snapshots, twenty operator decisions, four finalizations and one group, including exact original source GUID/type/stream/revision/payload/encoded hashes and canonical projected content. The actual normal projector started, caught up and stopped; no strategy evaluation or financial execution occurred. Preserved original files, complete PostgreSQL dump and decode readback, actual owned retirement and independent final OS absence receipts pass. Prior failed attempts remain retained.

The package preserves the qualified old Core/Domain/Runtime owners and declares its normal-only MicrosoftDI-to-SimpleInjector compatibility bridge to the same genuine projector singleton, with explicit disposal ownership. The separate current-candidate shared factory correction is not consumed by this package and still requires new reference qualification. SP11c/SP12 final financial qualification remains open.

[Observed timings](backtesting-inventories/2026-12-18/sp11-normal/normal-v6-qualified-measurements-v1.json) record 28 committed/caught-up sources, maximum commit 132.4801 ms, maximum projection-readback 534.3557 ms and 47.3577384 s whole controller/wrapper execution including setup/preservation/retirement. SQL statement counts and operator CPU attribution remain NotInstrumented; these are not full trading-lifecycle timings. SP18 is not closed.

This closes SP11b only, not the entire SP11 package. Progress remains **12/20, 60%**. DR1/SB1, stopped Development and stopped full financial/application lifecycle tests remain preserved.

## 29. Explicit native financial-source component

The new native journal bridge passes 24 focused checks and retains 280 exact source, test, dependency and evidence files in `observed-native-journal-component-v1-20261220T0322143941767Z` (manifest SHA256 `a338e73829ac711be527ffe5c084e6ca877005fa605d6b585152fc677f43897b`). It observes actual epoch-interface Apply outputs, requires original committed source associations before ACK, records ACK evidence only after the underlying call returns, and distinguishes raw record, assigned Apply sequence, native trade ordinal and journal ordinal/revision. These tests use controlled epoch/receipt ports and real immutable input files; actual native process, actor persistence and financial execution remain unqualified.

The opt-in durable fact route requires capture-only activation, disabled entry admission, authentic current replay origin and explicit finite detector calibration. It uses the existing fact calculation, persists the declared calibration identity, and rejects changing mode/calibration or retroactively qualifying a legacy prefix. Missing indicator publication IDs remain missing. The legacy false-mode fingerprint and activation encoding remain unchanged. Combined source/codec/bounds/legacy tests pass 92 checks, with one explicit actual-PostgreSQL skip, plus 18 fact/origin/wire/calibration checks; exact V9 component evidence is retained separately.

The source-data inventory found original snapshot ATR14=10 but no declared per-raw-record ATR trajectory. A NEW SyntheticControlled case-data policy will explicitly hold that supplied value across the controlled tape, referencing its original snapshot value/bits and exact raw roster. This is authored synthetic test data, not reconstructed historical data or a legacy research parity claim. The original cases and financial oracle stay preserved. Actual SQL/native and financial gates remain pending.

The previous normal-audit closure's historical plan bytes were preserved separately before this documentation update. Progress remains **12/20, 60%**; no additional package is closed. DR1/SB1, stopped Development and stopped full financial/application lifecycle tests remain preserved.

## 30. Actual bounded original-source SQL qualification

The [owned PostgreSQL source probe](backtesting-inventories/2026-12-18/sp12-source/bounded-source-actual-qualification-v1.json) passed through actual original event writes, production bounded SQL/cursor/codec checks, restricted role and foreign-database HBA checks. Original archives, complete dump decoding, database/principal retirement and final process/port absence were retained. Root independently repeated the offline review: all 2,281 admitted inputs and 2,301 checks pass. The actual probe took 7.2617307 seconds, with observed peak private bytes 72,617,984 and eleven processes. No strategy, native worker, financial owner or Development application started.

The [declared synthetic calibration](backtesting-inventories/2026-12-18/sp12-source/declared-native-calibration-qualification-v1.json) covers all 1,706 trade rows in the 1,710-record source. Its explicit versioned policy holds the original snapshot's supplied ATR14=10; quote rows receive no invented calibration. Three component checks use the actual held-input loader and unchanged normal detector, producing zero strategy decisions. This is not recovered historical ATR or legacy research parity. Raw versus native trade ordinals still require genuine process evidence before source-coordinate materialization.

Actual native source/ACK/journal association, real paper-owner setup, positive protected recovery, final shared-reference/package qualification and financial lifecycle gates remain open. No additional work package is closed. Progress remains **12/20, 60%**; DR1/SB1 and stopped Development/full financial lifecycles remain preserved.

## 31. Actual normalized tick storage and financial clock boundary

The isolated PostgreSQL normalized-tick component passed actual committed-column/payload/quote reconstruction, duplicate idempotency, tamper/conflict rejection, exact restoration, whole-database archive/decode and independently observed database/principal retirement. Root independently accepted 2,165 offline checks in candidate `.artifacts/sp16/raw-sql-root-independent-review-v2/qualification.json` (SHA256 `cfa0a9954473ce3469fdb54ffb7d2edc4d006fab1f0d5eed9a95c6778baba45e`). This is controlled source DTO storage evidence; actual native publication and normal-actor integration remain separate.

The financial native-journal bridge now uses TIM03 ceiling representation for availability observations and command origins, retaining exact raw nanoseconds and native event/receive conversions. Twenty-nine controlled boundary/journal checks pass; the immutable component is `.artifacts/sp12/observed-native-journal-ceiling-clock-v1/sealed/qualification.json`, SHA256 `a4ac1ad70002ed39390cf9387764f94fd47f4321576e5d0490ccfcfd4938d6d1`. The actual native clock/normal source/financial combination still requires final-package qualification. Earlier failed probe attempts remain preserved; none is relabeled successful.

These component results do not close SP11, SP12 or SP16. Progress remains **12/20, 60%**. DR1 and SB1 remain preserved; Development and full lifecycle tests remain stopped.

## 32. Actual Rust mapping-only qualification

The [native mapping qualification](backtesting-inventories/2026-12-18/sp16-native-mapping/Native-Mapping-Qualification.md) records all 1,710 actual input/ACK pairs, independently reviewed through 24,802 checks and 608 pins. It distinguishes raw order, Apply sequence, new native trade ordinal and cached read-cut state; quote-only record 1471 creates no new trade or journal association. Both actual processes stopped. The explicit empty native-history protocol model grants no indicator, original-journal, financial or full-feed readiness; those gates remain separate. Progress remains **12/20, 60%**; DR1/SB1 are preserved and Development/full financial lifecycles remain stopped.

## 33. First source-derived research workflow group

The [first research group](backtesting-inventories/2026-12-18/sp15-first-source-group/First-Source-Group-Qualification.md) completed actual PostgreSQL auditing/retirement and independent exact comparison of sixteen source fields. Four Regime decisions lacked session evidence; sixteen downstream records were blocked. This proves source/audit plumbing only, not a happy trade or legacy/native/financial parity. Genuine calendar/configuration/preparation inputs remain pending. SP15 stays open; progress **12/20,60%**, DR1/SB1 preserved and Development/full financial lifecycles stopped.


## 34. Corrected shared normal audit integration qualification

The new shared candidate normal audit delivery is accepted to its nonfinancial scope. The reviewed package is `normal-shared-reference-v1/20261220T060830980100Z` (qualification SHA-256 `433d77fc1d64bef6ca11b22f9f73dce43bc722634edf1ac1e0dbda55440b2432`). It selects the genuine committed-revision projector `e19ba005cdb5d511cf8ae102a739421908b5a6bf671baa053b3ce5655ab203f2`, final Analytics `03d63cf33ac208e17444adc6d06dddc9baedf5f216fe1cdddba6b81902a04e94`, and the shared factory without the prior compatibility bridge. Projection guards and supplied source bytes remain unchanged.

The actual owned attempt `sp11b-normal-927949aea7044e44b2472c74e860bf13` completed, joined, preserved its evidence, performed its fresh reset and retired its database/principal. Root separately observed the original owner and child absent and ports 15432/14222 free after PostgreSQL stopped. The independent frozen offline verifier accepted 28 original source events, four snapshots, twenty operator records, four finalizations and one group, including unchanged financial state and full archive/decode/retirement evidence. The report is `.artifacts/sp11b/actual-normal-restored-shared-offline-verification-v2.json`, SHA-256 `254e164fa5097941c5a3dee09be723c634edd4a0506adb9e3625422356166fcb`.

The verifier uses the newly qualified profile contract; its correspondence checks are unchanged, with twelve focused guards passing. The old frozen verifier correctly rejected the new `NormalFactory` field, and that rejection remains retained. The new verifier component qualification is `.artifacts/sp11b/normal-offline-verifier-shared-v2/qualification.json`, SHA-256 `fc8b6ecf86c432c64bb15b7263730a947b2532f61042250c0852aac083e5ec17`. Earlier failed actual attempts remain separate and unsuccessful.

This closes the affected normal audit delivery requalification gate only. It does not execute a strategy decision, start Development, establish financial readiness or complete SP11. The new shared decision matrix and final financial/native/source integration remain pending. SQL statement counts remain explicitly uninstrumented. Progress remains **60%: 12/20 work packages**. DR1 and SB1 remain preserved; Development and full lifecycle tests remain stopped.


## 35. Actual established-work PostgreSQL component qualification

Owned nonfinancial attempt `sp12-established-db-de6ac5eb97e64ed09ecd3e363321e1ce` passed 31 actual kernel/clock/database ownership checks and ten controller checks with source owner DLL `211ef10a…` and runtime connection limit four unchanged. This covers original post-seal work, rejected new work/foreign frames/run/generation, queued cancellation before SQL, unfinished physical transaction retention after waiter cancellation, and actual joins. Nine delegate entries were observed; complete driver SQL statement count remains NotInstrumented. The separate administrative final observer used the exact owned database, repeatable-read and a read-only transaction; it did not take a fifth runtime connection. The failed V2 attempt remains retained, with its successful inner mechanics and rejected fifth-runtime-connection reader distinguished.

Root's frozen offline review verified 2,046 checks/pins, actual preservation and whole archive, independently decoded the saved canary value two, and confirmed actual database/principal retirement. Controller 34100 and private port 15432 were separately observed absent. Report `.artifacts/sp12/established-db-owner-component-v3-20261220/root-actual-frozen-offline-review-v2.json`, SHA-256 `4128075b27f2b43db1f7558b1b3676ecc899980d2a21c3b367b933ad77cfe0f9`. This qualifies database mechanics using the real protocol qualification kernel, not normal financial-root installation, broker/native/NATS/frame propagation or a financial lifecycle. Those gates remain pending.


## 36. Final shared decision matrix independent acceptance

The affected shared-reference decision/control gate is accepted on the corrected shared package: all sixteen cases plus the separate fresh opening repeat passed independently. Root verified the frozen offline tools and invoked them separately against the retained actual originals. Main matrix totals are 26 groups, 104 snapshots, 520 operator decisions and 728 source events. Seventeen actual empty baselines, databases and principals are distinct across matrix and repeat. Expected source data and economics were unchanged; no old tuple/price override was reapplied.

Root acceptance report `.artifacts/sp11c/root-shared-reference-decision-acceptance-v1.json`, SHA-256 `c23a7deb4f63a823e36653b8f38d401522a866153a1584d1afc70a72c6333ced`, references the independent sixteen-case and repeat summaries. Frozen verifier qualification SHA-256 is `717653876c32613fd5bd66dbafdf6bac8dc8dd9f0c6ecb02d0e7f30ff3cb6b18`. Controller terminal/join/evidence, actual finalization, financial absence, whole archives/decodes, preservation and database/principal retirement were checked. The initial copied-package metadata path failure remains failed and separate; the successful admission references unchanged original artifact paths/bytes through distinct exact BootstrapReady manifests.

This closes the affected SP11b shared nonfinancial decision/control requalification, not SP11c final financial freeze or the whole SP11 package. Portfolio submission/full financial lifecycles remain unqualified. Progress remains **60%: 12/20 work packages**. DR1/SB1 remain preserved; Development and full lifecycle tests remain stopped.

## 37. Ongoing actual source-journal qualification

The requested overlap component passed 23 runtime checks: all four morning/afternoon pairings reject afternoon entries while the morning submission or position is open, with no rejected-attempt financial side effects; the original morning close leaves actor and emulator flat. This remains focused component evidence, not scheduled/full financial qualification.

Actual integration exposed a same-price native trade omission. New bridge `78d2a507a8e878b3b6fe13c5763c665d0493170fb08b22ad2cce91eb6f1260d3` includes genuine Update2 trades while retaining identity, original-byte, raw-coordinate and commit-before-ACK guards. Eighty-five focused bridge/normal-owner checks passed; the original bridge remains preserved.

Owned source attempt `sp16-source-journal-b60dc5424d05484d9ef5650aea66249e` passed the previously failing trade boundary, then failed with PostgreSQL SQLSTATE 53300 in the normal original-journal reader. Pool identity/ownership remains under investigation; the four-connection limit is unchanged. The attempt remains failed. Its owner joined, whole-database archive/decode and database/principal retirement completed, and NATS access was revoked. Separate controller/private-listener stop receipt SHA-256: `a19c6a9b75752ee5be72eb97059f582b689b943cbd93881070d2fd7e4b289032`.

The controller now binds the original source budget before provisioning and uses the same provider for retirement. Thirteen focused controller guards passed, including original identity retention and unbound-reset rejection. This fixes the previous secondary retirement failure without extending source admission or budget.

Progress remains **60%: 12/20 accepted**. Source/financial integration gates remain open. DR1/SB1 are preserved; Development and full financial lifecycles remain stopped.

### 38. Focused overlap and read-only presentation qualification

The focused SP12 overlap component passes23checks across all four morning/afternoon pairings. A pending morning submission blocks an afternoon entry with PendingOrUnresolvedSubmission; an adopted open morning position blocks it with OneContractCapacityExceeded. The rejection creates no extra orders, holds, cash movement or journal revisions. Closing the original morning position leaves both the single actor and the in-memory emulator flat. This proves actor/emulator overlap behavior; it does not substitute for the stopped full PostgreSQL/NATS financial lifecycle qualification. Evidence: sp12-overlap/Focused-Overlap-Qualification.md and candidate .artifacts/sp12/morning-afternoon-overlap-components-v1/manifest.json.

The actual SP17 read-only presentation run sp17-presentation-0931da17da0d467ab420276b18bcedac completed and retired its owned resources. A real Rust window rendered45frames, reading four recorded evaluations and20operator rows through the normal NATS/PostgreSQL query actor (10read-only transactions). The normal status path appended four distinct messages and suppressed one duplicate. Original timestamps were displayed, and risk approval was distinguished from a broker submission. ES/VX/Outlook visual inputs were explicitly SyntheticControlled.VisualOnly. No strategy reevaluation or financial command ran. The independent root review is candidate .artifacts/sp17/actual-ui-v12-root-review-v1.json SHA061045e2b334f2548414c7e4a0b388bae5a2bca5b6b8e40be010a6f099e554f7.

SP17 remains open for actual partial/waiting/source-coverage/detail-refresh qualification and later financial receipt UI evidence. The overall accepted package count remains12/20(60%). Development and full financial lifecycle tests remain stopped. DR1 and SB1 remain frozen.

### 39. Continued nonfinancial qualification

The isolated native SDK probe passed under the original finite profile: distinct worker/book epochs, genuine definitions, explicit empty-book warmup, an initial SDK clock and exactly20 original136-byte records. Both original controller and native process joined and were independently observed absent. Root receipt: candidate `.artifacts/sp12/native-only-epoch-sdk-owned-recipe-v1/owned-mutable/root-native-sdk-invocation.json`, SHA256 `7fb42426e4621477c19cf911e17970cab1644d11ab744b619e4c4210d8ca979c`. This is narrow startup/SDK proof. No INPUT apply/ACK, strategy, broker, PostgreSQL or NATS ran; financial-native-session qualification remains open.

The native-session component passed21 guards; its executed closure and sources are frozen at candidate `.artifacts/sp12/financial-native-session-component-v1/sealed/qualification.json`, SHA256 `f7b7ffcd73ad998b43e25370a7739e9cd0b208c9512c2961f31585a7b2b85eb3`. The explicit action-tape component passed11checks. No actual financial acceptance is inferred.

Source attempt `sp16-source-journal-7b5897f2d4da4f25bbef54359163a08a` accepted all1710source ACKs and1706commands, joined its workers and passed after-observation without unclassified rows or financial effects. It remains failed because complete-database capture exceeded its separate30-second deadline. The partial dump is retained and is not qualified restore input. Bounded logical dump batching is being qualified without changing that deadline.

Prepared-history publication remains open. The catalog-origin rejection is fixed. A narrowly owned metadata policy now addresses the next concrete development-only parameter-policy denial, with genuine first-call and denial checks passing. The new actual isolated preparation run is in progress; it is not yet accepted.

Overall acceptance remains **60% — 12 of20 work packages**. DR1/SB1 remain frozen; development and full financial lifecycle tests remain stopped.

### 40. Snapshot materialization compatibility and preparation diagnosis

The native-session component and snapshot action reader now use the same frozen materialized-case common contract and native driver. Their actual executed closures were checked for the exact common and driver DLL hashes before sealing. All34 component checks passed with zero skips:21 native-session guards and13 action-reader checks. The new reader binds the prepared snapshot-only inputs while retaining the originally admitted template pin. It preserves authored action identity, source ordinal and time; an altered action time is rejected. These checks do not assert actual financial initialization, fills or durability.

Evidence in the candidate: `.artifacts/sp12/financial-native-session-component-v2/sealed/qualification.json` SHA256 `b0e6c08874148381173755860e298649e7bfcfeb6d3ccb234c7ebf2fc69603d6`; `.artifacts/sp12/financial-runtime-adapter-component-v4/sealed/qualification.json` SHA256 `4507225372f6b32553a2f73c1b5b315ae8d2c259bcf2cfec6492936ba1f1ffc2`.

Preparation attempt `sp11c-preparation-b497e621399348088e285adaa2f11d89` remains failed. The owned parameter-policy correction allowed actual ParameterSetCreatedEvent version461 to commit, exposing the next missing harness dependency: Query.ParameterPreparationQuery.GetParameterCommandEvidence had no registered normal query actor. The actual NATS fault confirms this missing route. The actor-family and exact route corrections are being qualified before another attempt.

The failed preparation's original database was not restarted. A copied, authenticated read-only diagnostic cluster supplied the exact committed parameter fact and normal metadata rows, then stopped. Its2109 original source files remained unchanged. The payload's empty Id and legacy compatibility typename are authentic owning-code conventions; qualification therefore uses exact typed command/entity/stream/subject/version association rather than relaxing general fact identity checks.

Overall acceptance remains **60% — 12 of20 packages**. DR1/SB1 remain frozen. Development and full financial lifecycle tests remain stopped.

## 41. Revision 1.4 F0–F3 Morning Bull readiness checkpoint

The [readiness checkpoint](backtesting-inventories/2026-12-20/snapshot-f0-f3-rev14/Readiness.md) records accepted F0 inventory/preservation, pinned F1 fixture contracts, implemented and focused-tested in-memory capture/dispatch components, and a coherent compiled component candidate. Four candidate builds pass, with focused fixture, capture, dispatch and inherited bootstrap checks; no full new-root financial invocation or lifecycle readiness is claimed. DR1/SB1 fresh preservation passes 40,797 indexed entries with zero mismatches.

F3 remains blocked by two exact ownership contracts: genuine startup requires the financial qualification its own observations must establish; strategy audit deferred work/SQL permits remain tied to the financial frame. A concrete aggregate financial adapter/factory and affected pretrade qualification also remain. No gate, financial durability or protection check was bypassed. Development and lifecycle tests remain stopped; F4 is not authorized. Morning Bull profit remains first. Accepted package progress remains **12/20 (60%)**.

## 42. Revision 1.5 research-first checkpoint

Exact legacy entry parity is currently blocked by the [verified source-trigger contract mismatch and proposed resolution](ES-Daily-Strategy-Data-Snapshot-Research-Trigger-Decision-v1.md). The original raw-tick research can enter between ITI publications, whereas the new ITI-only route correctly closes an already-passed first crossing. This requires an explicit source-event contract decision, not weaker eligibility or fabricated ITIs. Preserve the failed/partial diagnostics; no all-four C# parity pass is claimed. The research companion lists the complete subsequent delivery sequence.

Research R0–R7 now takes priority. Financial F3 is paused and retained, not qualified. Subsequent independent audit SQL and focused protocol/native/cleanup corrections do not turn earlier failed startups into passes. The latest retirement-root component compiled and passed fifteen focused broker checks; no final successor lifecycle package/readiness was accepted. Private processes from failed attempts are stopped, with originals preserved.

Frozen baseline reproduction matches original Morning Bear all-paths/accepted-trades and four-family trades/offers byte-for-byte: 428 combined trades, including 73 Morning Bear. Four original runner/verifier commands exited zero. Root verified actual outputs and 4,429 original archive blobs (14,384,398,133 bytes) unchanged after execution. This proves frozen setup/outcome/raw-exit/cost/capacity/account-curve reproduction, not fresh per-ITI all-four C# generation. Historical interpreter binary identity and missing original intermediate traces remain limited.

The real C# diagnostic retained 121 groups, 484 snapshots and 2,420 operator decisions before a later quote-generation metadata failure: zero of four full sessions completed. Focused corrections now preserve certified no-wave states, separate genuine PV/H2 qualification, actual pressure reasons, and quote generation. Independent partial comparison exactly matches the available Afternoon Bull pressure/history/acceptance fields, while proving the earlier Morning Bull trigger gap. Authentic definitions for all nine contracts cover all 499 sessions through the existing compiled normal parser/mapper; catalog-publication availability remains an explicit research model. A fresh retained-group component evaluation using the normal definition projection reaches Afternoon Bull `Eligible → Eligible → Selected → Composed → RiskApproved` with no technical stops or financial effects. These component/partial results are not a trade or full-session pass. A fresh read-only verification passes all 40,797 DR1/SB1 source/package entries and eight frozen configuration receipts. Development and financial lifecycle tests remain stopped; overall acceptance remains 12/20 (60%).

**Checkpoint navigation:** Sections 43–47 below preserve historical four-session and in-progress corpus evidence. Section 48 records the final 499-session result and governs current status.

## 43. Shared serialized dispatcher — four-session research checkpoint

The isolated candidate implements one bounded volatile entry dispatcher for genuine ITI completions and native price milestones. Four immutable strategy snapshots are captured before enqueue; one trigger batch owns the worker at a time, with the existing four-target coordination inside that batch. Overflow, expiry, cancellation and duplicate/conflict dispositions are explicit. No durable intent, retry or strategy replay was introduced. Original raw financial/exit processing remains outside this worker; a focused test triggers the actual trailing-stop kernel while entry work is blocked.

The definitive pinned research run exited zero. All four queues joined, with maximum one active entry batch and zero rejected, expired or failed batches. Every session finished flat, with zero technical stops or missing operator decisions. The independent comparisons pass the declared source/opportunity/fill-cost/trade/account observable scope through the same C# workflow:

| Session | Raw rows | Trigger groups | Simulated trades | Net after modeled costs | Observable comparison |
| --- | ---: | ---: | ---: | ---: | --- |
| 2024-12-04 | 270,997 | 139 | 2 | -734.00 | ExactMatch |
| 2024-12-18 | 171,798 | 976 | 2 | 691.00 | ExactMatch |
| 2025-01-03 | 392,343 | 686 | 3 | 236.50 | ExactMatch |
| 2025-02-27 | 921,264 | 1,340 | 2 | 1,441.00 | ExactMatch |

Totals: 1,756,402 raw rows; 3,141 trigger groups; 12,564 immutable snapshots; 62,820 operator decisions; nine simulated trades; net 1,634.50. Runtime was 1,382.56 seconds with approximately 3.479 GB of full workflow traces. These measurements do not establish production latency. The four strategies are represented; these sessions do not replace the complete 499-session corpus or financial lifecycles.

Comparison retains raw values and compares policy roles explicitly. Morning Bull's original logical entry cap is not a broker fixed-profit target. Morning Bear's original DD2000 policy is compared against the actual prepared instruction's 2,000-dollar drawdown limit; the original null point distance and actual nominal 40-point diagnostic are retained, rather than filling one from the other. Its original auxiliary wave target remains distinct from a broker fixed target. Original intermediate snapshots/operator/instruction traces and additional diagnostics without corresponding actual evidence remain NotQualified; no full-pipeline legacy-parity claim follows. The initial failed projection and earlier mismatching component runs remain preserved.

Normal startup qualification also found and fixed the missing price-ingress constructor injection, then authenticated original nanoseconds from the retained epoch/ordinal/contract/session/source identity. Original completion timestamps and requested cursor diagnostics remain separate. Missing/conflicting bindings still create four snapshots with unavailable native facts. The existing four-argument constructor ABI remains. All 59 affected focused checks pass, including actual normal registration with blocked strategy work. This fixture does not start a host, database, WAL or broker operation and does not qualify normal financial startup.

Evidence is in the candidate:

- `.artifacts/research-parity/serialized-entrycap-four-session-closure-v1/receipt.json`, SHA-256 `aad27d089dd7a059bc277ed272ea82e26e195167f7d23afc715fc76b1566896f`.
- `.artifacts/research-parity/serialized-entrycap-v1-independent-comparison/`: the four independent comparisons, including February's source-pinned cash-DD projection and negative comparator tests.
- Aggregate `all-four-independent-receipt.json` in that directory: SHA-256 `32af0abeb1ec4a1a5de3f73a752d19276ddd410344682f0299b2ea05bffcd7b5`; all four requested observable comparisons pass. Strategy trade counts are Morning Bull 3, Morning Bear 1, Afternoon Bull Fade 2 and Afternoon Bear Extension 3.
- Whole-trace `all-four-actual-record-readback-proof.json` in that directory: SHA-256 `3692ba9f53dff3e039d38cf6c1e90a1a0ec5c72efae52ba38adb8d29224a9f53`. The executed streaming verifier directly checks all groups, four snapshot identities/hashes, five unique evaluated operators per snapshot, exact source-event group sets and capture/worker timeline bindings.
- Narrow `all-four-operator-explanations-proof.json` in that directory: SHA-256 `0198769251faad6e502ac63a1e8e34889f4041220a5ab9d3f362ba1ac41d8d24`. The separate read-only reviewer checks all 62,820 actual records: zero missing, null or whitespace-only reason codes or explanations. No runtime rerun or automatic text replacement occurred.
- `.artifacts/research-parity-v15/source-v29-proof-v1/receipt.json`, SHA-256 `1257785c6dae3c08615084e889098eade4a0de4ac32981b4b5b0460713a0bbd4`; root independently checked all 73 recorded current pins.
- `.artifacts/research-parity-v15/root-frozen-reference-verification-v2.json`, SHA-256 `01c142bf3fe9e5c9c2a8b62b3336bb4d851a3aaa5fb442babf98591a6b899385`: all 40,797 original DR1/SB1 entries and eight configuration receipts unchanged.

The research run remains pinned to v27. Normal-only registration/clock corrections are sealed separately in v29; unchanged source/bootstrap/economic files and identical Domain/Contracts modules establish the stated scope of reuse. This is not a claim that the two whole Core modules are byte-identical or that a new normal reference has been deployed.

Next research gates are the full declared corpus, bounded lossless trace storage/runtime preparation and minimal owned research qualification. The subsequent financial, real-feed, UI, performance and rollout steps remain in the research execution companion. SP15 is not accepted from these four sessions. Overall acceptance remains **60% — 12 of 20 packages**. DR1/SB1 are preserved; development and financial lifecycle tests remain stopped. No commit, push or rollout was performed.

## 44. Full 499-session research verification in progress

The user authorized the complete corpus after the four-session checkpoint. One controller was launched at `D:/IFM-Research/codex-runs/full499-compressed-v1`, with eight bounded independent daily workers. The original full manifest contains 499 unique sessions and 238,130,273 raw rows. Each daily worker retains all four targets, one shared intraday account/capacity state, immutable snapshot capture and the existing serialized entry route. Daily independence follows the pinned original research convention; portfolio statistics are combined chronologically by the independent reviewer. No accepted trade roster or expected outcome is a runtime input.

The compressed runner is a fresh successor, not an overwrite of accepted v27. Root verified all 216 input/runtime pins and that all eight non-runner source/economic modules are byte-identical to the four-session reference. Changes are limited to lossless trace storage and process control. Launch configuration: candidate `.artifacts/research-parity/full499-launch-preparation-v3/launch-config.json`, SHA-256 `f58abba399ac5526b0b87635c92df418919e7d07e58350aef95b6c0b3f24094b`; root review `root-launch-review.json` alongside it. Completed daily receipts pin every output; interrupted/failed originals are retained. There is no automatic failed-session retry. Stopping admission drains active workers; continuation can reuse only identically bound completed sessions.

The real four-session storage roundtrip reproduced all original bytes and reduced 3,478,904,248 bytes to 341,518,084 bytes. The sampled full-corpus trace estimate is 42.6 GB, not a guaranteed upper bound. Fresh output is isolated from Docker/database paths, with a 50 GiB free-space guard. Complete gzip footers and explicit format/length metadata are required; partial traces cannot be accepted as complete. Proofs: `D:/IFM-Research/codex-runs/storage-qualification-20261221-v1/receipt.json` and `storage-format-20261221-v3/format-proof.json`.

Independent review covers exact 499-session membership, original raw source geometry, observable trade/candidate fields, all five explained operators per snapshot, source/capture/worker bindings, flat final state, exact frozen trade roster and original chronological cents/extrema/drawdown statistics. All 499 source sessions retain raw12 pins, including those additionally using CSV input. The 294 genuinely empty archived three-policy candidate partitions are labeled `NoSavedCandidateFieldsToCompare`; this is not invented intermediate parity. Original complete intermediate traces and extra Morning Bear experimental diagnostics remain outside the previously qualified scope.

No full-corpus verdict or additional package acceptance is assigned while execution/review is incomplete. Overall acceptance remains **60% — 12 of 20 packages**. DR1/SB1 are preserved. Development and financial lifecycle tests remain stopped.

## 45. Full-corpus admission difference and cold-source correction

The initial full run stopped new admission at its first independent mismatch and drained all 23 started children, each with exit zero. The controller and child processes are absent. Outputs remain under `D:/IFM-Research/codex-runs/full499-compressed-v1`; 476 sessions were not started. Fourteen sessions passed the original strict review before December 20 exposed an extra Afternoon Bull Fade trade. These partial results are retained, not a full-corpus pass.

Two different issues were established. First, the original study latched day eligibility at its first RTH observation and excluded December 20 because EMA200 was not ready then, even though it became ready later. The user explicitly chose to keep the current workflow and report legacy-excluded days separately. The authenticated original effective study roster contains 482 evaluated sessions and 17 excluded sessions, including eleven later-date overrides of the original native flag. Original 428-trade comparisons and statistics must use the 482-session study roster; current-workflow statistics use all 499 sessions. Saved study eligibility is read-only comparison coverage and never a runtime strategy input or gate. The original reference and every raw comparison verdict remain preserved.

Second, the research source adapter incorrectly coupled native ATR availability to full EMA readiness. It omitted 66 genuine RTH events before 10:40 on December 20 and shifted later native wave identities. The isolated research-only correction separates actual ATR/native publication from missing EMA seeds. Core, Domain, Contracts and economic workflow modules remain unchanged. The corrected source reproduces the original selected Bull/Bear DC/extension event tuples by row, nanosecond, price, mode and direction. All 209 ATR decimal checkpoints match; 23 one-ULP published threshold differences remain explicitly recorded without tolerance or tuning. The proof does not claim threshold bit identity or identify an unproved historical JIT cause.

Faithful early ITIs expose real cold-start `InputUnavailable` decisions. A preserved focused run recorded 112 groups and 2,240 actual decisions before the former strict research-health assumption stopped it. The new research readiness qualification must retain every snapshot, operator decision, explanation and raw health counter. Only independently proved causal indicator-seed absence can be recorded as expected source-unavailable coverage; configuration faults, other missing data, execution faults and missing decisions still fail. No unavailable decision is converted to No Trade or an approval. This is research qualification metadata, not a change to strategy rules, live readiness policy or financial happy-test acceptance.

Pinned candidate records:

- `full499-current-workflow-coverage-decision-v2.json`: SHA-256 `68ed4ffce20aa850a7889736870656843d779d76ad15852fbbdb298bc12c7288`.
- `full499-original-study-coverage-v1.json`: SHA-256 `7b060e16535e77d2c7f208f3b39148ef8610637fbc6f1dce292af2bfa53a1fa3`.
- `full499-source-readiness-profile-v1.json`: SHA-256 `11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a`.
- `dec20-original-admission-diagnosis-v1.json`: SHA-256 `b69dc3f6a7a2dccb433c137caffa6b5d827d44b05e20bb6c8e408f3c9f227902`.
- `.artifacts/research-parity-v15/cold-source-v30b-qualified-v1.json`: SHA-256 `414dbdd4b319216ff6492c8bba88806d31f335b2c01f3aca2290d840436c650d`.

The first four records are in candidate `.artifacts/research-parity/`. A coherent fresh successor must cover all 499 sessions with the corrected source; the previous 23 outputs are not silently mixed into final source qualification. Full-corpus execution and independent review remain incomplete. Overall acceptance remains **60% — 12 of 20 packages**. DR1/SB1 are preserved; development and financial lifecycle tests remain stopped.

## 46. Corrected current-workflow corpus successor

After source and readiness qualification, the fresh full run is `D:/IFM-Research/codex-runs/full499-current-workflow-v31d-v1`, with eight workers and all 499 dates exactly once. December 20 and January 2, 2026 were deliberately placed first to exercise cold and CSV-backed source paths without duplicate diagnostic sessions. Daily processing remains independent; final statistics retain chronological order. All seven non-adapter strategy/Core/Domain/Contracts/policy/comparison modules remain byte-identical to the accepted reference. Only the research source correction, storage and explicit research qualification/control code changed.

The frozen launch configuration is candidate `.artifacts/research-parity/full499-launch-readiness-v31d/launch-config.json`, SHA-256 `c91b790592646bf04d621894f37bcc6e1e6b64ad9c32477b7d509a6ff4598ce5`. Root verified 217 runtime/input/profile pins and the complete 499-date roster. The final controller SHA-256 is `567ba552fd2b5c04871887794f3f6bab6066f76fb1a5f701f6bd93f00b3df9a7`; its completed-date index retains bounded markers while full proofs remain on disk. Qualification includes 17 C# readiness checks, 11 controller checks, 22 shared canonical C#/Python vectors and 11 additional format/CSV-source vectors. These are harness checks, not added production strategy conditions.

The runtime receives the explicit source-readiness profile, never original study eligibility. Original business decisions and raw `Healthy`/`TechnicalStops` values remain unchanged. Only narrowly proved causal partial-EMA `RD.INPUT_UNAVAILABLE` outcomes can yield `ExecutionQualified=true` despite raw `Healthy=false`; unexpected technical/configuration/missing-record/financial failures still stop admission. The independent reviewer verifies the same actual record set, source receipts and causal times before creating a separately pinned comparison-health projection. It also retains the strict raw-health C# comparison and its original NotQualified verdict. This does not turn unavailable data into No Trade or authorize financial lifecycle acceptance.

The independent rolling reviewer freezes its five Python source files, checks them before and after each child review, and binds the coverage decision and readiness profile explicitly. Its first complete cold case, December 2, independently matched all sixteen source-unavailable records while retaining raw TechnicalStops=16 and unexpected failures=0. All five actual operator decisions and explanations remain present for every snapshot.

Historical source qualification is also scoped honestly: the original December 20 archive has 209 relevant Bull/Bear DC/extension records and 496 records from six other experimental clocks. It did not preserve bootstrap or other ITI event types. The corrected producer retains all actual publications within the declared workflow capture window; exact historical parity for unarchived event types remains NotQualified. Scope clarification: candidate `.artifacts/research-parity-v15/dec20-v30b-event-scope-clarification-v1.json`, SHA-256 `3f14b49f273facfd0874b4d871bd642ae9778be228f34e5ed2aaf224d826dff8`.

Full-corpus execution/review is in progress. The earlier 23-session attempt is preserved separately and is not reused as final corrected-source evidence. No full-corpus verdict or new package acceptance is assigned yet. Overall acceptance remains **60% — 12 of 20 packages**. DR1/SB1 are preserved; development and financial lifecycle tests remain stopped.

## 47. Strict threshold difference retained while completing current-workflow verification

February 3, 2025 produced the first strict mismatch inside the legacy-evaluated subset. Its candidate fields, source/DC/signal/entry/exit identities and prices, costs, PnL, extrema and cash matched. Only `Opportunity.LockedThreshold` differed: original `10.700829855321784`, current `10.700829855321782`, one binary64 ULP. The underlying original and current decimal ATR14 checkpoints are exactly `10.700829855321782793750906836`. Original threshold bits are `402566d32bb955bf`; current native threshold and accepted snapshot ATR bits are `402566d32bb955be`. This isolates the observed difference downstream of decimal ATR calculation, but the historical binary is unavailable, so a specific JIT or rounding mechanism is not asserted.

The unchanged run continues to fulfill the user's complete current-workflow verification request. No numeric tolerance, expected-value replacement, field omission, source edit or strategy change was authorized. The strict C# comparison remains a mismatch and must count as not exact. Any separate economic/discrete-field result is an additional stated scope, never a replacement for strict field parity. An external scheduler/diagnostic sidecar may record this known numeric-only case without blocking collection of the remaining sessions; unknown source, trade-count, price, cash, policy or technical differences still require immediate investigation. The frozen reviewer and all raw verdicts are retained.

Evidence: candidate `.artifacts/research-parity/full499-numeric-difference-reporting-disposition-v1.json`, SHA-256 `93d0acece0e0a7ce79be575795a2a4ebbcb260b013676c27b115544cc2944421`; `.artifacts/research-parity-v15/feb3-strict-threshold-diagnostic-v1.json`, SHA-256 `75c28dcadf0acf5ef8c7932324767d5ee70fea1eebd91ed012109d23a5bd33d4`. All original source-only probes and strict mismatch reports remain preserved.

Overall acceptance remains **60% — 12 of 20 packages**. Full-corpus results are incomplete. DR1/SB1 are preserved; development and financial lifecycle tests remain stopped.


## 48. Final 499-session current-workflow research checkpoint

All 499 unique declared sessions completed and were independently reviewed: 238,130,273 raw rows, 392,745 trigger groups, 1,570,980 immutable snapshots and 7,854,900 operator decisions. The first controller supplied 77 sessions and the throughput-only twelve-worker successor supplied 422, with an exact disjoint 499-session union. Both used the same v31d semantic closure: nine principal modules, four global inputs and readiness profile `11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a`. Every child exited zero, every session finished flat and every entry worker joined. Positive-group sessions had one maximum active entry batch; genuine empty sessions had zero. The January 9 empty source case retained zero groups, snapshots, decisions and trades after processing its 47,855 raw rows.

The comparison distinguishes the 482 sessions admitted by the original study from 17 sessions it excluded upstream. The current workflow evaluated all 499 under the declared current-coverage decision; no original whole-day eligibility flag was inserted into the runtime. On the comparable 482-session scope, all 428 original opportunities/trades and their source identities, fills, costs, prices, exits, extrema and chronological economic results match. The 17 originally excluded sessions produced three additional current-workflow trades totaling 1,074.00 net; these are separate coverage outcomes, not legacy parity passes.

| Strategy | Comparable original/current trades | Comparable net | All-499 current trades | All-499 current net |
| --- | ---: | ---: | ---: | ---: |
| Morning Bull | 241 | 13,479.34 | 241 | 13,479.34 |
| Morning Bear | 73 | 15,359.38 | 74 | 15,854.88 |
| Afternoon Bull Fade | 59 | 5,047.12 | 60 | 5,280.12 |
| Afternoon Bear Extension | 55 | 5,065.22 | 56 | 5,410.72 |
| Total | 428 | 38,951.06 | 431 | 40,025.06 |

Comparable gross is 51,575.00 with costs 12,623.94. All-499 current gross is 52,737.50 with costs 12,712.44. Both chronological trade-extrema statistics report maximum drawdown 6,785.50 and closed-trade drawdown 6,448.00. The synthesis reuses the pinned original integer-cent statistics function. Original December–November study periods, calendar annual/monthly periods and all-499 coverage are labeled separately. Each simulated session begins with the declared independent daily capital; the combined PnL/drawdown curve is not qualified continuous production financial/risk state.

**Strict field parity is false.** Sixteen comparable sessions contain twenty `Opportunity.LockedThreshold` fields differing by exactly one binary64 ULP. Every raw mismatch, value and strict verdict remains in the synthesis. No epsilon, numeric tolerance, field omission, expected replacement or promotion to ExactMatch occurred. Source-only probes show identical original/current decimal ATR checkpoints for the investigated February 3 and April 15 examples; the discrepancy is downstream in binary64 conversion/publication/DC-lock lineage. A specific historical binary/JIT cause is unproven. Full legacy pipeline parity remains NotQualified because original complete intermediate and other ITI-mode traces were not preserved.

There are 6,980 raw technical/source-unavailable records and exactly 6,980 independently classified genuine incomplete-EMA source records; unexpected technical stops and missing decisions are zero. Profile 118066 retains the actual `InputUnavailable` decisions, reason/explanation and raw health. It supplies a separate research execution qualification, never a No Trade/Eligible/Approved rewrite or a blanket claim that all source inputs were healthy. Other missing inputs, configuration faults, exceptions and financial effects still fail.

Full decompressed workflow traces total 431,742,650,813 bytes, retained losslessly as 41,633,804,371 compressed bytes on D:. This is storage evidence, not a production latency claim. Final synthesis reuses previously qualified whole-stream readback and checks retention/catalog metadata; it does not claim a second contemporaneous full-stream rehash. Earlier failed runs and failed aggregation attempts remain preserved. The terminal proof records the final wrapper exit zero, all child exits zero and zero live owned runtime processes.

Final evidence in the isolated candidate:

- [Human-readable report](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/research-parity/full499-final-results-v2/final-summary.md), SHA-256 `070f165e13a6723bb8936bc396b93a6a376ef85171c6adf98bc399dda0aaa4fc`.
- `.artifacts/research-parity/full499-final-results-v2/root-review.json`, SHA-256 `3ace7642ee201aae112e2ba050cdc23daaa83e5629b39df235f86f9029aa9fdf`: root independently verified final review hashes, original economics and preservation.
- `.artifacts/research-parity/full499-final-results-v2/verified-corpus-synthesis.json`, SHA-256 `969c73e6bebab53f662f46020c8b49ab7b2fbe3ddd2ca022ff3bab8402048788`.
- `.artifacts/research-parity/full499-combined-execution-closure-v1/receipt.json`, SHA-256 `c95f50a58c81ffe6de52d469d30c9d3e84099a27e573842d71a297b076c3f327`.
- `.artifacts/research-parity/full499-combined-execution-closure-v1/terminal-receipt.json`, SHA-256 `70a9c60e5409ff901357c98e92f775eb39e5a17166c22c36cd5c775a55ab096f`.
- `.artifacts/research-parity-v15/full499-frozen-reference-verification-v1.json`, SHA-256 `bc36c4be40bb774db06ee615fc99b150c25226a62a6a086d28cd418e467c288e`: all 40,797 original DR1/SB1 source/package entries and eight configuration receipts unchanged.

This completes the stated current-workflow corpus verification with the explicit coverage and numeric limits above. It does not accept SP15/Q12 owned research integration, exact all-field legacy parity or financial lifecycles. The subsequent reference, financial, real-feed, UI, performance and rollout sequence remains in the research companion. Overall acceptance remains **60% — 12 of 20 packages**. DR1/SB1 are preserved. Development and financial lifecycle tests remain stopped; no broker effect, deployment, commit or push occurred.


## 49. SP15 accepted for its declared research scope

**Current acceptance: 13/20 packages, 65%.** SP15 is accepted alongside SP00–SP10 and SP14. This checkpoint supersedes §48 only for current package status and the newly qualified owned research/metrics scope; the complete §48 corpus results and earlier checkpoints remain unchanged historical evidence.

The corrected owned research package executed the same frozen-v31d C# strategy modules through the existing controller/worker. One authentic January 3, 2025 Morning Bull source milestone produced four immutable snapshots, twenty explained operator decisions and four finalized evaluations in PostgreSQL. Independent source-owned and administrative readbacks confirmed all projections. The actual prepared instruction then passed through the existing declared research execution model: entry original row 159041 at 5947.75, exit row 173476 at 5955.25, gross $375.00, costs $29.50 and net **$345.50**, with minimum −$152.25, maximum $360.25 and local drawdown $450.00. The modeled position and pending entry were flat at completion. The root independently matched 23 original oracle fields, including source identity, entry/exit, prices, costs, PnL, extrema, DC/threshold/fraction and logical target. Expected outcomes were used only for the independent postrun comparison, never as workflow inputs.

Operational acceptance is separate: the worker joined, pending obligations were empty, twelve original artifacts and the complete database original were preserved and verified, and the private database/principal retired before owned PostgreSQL stopped. Independent evidence confirms zero financial effect attempts/mutations and an unchanged financial-state hash. The earlier missing-member invocation failed before any worker or strategy and remains preserved; the corrected package retains the accepted controller control-store family identically in both roles, while all nine v31d economic modules remain unchanged. The focused ABI regression reproduces the old failure and passes the corrected actual async-state-machine bindings without invoking controller methods.

MET diagnostics now use the pinned 428-trade roster and 482 comparable-session calendar. They separately report adjusted sample skewness, declared empirical lower-tail 5% quantiles and conditional means with ties/counts, win/loss statistics, worst trades, excursions, giveback, local drawdown and exit reasons. All four strategies, the shared-capacity portfolio and the 35 early/20 late Bear Extension partition are explicit. Ten independent metric checks matched exact decimal tail values and skew calculations within floating evaluation error of at most 1e−15; this is a diagnostic calculation check, not a tolerance applied to strategy parity. Session realized PnL is not presented as daily marked returns. No new strategy or corpus execution was required for these metrics.

Acceptance remains scoped:

- The 428 original comparable trades on 482 dates retain exact economic/discrete parity. The 17 originally excluded dates and their three current trades remain separate, as recorded in §48.
- **Strict numeric parity remains false:** 16 sessions and 20 one-ULP locked-threshold fields remain NONPASS, with no tolerance or field removal. Full legacy intermediate and Morning Bear rejection-trace parity remain NotQualifiedForScope.
- All 499 sessions are component verification; the owned-profile qualification covers one authentic four-target research group. Neither a full-499 owned invocation nor a repeated full corpus is claimed.
- True daily marked returns, real protection-overrun telemetry and observed historical market/financial authority parity remain unqualified where original evidence is unavailable. The diagnostic report does not invent fee/slippage decomposition or forecasts.
- No actual broker submission or financial lifecycle is qualified by a research model. Financial adapter/startup readiness remains **open**. Development and financial lifecycle tests remain stopped; best-effort realtime evaluation, immutable snapshots and no strategy replay remain unchanged.

Accepted evidence in the isolated candidate:

- [Root declared-scope acceptance](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp15-owned/actual-owned-research-result-v1/qualification-accepted.json), SHA-256 `714bd0e6453e6d8e83d62fcc5c878dd19a9063b397acd2b4b1bf2ae2136fe34c`.
- [Owned research result and command](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp15-owned/actual-owned-research-result-v1/qualification-summary.md); its pre-acceptance wording is retained, with acceptance supplied by the separate root receipt above.
- [Independent 23-field oracle review](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp15-owned/actual-owned-research-result-v1/root-review.json), SHA-256 `45c3c3252cd1c973792d42bec74c1eabc69f576e94f162708baa2d2c59f5177e`.
- [Independent operational closure](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp15-owned/actual-operational-closure-independent-v1.json), SHA-256 `6addf82d82b53d24ff112d74656e4d4a12e29991eb7afead4931433954552231`.
- [Requirement gate matrix and metric explanations](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp15-owned/research-diagnostics-v1/gate-matrix-and-diagnostics.md), [diagnostics](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp15-owned/research-diagnostics-v1/diagnostics.json), SHA-256 `1c0b5664b08223e2b79ad398428b43a4ab0ed886cbe638743f62b385127fc838`, and [independent metric review](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp15-owned/research-diagnostics-v1/root-review.json), SHA-256 `9daa7ea6a1f9170347559dfdd41ae71fbb95b9688326789cc9a21c247dcd3ab5`.

DR1/SB1 and sealed research originals/results remain preserved. Seven work packages remain unaccepted: SP11, SP12, SP13 and SP16–SP19. Continue the reference/financial-readiness sequence in the research companion; financial lifecycle release remains a separate explicit gate. This documentation update started no service or test, changed no application code, and performed no commit, push or rollout.
