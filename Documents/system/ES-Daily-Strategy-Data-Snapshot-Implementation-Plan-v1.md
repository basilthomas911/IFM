# ES Daily immutable strategy snapshots and shared C# workflow — implementation plan

**Revision:** 2.9 — immutable wave input versus handoff outcome and confirmed blocking-release transitions; full crash recovery deferred.  
**Status:** **End-to-end delivery is incomplete.** Accepted evidence includes IM00–IM08, the scoped historical SP16–SP19 resident baseline, and all eight controlled snapshot financial lifecycles. Those are component/profile milestones, not completion of both deployed applications. **Integration packages: 1/8 qualified (12.5%); IN00 accepted for build readiness, IN01–IN07 pending.** Existing building blocks are reused; their prior acceptance is retained. Development and all execution remain stopped during this documentation-only update.
**Historical IM08 accepted:** [Root acceptance](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/IM08-acceptance-v1.json), [read-only original evidence verification](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/independent-im08-v8-verification-v1/verification.json) and [frozen Rust handoff](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/im08-rust-handoff-v1/README.md). The candidate harness drains the previous group before admitting the next and streams bounded diagnostic JSON. Genuine native/final audit drains, queue limits,75/45/120budgets and all strategy/risk/single-actor/emulator/financial safeguards remain unchanged. Original failed repeat008333 remains failed; its separately recovered position and stopped private resources are preserved. The approved memory-scope amendment and fresh pure-wave measurement close the prior qualification ambiguity without reclassifying whole-financial memory as a128MiB pass.
**Current authority:** Revision 2.9 and the integration register below govern the remaining delivery, together with bridge design 2.9. Earlier B/SP/IM completion percentages and scope exclusions are historical, claim-specific evidence. They cannot remove Development or backtesting UI integration from the end goal. Implementation readiness, qualification and actual activation are separate gates. No runtime activation is authorized by publication of this plan.  
**Revision 2.5 archive:** [Exact prior bridge implementation plan](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.5-archive.md), SHA-256 `05a08f095eca86a1c19e44b741a5086853faa73e2956385631127f0b927ae5aa`. Revision 2.6 adds the late-fill catch-up contract and focused qualification cases within IN01/IN05; it changes no strategy, financial arithmetic, package count or execution authority.  
**Revision 2.4 checkpoint archive:** [Exact IN00 checkpoint basis](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.4-in00-checkpoint-archive.md), SHA-256 `1993cc25d40b68658a52cce739b19041082cfb9dceffd865d4d7f624a107da1b`. Historical content from “Historical revision 2.1” remains byte-for-byte unchanged.  
**Revision 2.3 archive:** [Exact pre-update document](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.3-archive.md), SHA-256 `273a181b0ce75d59009b82d569c77bb9299d44db61994eac23b7c386eab97da2`. The three remaining review clarifications are addressed in section G; section F retains the earlier operating contracts.  
**Revision 2.2 archive:** [Exact pre-update document](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.2-archive.md), SHA-256 `241daa258935c63d15f0ccbc6eb9d6a4aa45537c7bf1d1063a5555029e797c9b`. All five review clarifications are addressed in section F; prior scoped evidence is unchanged.  
**Revision 2.1 archive:** [Exact pre-update document](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.1-archive.md), SHA-256 `2ab42f12113eb671f0b6fb1586c9731d5a02c9795d267f3d51d68f3710c76e5f`. The original status wording and historical evidence remain available without relabelling any failed run.  
**Revision archive:** [Revision 2.0 is preserved byte-for-byte](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.0-archive.md), SHA-256 `b46e0a1a58e9d1c9998ae7e053826634586ddeca006df69fd7054f0e813b8cc7`.  
**Baselines:** Preserve DR1, SB1, legacy research data, V33, all sealed candidates, original failures and retained evidence. [Revision 1.9 is archived byte-for-byte](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-1.9-archive.md), SHA-256 `ff3c82f7f1ccb819f8b429dd240a5446e9cc20ac79cf1928d988644daa0453fd`.  
**Governing references:** [Snapshot design 1.6](ES-Daily-Strategy-Data-Snapshot-Draft-Design-v0.1.md), [specification 1.5](ES-Daily-Strategy-Data-Snapshot-Specification-v1.md), [financial bridge design 2.9](ES-Daily-InMemory-Financial-Bridge-Design-v1.md) and [startup plan 0.9](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-v1.md). Trading arithmetic/current policies, risk, single actor, broker/emulator matching, costs and accounting are preserved. Revision 2.6 specifies late-fill protection catch-up in the source/protection integration; it does not promote older evidence to a new runtime pass.  
**Historical publication boundary (revision 2.1 drafting instruction):** At publication, that instruction authorized documentation changes only. Make no application, harness, SDK, native or configuration code changes; do not build, test, launch infrastructure, start Development, run financial execution, commit, push or deploy. In-progress performance experiments remain paused and unselected. Financial execution remains disabled until a separate explicit release of isolated lifecycle testing. No permission is inferred from this plan.

**Revision 2.6 ownership checkpoint archive:** [Exact pre-amendment document](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.6-before-portfolio-risk-recovery-ownership-archive.md), SHA-256 `d0dd8a82cd25e2e013c86084f7dd1acd20eb470be0eaf7131fb4a9238d5f3a22`. Revision 2.7 changes ownership/scope documentation only; it creates no runtime recovery acceptance.

**Revision 2.7 archive:** [Exact pre-amendment document](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.7-before-wave-position-state-archive.md), SHA-256 `ad698cceec6f0710df0ef9a24126a7a21dbc3eb517925719d09897c558ffedff`. Revision 2.8 adds position/admission-state contracts only; it qualifies no runtime capability.

**Revision 2.8 archive:** [Exact pre-amendment document](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-revision-2.8-before-wave-outcome-release-archive.md), SHA-256 `e286d5e6919787176e3c5b2919bd9b8231c807b245af0effc4c4c123735b3147`. Revision 2.9 clarifies ordinary state/outcome semantics only; no runtime capability is qualified.

## Revision 2.9 — required application integration and completion gates

### Revision 2.9 clarification — immutable input, separate outcome and confirmed release

Apply bridge revision 2.9 within existing IN01/IN02/IN05 work. No extra package or full crash-recovery design is added.

**Captured input versus wave result:** capture the position/admission view before evaluation and preserve its original financial revision/as-of identity. A Flat/R input can lead to RiskApproved plus an accepted Pending handoff in the same wave. Save and display those as distinct correlated facts; do not overwrite the snapshot with Pending or imply Flat is the current live financial status. RiskApproved is not Submitted. A rejected enqueue is explained as rejected/blocked, not an accepted Pending. Later submission/fill/fee/close facts update the separately revisioned current financial view without mutating frozen inputs/operator decisions. The next wave captures the newer view. Current normal atomic admission must reject a stale Flat view when another opening is pending or exposure already exists.

**Blocking-release ownership:** the authoritative normal financial owner releases only the matching operation/position block. Definitive pre-acceptance rejection/non-dispatch can release an unused reservation when no possible fill or pending obligation remains. Cancellation releases it only after normal fenced reconciliation establishes unfilled/no unresolved opening. Actual opening fill transitions to Open and preserves position blocking. Pending or acknowledged closes/adjustments stay blocked until resolved; an adjustment that leaves exposure returns to Open. Actual closed/flat coverage plus required fills/fees/accounting reconciliation, resolved conflicting operations and joined close admission permits position release under the existing normal closure rules. Unknown/conflicting outcomes retain ownership and blocking. Local queue/task completion, callback, timeout, UI Stop or audit/cache state cannot independently mean Flat. Freeing a dispatch slot does not release an account's financial obligation.

**Focused qualification:** reuse actor, nondispatch, cancellation, closure, async handoff and UI financial-revision evidence; add only missing assertions for Flat input plus same-wave Pending, later-wave admission after definitive rejection/unfilled cancellation, fill-to-Open blocking, close/adjustment ACK still blocked, actual reconciled closure permitting a later eligible opening, and unknown state staying blocked. Preserve identity correlation and ordinary risk/authority/runtime gates throughout. No general outage suite, research rerun or new trading rules are required.

**Deferral unchanged:** Recovery Pending remains separate from position state. Full crash detection, reconstruction, broker reconciliation after a crash, urgent recovery-close policy and actual recovery clearance remain for the portfolio risk manager design after current implementation completion and approval. These ordinary running-state clarifications do not qualify automatic crash restart or grant any execution permission. Integration qualification remains **1/8 (12.5%)**; Development remains stopped.

### Candidate implementation checkpoint — revision 2.9 state transitions

The isolated candidate now implements immutable pre-evaluation wave position/admission input, separately recorded handoff outcomes, atomic pending reservation, normal confirmed blocking-release paths and single-version cached financial capture. Broker/fill/fee/closure publications update asynchronously; ordinary audit remains best effort and off-path. Recovery Pending is a separate entry gate; full crash recovery remains deferred. This checkpoint adds no new execution permission or recovery-clearance algorithm.

**Focused verification:** 136/136 pure/component tests passed, including 24 new revision 2.9 cases; API server and Backtesting.Host builds passed with zero warnings/errors. [Exact source/test/build evidence and limits](D:/IFM/Backtesting/ApplicationIntegration-v24/bridge29-state-transitions/README.md). These synthetic callback/model checks do not qualify broker recovery, financial durability, SQL/UI integration, actual lifecycle execution or activation. Initial failed build/fixture diagnostics remain preserved and were not converted to passes.

DR1/SB1/V33/V8, existing financial data and reference evidence remain preserved. Development and financial execution stayed stopped. Current-package scoped financial runtime qualification and later application gates remain pending; overall integration acceptance is unchanged at **1/8 (12.5%)**.

### Revision 2.8 implementation clarification — wave position view and Recovery Pending

Implement the matching bridge revision 2.8 contract within existing IN01/IN02/IN05 work; add no work package or crash-recovery subsystem. Each ITI/milestone evaluation captures one immutable cached financial view and runtime gate revision with the wave/snapshot and all five decisions. Preserve scope/identity, as-of/revision, known quantity/position and operation identities/outcomes, and blocked/unavailable explanations. Financial state is not a snapshot-admission validation gate. No broker/SQL lookup, serialization, hashing or fallback authority fetch occurs during capture/evaluation.

The position view distinguishes Flat, Opening Pending, Open, Closing/Adjustment Pending and Unavailable/Unresolved. A separate runtime gate distinguishes Recovery Pending, Recovering and Normal; retain both views rather than replacing known Open with a recovery flag. Recovery Pending blocks normal entry execution but not outcome processing, accounting, broker reconciliation or independent exits. A flag or historical wave is not proof of recovery. Unknown authority/outcomes never imply Flat or permit a new entry.

The accepted asynchronous opening handoff reserves pending capacity atomically before worker dispatch; subsequent waves cannot enqueue another opening while pending/open/unresolved. The normal actor remains authoritative. The strategy returns Pending without waiting for financial I/O or ordinary audit. Actual submissions/fills/fees/rejections/cancellations/closes update durable financial records and the cached financial revision asynchronously even if no next ITI arrives. Old wave snapshots/decisions stay immutable; the next wave captures the new state, and current-run query/UI receives separately revisioned correlated financial facts under G.3. Ordinary wave audit remains asynchronous/best effort; it does not replace financial durability.

**Qualification additions within existing packages:** reuse existing cache/async-handoff/admission evidence; cover consecutive-wave pending/open blocking, outcome/cache updates without new waves, immutable historical rows versus new financial revisions, explicit unavailable cached authority and Recovery Pending entry refusal with financial continuation still enabled. Correlate Pending/Submitted/Filled/Closed to actual receipts rather than pipeline color. Only missing focused coverage is added; no research corpus rerun or general outage suite is required.

**Deferral and gate scope:** crash detection, clean-versus-unclean restart classification, durable startup markers and actual Recovery Pending/Recovering-to-Normal clearance are not designed or implemented now. They belong to the portfolio risk manager startup recovery TODO after current implementation completion and approval. An isolated fresh harness initialization may establish its normal test authority through existing controls, never by fabricating recovery clearance or bypassing IN05-S.Q. Scoped durable pending/filled-close recovery receipts must not certify full startup recovery. Automatic restart with unresolved exposure stays unsupported/blocked. IN07's controlled stop/restart/rollback claims exclude unclean recovery clearance until that later design is implemented and qualified.

This amendment supersedes earlier active wording requiring exact volatile protection reconstruction before a scoped fresh harness financial Run. That gap remains recorded as a deferred recovery issue, not fixed code. Required current-package material durability, independent exits, owned stop/retain and scoped pending/filled-close qualification still apply. This turn authorizes documentation only; no financial receipt, package acceptance, test execution, Development startup or financial release is created. Integration qualification remains **1/8 (12.5%)**.

### Revision 2.7 scope decision — financial recovery belongs to the portfolio risk manager

The user requires broker reconciliation and risk clearance before strategy restart after a crash. The portfolio risk manager owns this recovery and any required urgent close; strategy workflows do not replay old signals or restore financial exposure. The full recovery design will be reviewed **after the current implementation is completed and approved**. Record this behavior now without adding a new recovery framework/work package or prescribing its detailed algorithms.

Required future startup boundary: keep strategy entries disabled; obtain broker positions, working orders, executions and account state; reconcile those facts with IFM's durable records and original pending operations; assess actual/potential exposure and missing protection under the risk policy; adopt an existing close or issue a required urgent close through normal durable financial code; and clear entry admission only after reconciliation and required protective actions are confirmed. Risk/reconciliation/exit owners must run while entries are disabled. A flat quantity with an unresolved opening or a close acknowledgement is not sufficient clearance. Unknown states retain ownership and block entries.

**Deferred TODO — portfolio risk manager startup/crash recovery design:** after current implementation approval, define valid-position/risk assessment, missing-stop-state treatment, durable records and broker coverage, pending-operation resolution, urgent-close ownership/idempotency, unresolved outcomes/escalation and restart-clearance tests. Exact reconstruction of the old volatile trailing state is an option to assess, not a compulsory strategy recovery mechanism. The current-price/older-stop limitation remains real and must not be called exact restored protection.

**Scope effect:** finish and review the bounded current C# bridge/harness using normal financial durability, independent exits and scoped pending/filled-close recovery. Full crash/startup recovery design is deferred rather than added as a prerequisite to that scoped implementation. No post-crash automatic restart with unresolved exposure is allowed. Current-package qualification/financial release gates remain, and no receipt, earlier failed result, runtime capability or IN01/IN05 acceptance is created by this document. The prior H.3 exact-protection blocker remains historical evidence and is reclassified into this explicitly deferred design boundary; it is not declared fixed in code.

Bridge design revision 2.7 defines the matching ownership boundary. Development stays stopped; this turn changes documentation only. DR1/SB1/V33/V8 are preserved. Integration qualification remains **1/8 (12.5%)**.

### A. Required end state and present authority

The delivery goal is the high-performance immutable snapshot C# workflow, normal risk, portfolio single actor, broker/emulator submission, independent exits and durable financial recording working together in **both Development and application backtesting through their respective UIs**. Existing strategy arithmetic is reused. Legacy executable strategy paths must not run alongside the selected typed route. Removing legacy files follows successful cutover; preserving those files is not permission to keep duplicate execution enabled.

**This update authorizes documentation only.** Preserve DR1, SB1, V33, the original InMemoryCSharp V8, research baselines, current IFM databases/broker data, qualified packages and original failures. Make no application, harness, Rust, SDK, configuration or schema changes; do not build, run tests, launch services, enable financial execution, start Development, commit, push or deploy in this turn. Future implementation, isolated qualification and actual activation follow their separately authorized instructions. Development staying stopped does not exclude its implementation or readiness work from the plan.

The task-local `D:/IFM/Backtesting/TypedFinancialBridge-v1/execution-candidate-v8-final` is distinct from the protected original `D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/execution-candidate-v8`. Never overwrite or mix either package with DR1/SB1/V33.

### Current implementation checkpoint — 2026-12-26

Main `4820b2704` and candidate `e9b92fd1b` were checkpointed and pushed separately. Integration continues in `C:/repos/ifm-integration-v24`; DR1/SB1/V33/V8 remain preserved. [IN00 acceptance](D:/IFM/Backtesting/ApplicationIntegration-v24/in00-acceptance-v1.json) records all seven compatible build roles, selected SDK graph, configuration input hashes, provisional budgets and exact source/package evidence. This is build readiness, not deployment or financial execution.

The resident uses the shared typed session. IN00 retained eleven managed checks, including ten adapter checks. Two fresh nonfinancial 90-minute resident runs reproduced 303 groups and 6,060 decisions in 1.409/1.295 seconds. Later [38-case pure component evidence](D:/IFM/Backtesting/ApplicationIntegration-v24/in01-resident-retention-v1/qualification-v1.json) covers only its recorded retention/save/seam/adapter contracts. The attempted successor financial source coupled every observation to journal-before-ACK and journal-reading protection; it conflicts with F.4 and is not a qualified default route. Section H corrects both producer and consumers. IN01.I and all downstream financial/runtime gates remain Pending. Source-only helpers, incomplete builds and unexecuted checks are not passes. **This turn authorizes documentation only: source edits, builds, tests, services, Development and financial execution remain stopped.**

### Candidate bridge implementation checkpoint — cached state and asynchronous owners

The later user instruction authorizes candidate code changes, builds and focused nonfinancial tests. It supersedes this revision's earlier documentation-only turn boundary for that work. Development, ordinary financial execution, financial setup and lifecycle tests remain stopped. DR1/SB1/V33/original V8, accepted references, research and current IFM data remain preserved.

Implementation resides only in `C:/repos/ifm-integration-v24`. It now includes an explicit PreparedHistorical RAM source, exact pre-commit execution-cut capture/post-commit notification, bounded delayed-fill/commission retention and once-only protection handover, hash-free ordered exits using the existing mathematics, and actual normal application graph creation behind backend-only admission. The host defaults to nonfinancial operation. A current-package RAM recovery qualification receipt is required before any ordinary financial startup effect; old journal/V33/TFV8 receipts cannot authorize it.

Strategy evaluation reads an immutable cached financial version and emits immutable references to bounded, nonblocking audit and material slots. Ordinary audit encoding/persistence and actual financial payload/submission run asynchronously on their own owners. No global audit drain, SQL authority read, serialization or hashing is performed by the new typed evaluation route. Financial versions are decoded once off-path and reused; the existing three-second generic financial validity is preserved, with explicit startup/material/expiry refresh rather than a per-signal query or timestamp renewal. Actual fills/fees continue to drive normal position/accounting updates. Order pending/unknown state exists before fills and remains distinct from position/accounting state.

The normal actor's serialized pending/open admission remains authoritative; the early view is an immutable RAM publication. Definitive non-dispatch and properly fenced, confirmed cancellation can release an unused retention pin; unknown outcomes or fill evidence cannot. A confirmed closed position releases its pin only after normal accounting/coverage and close-admission join, allowing the next flat wave while the standing owner remains. Run selection is applied to actual runtime configuration publications so deselected strategies cannot be re-enabled by financial binding. Every trigger still gets all required snapshots/operator decisions.

Replay-driver finite current-admission/refresh synchronization is outside strategy evaluation. It preserves clock/quote ordering while never awaiting a future fill or unrelated audit. Detached financial work re-enters the real retained material scope; an inherited expired temporary AsyncLocal scope is not accepted. The asynchronous audit writer is explicitly started by the selected application profile and re-enters its owned append scope.

[Consolidated implementation/evidence report](D:/IFM/Backtesting/ApplicationIntegration-v24/bridge26-implementation/README.md) records actual final tests/builds and remaining limits. Pure component results are not financial durability, lifecycle, UI or startup acceptance. The pre-existing truncated legacy Worker test file remains a separately reported full-suite limitation; focused source tests link the real production projects without silently excluding production code or inventing a legacy fixture.

**Integration acceptance remains 1/8 (12.5%), IN00 build readiness only.** IN01 and later gates remain Pending until their actual qualification passes. In particular, current RAM retained-run recovery must be qualified under IN05-S.Q before an ordinary Morning Bull profit financial Run. No financial execution or Development activation is released by this checkpoint.

### Historical RAM recovery qualification attempt — prior block, scope superseded by revisions 2.7–2.8

The later user instruction releases isolated current-RAM recovery qualification and Morning Bull profit only after recovery passes; Development remains stopped. Read-only investigation confirms a blocking H.3 gap: the current RAM monitor retains evolving protective extreme/effective stop/consumed source cut and detected-before-durable-close state only in memory. The opening RAM v2 proof does not reconstruct those later facts after process loss. Pending-close/already-filled-close recovery covers later durable cuts only and cannot qualify this earlier gap.

A separate candidate RAM durable-close adapter and backend-only qualification setup entry are implemented, preserving ordinary admission. Controlled 13-row Morning Bull inputs were independently verified and reused unchanged. These are implementation/input facts, not a financial runtime pass. No account, order, service, recovery receipt or financial Run was created. No unrestricted IN05-S.Q receipt may be emitted from narrower component evidence. The exact-protection gap is retained as historical evidence and deferred under revisions 2.7–2.8; current ordinary financial gates require their scoped actual evidence and do not claim full crash recovery.

[Recovery qualification evidence and blocker](D:/IFM/Backtesting/ApplicationIntegration-v24/ram-recovery-qualification-v1/README.md). Requested runtime proofs remain **0/2**, and integration qualification remains **1/8 (12.5%)**. DR1/SB1/V33/V8 remain preserved. The exact pre-attempt plan is archived alongside this file; the historical revision 2.1 tail is unchanged.

### B. Accepted evidence to reuse

- The historical resident profile already provides saved configuration, explicit preparation, typed in-memory Run, five-stage decisions, query/presentation, Stop and separate Save behavior. Its genuine Morning Bull 09:30–11:00 nonfinancial proof and existing scoped UI evidence remain accepted at their recorded package/data boundaries.
- The current typed financial bridge has **8/8 controlled profit/loss lifecycle passes**, fresh financial state and reused prepared inputs, one exact task-local package, durable financial readback and clean shutdown. [Final financial report](D:/IFM/Backtesting/TypedFinancialBridge-v1/final-qualification-v8-v1/README.md) and [acceptance](D:/IFM/Backtesting/TypedFinancialBridge-v1/final-qualification-v8-v1/acceptance-v1.json).
- The research results, selected four strategy/exit policies, original numerical/reference fixtures, existing overlap checks and financial components are retained. Integration is not permission to retune strategies, repeat the two-year study without an affected behavioral change or replace financial code with mocks.
- Current limitations remain visible: the resident Run is nonfinancial, historical financial receipt display is not a current-run execution, the normal API registers the earlier snapshot consumer, and the controlled financial host is not a deployed complete API/UI package. The version-compatible recovery reader has component evidence; its complete current recovery runtime still needs the bounded integration proof below.

Reuse evidence by exact consumed code, inputs and scope. Rebuild/qualify changed host bindings and affected boundaries; do not restart every earlier component qualification. Conversely, old financial or visual-only receipts cannot establish current-run fills or genuine market coverage.

### C. Remaining integration register — eight required packages

These packages complete the previously intended SP16/SP17/SP19 application outcome; they are not eight new strategy features. `Pending` means the unified application gate has not passed, even where components already exist. Dependencies refer to the required integration/binding being available; final consumed module identities are frozen together at IN06.

| ID | Required implementation | Dependencies | Current implementation | Qualification | Activation |
|---|---|---|---|---|---|
| IN00 | Select candidate sources and produce the compatible API/host/native/UI baseline build and dependency inventory | Accepted source/package evidence | Seven-role compatible frozen v1 baseline and inventory recorded | Accepted — build readiness only | Not applicable; does not start anything |
| IN01 | Integrate direct prepared-RAM source, shared typed workflow, independent exits and targeted normal financial adapter | IN00; H wiring; IN05-S.Q before ordinary financial effects | Scoped components exist; replacement bridge/application binding pending | Pending | Unselected/off |
| IN02 | Connect current-run API/query and both UI presentation paths to actual typed decisions and financial receipts | IN01-B.Q for backtesting; IN05-D.Q for Development | Nonfinancial presentation and historical receipts exist; unified current-run path pending | Pending | Unselected/off |
| IN03 | Prepare and qualify genuine saved inputs for all four strategies and their full RTH coverage | IN00 limits; IN01 measured/frozen budgets; IN02-B.Q | Morning Bull resident/source and controlled four-strategy evidence exist; wider resident data pending | Pending | No automatic preparation or execution |
| IN04 | Wire Development ITI and strategy price milestones into the typed snapshot workflow using actual hot-cache/feed facts | IN00 and IN01.I shared port | Capture/serialized-entry components exist; selected live typed route pending | Pending | Development stopped |
| IN05 | Bind normal Development paper financial authority, exits and compatible minimum recovery/cancellation | IN01.I for shared recovery; IN04-D.Q for Development binding | Existing financial components and isolated proof exist; Development/runtime binding pending | Pending | Entry execution off; preserve existing financial obligations |
| IN06 | Qualify one complete application package through actual HTTP/storage/native/UI startup, Run and shutdown | Separate IN06-B.Q and IN06-D.Q dependencies in F.1 | Deployed application proof pending | Pending | No Development activation implied |
| IN07 | Perform authorized Development/backtesting selection, launch, observation and rollback handoff | Respective IN06 mode qualification plus explicit activation instruction | Cutover procedure pending | Pending | Stopped; authorization pending |

**Current integration acceptance: 1/8 (12.5%): IN00 build readiness only; IN01–IN07 Pending.** The separate 8/8 financial lifecycle result remains accepted and is not reset or relabelled by this register. No new overall completion percentage may combine those different scopes into an unqualified 100% claim.

### D. Package exit gates

#### IN00 — source and coherent deployable package

Inventory main/candidate differences and retain unrelated user work. Select the already-qualified strategy/financial implementation and necessary application/UI changes. Record exact API, host, native, UI, contracts, schema/readers and effective configuration identities; build the complete compatible deployment set in a new location. Resolve actual registration/assembly conflicts. Keep Development and backtesting effect/profile settings explicit, with no dependency on test-tool entrypoints, frozen fixture account identities or mixed baseline assemblies. Source changes invalidate only affected evidence; IN06 freezes the final consumed set. IN00 records the shared/run lifetime map, existing bounds and provisional numeric full-session targets. The early bounded IN01 application measurement freezes the acceptance budgets before IN03 implementation (G.1). Actual mode bindings are verified downstream; IN00 does not require them to be implemented.

**Gate:** selected sources, reproducible compatible baseline build, intended dependency/binding inventory, existing limits/provisional numeric targets, baseline preservation and rollback selection are recorded. Perform only applicable nonexecuting bootstrap inspection; unfinished runtime bindings remain explicitly Pending. Actual single-route financial/source wiring is qualified by IN01/IN04/IN05 and the complete consumed package by IN06. Do not fabricate a stub consumer, activate legacy execution or require those later bindings to accept IN00. This gate is a build/readiness input, not a deployed application pass.

#### IN01 — resident application financial execution

Expose the existing typed bridge through a shared application-owned port used by the backtesting host and Development binding. Retain the five existing C# calculations, normal risk, protected single-actor handoff, broker/emulator and financial accounting. The backtesting application owns reusable connections/infrastructure and loads saved configuration/prepared inputs at startup. Run creates fresh strategy, claims, source cursor, clock and isolated financial ownership/state scopes. Reuse prepared market/strategy data; never reuse prior orders, fills or financial authority as the next run's state. Setup must not rebuild history or launch a complete private process stack before every wave. Isolate financial runs from Development accounts and namespaces using normal ownership/provisioning.

The default resident financial profile is PreparedHistorical, using the actual host-owned prepared RAM source directly. No native replay child, per-row command/ACK sidecar, source actor journal or second producer is mandatory to recertify loaded inputs. LiveNative is a separate genuine live-cache binding; optional native replay is separately selected and qualified. Section H replaces the journal producer and protection/exit consumers honestly. Ordinary source/monitor work is in memory; actual financial transitions retain normal durability. Stop ends entry admission while independent exits continue or the original material owner is retained. Save failure never replays strategy/orders.

**Gate:** after IN05-S.Q, actual backtesting application Run calls the qualified typed bridge, uses actual run-scoped financial authority and independent exits, reuses prepared inputs with fresh trading state, and has a complete owned startup/stop lifecycle. No legacy encoded-consumer fallback or duplicate route runs in parallel. Complete the bounded actual-path timing/allocation profile and freeze full-session budgets under G.1 before IN03 implementation.

#### IN02 — current-run API and UI integration

Publish the current run/source/group/snapshot/decision IDs and its actual protected handoff, broker orders, fills, fees, positions, cash, PnL and reconciliation. Extend the existing query/read-model/presentation path rather than calculating strategy or PnL in the UI. Persist immutable snapshot/decision tracking and retain all five operator outcomes/explanations, including explicit upstream blocks. Show original signal DateTime, append console messages, retain Development captions, and display ES/VX/Market Outlook from declared current-run data with truthful NoCoverage where unavailable. Display-only fixtures and historical receipt catalogs remain labelled and separate from current effects.

The four-strategy configuration editor must select saved dates/settings and explicit Prepare/Run actions. Morning Bull remains the default. Required time windows come from saved configuration or the actual Development session; no fixture date/contract is embedded into strategy code. `RiskApproved` is an approval; `Trade Submitted` requires an actual accepted financial submission receipt. No Trade carries its real reason. Missing/invalid data and technical errors cannot be painted green or renamed happy No Trade.

**Gate:** IN02-B.Q proves the actual backtesting Rust UI/API current-run path first; IN02-D.Q later proves the Development presentation binding. Both show the current run's five decisions and financial lifecycle, correct charts/status and saved configuration selection. Financial revisions refresh affected rows/views even without new workflow rows, as specified in G.3. Historical receipts alone and calling a test script outside the UI do not satisfy this gate.

#### IN03 — genuine four-strategy prepared data

Use the existing preparation/store/loader/editor contracts. Configure selected dates/settings once; explicitly prepare and persist required ES/VX, calendar/contract, indicator/cohort, pressure/H2, history and calibration/parameter facts. On subsequent startup load saved values; Run reads resident inputs. Support required cohort/session transitions and per-strategy Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension data. Validate source data at preparation/source-owner boundaries; capture still creates immutable data without strategy eligibility validation, and operators decide from the snapshot.

Keep the genuine Morning Bull 09:30–11:00 proof. Add declared real historical sessions/windows covering each of the other three selected strategies and at least one full 09:30–16:00 RTH replay with all four enabled. Explain genuine No Trade; do not force a trade into unsuitable historical conditions. Required strategy inputs cannot be replaced by visual-only charts or stale seed facts. Optional unavailable analytics remain explicitly NoCoverage. Preserve the original research data/results and existing rules.

**Gate:** saved genuine data loads/reloads and repeated fresh Runs preserve original source coordinates and equivalent business results without preparation during Run, while allocating fresh run-scoped identities under F.3. Report cold load, pure replay, financial I/O, UI/query and Save separately. Use the explicit numeric full-session runtime/memory targets proposed at IN00 and frozen after the early bounded IN01 profile, before IN03 implementation; retain the F.5 display/result/export bounds and report actual full-RTH throughput rather than extrapolating a short fixture. Existing 120-second short-case limits remain unchanged. No new full-corpus research campaign is required unless affected semantics justify it.

#### IN04 — Development live source to typed snapshot

Bind real ITI and relevant strategy price-milestone observations to the shared serialized typed entry, with one workflow evaluation active at a time. Read immutable as-of data from actual indicator/market hot caches and owners, including current contract, session/calendar and strategy horizon. Keep ITI distinct from price-milestone causes; do not create an executable workflow event for every raw tick or invent an ITI for a price crossing. Preserve per-trigger snapshot/outcome visibility, typed missing values and explanations. No preaccepted session strategy decision is required to create the snapshot.

Keep strategy evaluation best effort and real time: no durable executable signal backlog, catch-up trade or strategy restart replay. Source/data health and business eligibility stay separate. Prevent old and new workflow routes both acting on one trigger. Keep financial exits independent of entry strategy dispatch. Apply the proven no-serialization/no-content-hash calculation path; encoding is restricted to required external persistence/transport boundaries.

**Gate:** actual source/indicator/ITI/milestone observations reach the selected typed route with correct time/contract/data cuts and five recorded outcomes. Prove no duplicate route, repeated history work or strategy replay. Use bounded nonexecuting financial permissions for the first source observation, followed by separately authorized paper integration. Component source fixtures alone do not qualify the live connection.

#### IN05 — Development paper financial binding and minimum recovery

Replace harness-only financial setup with the normal Development deployment, portfolio/account authority, reference contract, broker/emulator and standing-grant ownership. Resolve the current ES contract from the actual session/configuration rather than a research fixture. Preserve existing margin/risk checks, broker/account netting and open-position/overlap protection. Inspect/reconcile the actual account before changing ownership or enabling a new entry route; retain existing material orders/positions and their independent exits during cutover.

The explicit IN05-S.Q shared recovery/runtime sub-gate depends on IN01.I wiring and must pass before the first ordinary application financial Run, whether invoked through API, UI or another application client. The separately authorized qualification-only setup in G.2 may create isolated recovery test states through existing qualified financial code; it does not release ordinary Runs. It does not wait for IN04 or the Development binding. IN05-D.Q is the separate later Development financial binding; see F.1. Package the compatible current recovery runtime and qualify pending-close and already-filled-close reconciliation against its actual receipt versions, new source/protection semantics and applicable retained legacy proofs. H.3 preserves durable close ownership and scoped pending/filled-close recovery; full portfolio risk manager crash reconciliation is deferred under revision 2.7. Do not claim equivalent restored protection or automatic crash restart from scoped evidence. Reuse normal financial code; do not add strategy replay, duplicate submission, direct ledger adjustment, reset or forced-close shortcuts. Include entry cancellation before handoff and Stop/interruption after financial handoff: the latter must close/reconcile or truthfully retain an unresolved obligation with entry activation blocked. An older recovery executable or component-tested reader is not a current runtime pass.

**Gate:** IN05-S.Q first qualifies the compatible shared recovery runtime with the backtesting financial adapter; IN05-D.Q later qualifies actual financial ownership, normal submission/fill/value-change durability, exits, recovery, cancellation and shutdown with the candidate Development bindings. Do not redesign the portfolio risk manager or add a broad outage framework here; larger financial resilience remains a separately designed follow-on. Any incompatible current recovery contract is a concrete blocker to financial activation, not a reason to replay strategy.

#### IN06 — deployed application qualification

Freeze one complete API/backtesting/native/Rust UI package and effective mode configurations. Exercise actual HTTP, dedicated PostgreSQL prepared/configuration persistence, NATS/financial transport where required, UI process discovery and owned startup/shutdown. Prove cold startup loads the last selected configuration without preparation; repeating Run after selection uses resident data and fresh state; Stop, Save/Retry Save/Discard, reload/restart and configuration revision selection are truthful. No process or financial owner may be silently abandoned.

Morning Bull profit through the actual backtesting UI is the first application acceptance. Follow with Morning Bull loss and No Trade, then complete all eight profit/loss cases through UI-launched current-run execution on the same final package. Retain the existing business/numeric/lifecycle receipts as scoped evidence and test changed integration boundaries; do not retune or rebuild the research harness. Verify current-run five-stage explanations, actual submission/fill/close presentation, financial durability, position flatness, grant/capacity release and complete shutdown. Happy No Trade creates no trade orders/fills or unrequested value changes from its established run baseline. Controlled short cases retain their 120-second case budget; startup/render/query/export costs must be labelled, not hidden by moving case work outside its timer.

Qualify real prepared data under IN03 and actual Development source/financial bindings under IN04/IN05 as separate evidence on the consumed package. Demonstrate compatible configuration/projection migration or side-by-side selection and rollback without erasing financial events or replaying strategies. A large Save may retain its explicit existing bound/error; it must not invalidate execution or silently rerun it.

**Gate:** IN06-B.Q accepts the backtesting application after its own listed gates, without waiting for Development; IN06-D.Q accepts Development readiness after its own gates. Overall IN06 requires both on the compatible final package, including all eight UI-launched financial cases, No Trade, real-data and source-binding proofs, operator/financial presentation, G.3 late-financial-update/reconnect evidence, package/configuration consistency and no unexplained technical failures. No synthetic-only or visual-only receipt is promoted to a real-feed claim. Passing this readiness gate does not authorize starting the existing Development environment.

#### IN07 — authorized activation and final delivery

Prepare a concrete package/configuration/route selection and rollback procedure for both application modes. Preserve all baseline files, prepared configurations, research, current databases, broker events and open obligations. Roll back to a compatible previous whole application package/configuration; V33 remains its original isolated reference and must not be substituted onto a Development account as an arbitrary fixture. Never undo a submitted trade by restoring a database or deleting records.

When separately authorized, IN07-B activation can follow IN06-B.Q while Development remains pending and stopped. Verify backtesting saved configuration and current-run UI. Qualify and activate the two modes sequentially; simultaneous operation and cross-mode concurrent financial ownership are not required. Stop/join and retain financial ownership before changing modes; do not bypass existing stack ownership fences. After IN06-D.Q and the applicable authorization, start the normal VS Code Development API + Rust market-data + Rust UI stack on the selected candidate. Observe real source decisions with paper entry submission initially disabled, confirm current contract/time horizon/data and financial ownership, then enable only the authorized paper route. Verify both UIs select the typed route, actual receipts support submitted/filled/closed states, ordinary No Trade remains explained, and controlled stop/restart does not replay strategy. Unclean restart/Recovery Pending clearance is excluded from this delivery claim until the deferred portfolio risk manager design is implemented and qualified. Test the reviewed rollback with no material financial work lost; existing exits must remain owned during an entry-route switch. Do not require an unsuitable live market to produce a trade or invent a scheduled signal: use controlled UI lifecycle evidence for deterministic outcomes and genuine Development observations for live behavior.

**Gate:** activation evidence from the actual requested application modes, accepted readiness gates, a known working package/configuration selection, resolved material obligations, observed healthy UI/feed/financial ownership and a demonstrated safe rollback. Legacy execution is disabled/deprecated once this cutover is accepted. Physical removal of preserved legacy code and the independent Rust engine are later tasks, not hidden prerequisites for this delivery. Until an activation instruction is given, this package remains PendingActivation and Development stays stopped.

### E. Completion and reporting rules

Readiness qualification in IN04–IN06 uses separately authorized, owned candidate hosts and isolated paper resources with the intended bindings; it does not activate or mutate the existing Development environment/account. Actual named Development startup and paper-route activation belong to IN07. If genuine source observations or a required binding cannot be obtained under that isolation, retain the affected qualification as Pending rather than claiming activation or weakening its gate.

Track **Implemented**, **Qualified** and **Activated** separately. A package is Implemented when its required application path exists; it is Qualified only when its exact gate evidence passes. Source-only builds, historical receipts and forecasts do not equal activation. Overall IN00–IN06 must be qualified before final IN07 completion; the backtesting-only IN07-B activation may follow IN06-B.Q earlier without completing Development. Respective mode gates must pass before that mode's activation; any launch needed for qualification still requires the applicable future instruction, not this documentation update.

The C# application delivery is complete only when both backtesting and Development use the selected high-performance snapshot workflow and normal single actor through their respective UIs, with the above evidence and authorized activation. An explicit keep-stopped instruction leaves activation pending; report that honestly without excluding it from the end goal. Earlier IM/SP scoped acceptance and the current 8/8 financial result remain valid, but cannot close these eight integration packages by themselves.

Recommended order: IN00 → IN01.I → IN05-S.Q → IN01-B.Q → IN02-B.Q (Morning Bull UI first) → IN03-B.Q → IN06-B.Q. Backtesting can then be used under authorized IN07-B while Development remains stopped. In parallel after IN01.I: IN04-D.Q → IN05-D.Q → IN02-D.Q → IN06-D.Q → authorized IN07-D; final IN07 completion requires both mode tracks and safe sequential mode switching. Keep the first usable backtesting UI milestone visible. No unrequested strategy redesign, broad fault framework, new Harness Case Editor, ML study, long-history research rerun or Rust rewrite is added to this integration track.

### F. Operating contracts carried forward and clarified by revision 2.5

These clarify the eight existing packages. They add no work package, strategy feature, transport framework or broad qualification campaign. Existing accepted calculations and financial cases remain reusable at their recorded scope.

#### F.1 Explicit per-mode dependencies and early financial readiness

`.I` means implementation wiring is available; `.Q` requires the stated evidence. `B` is backtesting, `D` is Development readiness and `S` is the shared minimum recovery/runtime. Sub-gates are not additional packages. Availability of IN01.I is not acceptance of its financial Run gate.

| Sub-gate | Prerequisites | Required result |
|---|---|---|
| IN01.I | IN00 baseline build and intended host-neutral port/dependency inventory | Shared adapter wiring exists without financial effects; no dependency on a harness executable/controller or fixture account |
| IN05-S.Q | IN01.I plus the exact current financial/recovery package | Pending-close and already-filled-close reconciliation, receipt compatibility and owned stop/retain work through existing financial code; no strategy replay or new entry by recovery itself |
| IN01-B.Q | IN01.I and IN05-S.Q | Application financial Run uses fresh isolated backtesting state with normal durable financial effects |
| IN02-B.Q | IN01-B.Q | Actual backtesting UI/API shows Morning Bull profit, then loss/No Trade and current-run receipts; no Development dependency |
| IN03-B.Q | IN01 measured/frozen budget and IN02-B.Q | Genuine four-strategy resident data/repeated/full-RTH proof; reuse existing prepared Morning Bull inputs for the first UI case |
| IN04-D.Q | IN00 and IN01.I | Genuine feed/hot-cache/ITI/milestone binding to the typed route with entry effects initially disabled |
| IN05-D.Q | IN04-D.Q and IN05-S.Q | Intended Development account/authority/exit/recovery binding qualified under owned isolated paper conditions |
| IN02-D.Q | IN05-D.Q | Development UI presentation observes the same selected route and actual financial facts |
| IN06-B.Q | IN02-B.Q, IN03-B.Q and IN05-S.Q on the final backtesting package | Actual deployed backtesting startup, all eight financial cases, No Trade, repeat/Stop/Save/reload and bounded full-session output |
| IN06-D.Q | IN04-D.Q, IN05-D.Q and IN02-D.Q on the compatible final Development package | Development readiness qualified; existing Development environment remains stopped/unmodified |
| IN07-B / IN07-D | Respective IN06 mode gate and applicable explicit activation instruction | Each actual application mode is selected, launched and observed in sequence; final delivery needs both |

IN02/IN03 backtesting acceptance must not wait for the entire IN05 Development gate or live trading window. Conversely, no application entry submission may occur before IN05-S.Q during ordinary execution, even if its caller bypasses the UI; G.2 defines the bounded qualification-only setup exception. Required recovery qualification is a bounded reuse of normal financial code, not a new recovery system. Existing stack ownership/mode exclusivity is preserved; no concurrent Development/backtesting service or account sharing feature is added.

#### F.2 Shared-host, per-run and financial-owner lifetimes

IN00 identifies the existing components and dependency direction for the shared application port; IN01 implements this small map using existing DI/provisioning/ownership mechanisms. Do not move a harness worker/controller or its full test graph into normal startup. Do not create a generic lifetime framework.

| Lifetime | Owned data/services | Release and isolation rule |
|---|---|---|
| Host infrastructure | Reusable PostgreSQL/NATS connections/infrastructure where required, service factories and host control/UI transport | Established once; no server/process stack per wave. Shutdown cannot abandon a retained financial owner. |
| Selected prepared context | Immutable session/range data, indexes, calendar, calibration and chosen configuration revision | Load on startup/explicit selection; reuse while selected; no preparation or source rehash during Run. Never mutate arrays referenced by another snapshot. |
| Backtesting Run | Fresh RunId/generation/source epoch, virtual clock, detector/cursor, opportunity claims, result scope, isolated financial actor/account/book/ledger/grant binding | Choose the existing database/account/namespace isolation scheme explicitly. Persisted run state is distinct even when infrastructure is shared; do not clear a live ledger to obtain fresh state. |
| Material financial ownership | Existing orders, fills, cash/exposure, idempotency and close/reconciliation work | May outlive cancellation or the UI run. Release only after actual reconciliation/join, or retain under the original run with entry blocked. Save/Discard does not delete these facts. |
| Development live session | Actual market clock/hot-cache owner and persistent existing account/portfolio state | New signals, UI actions or a session rollover never reset account cash/positions, substitute a backtest clock or create fresh historical financial authority. |

One active backtesting Run is sufficient. Admit the next Run only after prior workers/timers/callbacks are joined and its financial scope is safely retired, or return an explicit FinancialClosurePending state. Do not relabel an unresolved run Completed and reuse its scope. Incoming material callbacks keep their original run/ownership/order correlation and must be recorded/reconciled by that owner; stale callbacks must not mutate a newer run or be discarded merely because the UI moved on. Reject stale entry work without discarding real financial fills.

**Evidence gate:** use the existing profit → loss → No Trade cases and one repeated profit in a single resident host. Verify fresh state and immutable shared inputs, no prior orders/cash/claims/clock leakage, and no old callback affecting a new run. Reuse these cases within the existing matrix where applicable; add only the focused ownership/lifetime checks missing from current evidence.

#### F.3 Stable source equivalence versus fresh execution identity

Repeated Runs of the same selected prepared revision preserve the original source coordinates, event/receive/availability times, data values, strategy settings, trigger causes/order and equivalent business decisions, numeric results, reasons and final economics. They do not reuse run-scoped identity. RunId, generation/source epoch as required by the owner, ownership tokens, evaluation/group/decision IDs and order/financial operation IDs must be fresh under the actual contracts. Original source IDs remain original; they are not rewritten to make executions look identical.

Use the existing qualified normalized business/reference comparison and explicit source-coordinate mapping. Compare only the declared run-specific differences through that mapping; never erase numeric, source-cut or business differences with a blanket hash/string normalization. Within each run, snapshot/decision/receipt links and durable evidence hashes remain exact. The UI and query API correlate by current run/source/evaluation/financial IDs; older financial receipts cannot be attached by matching strategy/date alone.

**Evidence gate:** two fresh Runs match the stable source/business view, have distinct execution/financial scopes and retain internally exact links. This replaces the ambiguous revision 2.2 demand to reproduce all decision identities.

#### F.4 Early financial replay performance gate

IN00 records existing limits and provisional numeric full-session targets without requiring the future application path to exist. IN01 uses an early bounded actual-path measurement to confirm or explicitly revise and freeze those targets before IN03 implementation. Neither step is a performance pass until its declared evidence exists. Reuse current measured resident/source evidence and one bounded sample of the changed financial path to estimate 09:30–11:00 and full RTH wall time before waiting for a complete replay. Document the event/row counts and excluded costs. Final full-session qualification still measures the actual run; estimates are not acceptance.

Trace the actual API-to-bridge replay path early. Ordinary resident market advancement and unmatched quote updates must not acquire per-row filesystem/SQL/network roundtrips, native worker command/ACK orchestration, repeated history encoding/hashing or per-row proof files merely because the short-case harness did so. Reuse the existing in-memory unmatched `PublishBacktestingQuote` behavior. Do not rewrite the emulator or weaken its material matching, order/fill/commission/ownership/durability rules. Inbound Development market transport remains its normal source boundary; the resident backtest must not recreate it for every in-memory row.

Actual material financial changes retain their required commits. Strategy decision audit stays at its declared bounded group/approved-entry/final boundaries. Normal quote processing must continue to check existing orders/exits correctly; speed cannot be obtained by skipping stop conditions or dropping financial facts. Calculations remain in memory and serialization-free; required persistence/transport encoding remains outside calculation.

**Evidence gate:** an early bounded actual application profile reports cold host startup, selected-context load, fresh-run setup, pure calculation, nonmaterial price advancement, financial commits, audit and UI/query/Save separately. No per-raw-row setup/proof I/O or unrequested strategy replay; any unavoidable transport is named, measured and justified. The existing 120-second controlled-case ceiling is retained. Do not move run-specific work before Run acceptance to hide it from elapsed time; host startup and explicitly selected data loading are separate reusable lifetimes.

#### F.5 Bounded full-session results and presentation

IN00 records the baseline package's actual input/result/API/UI bounds and provisional numeric targets; IN01 confirms the actual-path profile and freezes acceptance budgets before IN03. IN06 binds the final consumed package to those budgets. Current references include the historical 64 MiB prepared-context ceiling, user-approved 128 MiB incremental strategy/replay scope with separately bounded financial-host memory, 64 MiB resident retained-result default, 16 MiB legacy encoded export, 1.5 MiB resident display response and 4,096 cached UI workflow rows. These are distinct scopes, not memory reservations or permission to raise one to satisfy another. Preserve existing guards unless an explicit separately reviewed amendment changes them.

IN02 uses bounded page/window/cursor behavior for workflow rows, status, detail and financial receipts. The UI need not hold the whole session; its 4,096-row cache must not accumulate without limit or make older rows permanently inaccessible. Evict/reload only display windows from the authoritative current-run result/query source, without recalculating strategy. Preserve all five operator outcomes and their receipt links for the claimed result lifetime. IN03 estimates selected-session row/result volume against these bounds before loading/running the full session. Use existing typed result/projection/store mechanisms; no new general storage framework or unbounded snapshot JSON retention.

Keep execution outcome, projection coverage and Save/export status separate. A response/page limit or oversized legacy export is explicit and must not mark completed trading failed, silently truncate an apparently complete result or rerun orders/strategy. A true backend retained-result limit remains a truthful technical failure with bounded partial evidence and normal financial reconciliation. If the required full session cannot fit, report the exact capacity gap and qualify a compatible bounded representation before accepting IN03/IN06; no hidden disk input fetches or silent quota increase.

**Evidence gate:** a controlled result larger than one UI window remains navigable via bounded pages while the backend preserves authoritative outcomes; a quota-limited export reports its own status without changing execution. The genuine full-RTH case proves the declared memory/result bounds and numeric timing target. Include cold reload and repeat Run; do not widen this into a broad storage/performance campaign.

### G. Preserved noncircular gates — build entry, recovery setup and UI refresh

These clarify IN00/IN01/IN02/IN05/IN06. They add no work package or strategy feature, do not invalidate the accepted eight financial cases, and authorize no execution in this documentation turn.

#### G.1 Initial build acceptance must not depend on later runtime wiring

IN00 accepts the selected source baseline, reproducible compatible build, intended port/dependency direction, configuration inventory, baseline preservation and applicable nonexecuting bootstrap evidence. It does not require the new adapter or live typed route to exist before IN01/IN04 implement them. Candidate routes that are not ready remain unselected/Pending; build success cannot be presented as working financial execution. Resolve actual package/type/registration conflicts at the stage they can be observed, and qualify consumed runtime bindings downstream. Do not import a harness controller/fixture graph or build a fake runtime binding to close IN00.

IN00 records existing resource limits and provisional numeric runtime/memory targets using accepted measurements and the selected input size. It need not produce measurements of the not-yet-wired application. Once IN01.I and IN05-S.Q permit ordinary isolated application execution, IN01 performs the early bounded actual-path profile and freezes the numeric budgets before IN03 implementation. If measurements justify a target revision, record the scope/reason explicitly; do not silently raise guards or claim estimates as passed performance. The 120-second controlled-case ceiling and established memory scopes remain unchanged.

The order is IN00 baseline acceptance → H implementation within IN01.I/IN05 → separately authorized shared qualification setup/recovery proof → IN05-S.Q → ordinary IN01-B.Q execution/profile → IN02-B.Q, with IN03 using the measured budget. H adds no package or execution permission. Runtime single-route selection is verified by the responsible IN01/IN04/IN05 gates; IN06 freezes and qualifies the final complete package after implementation. Each new build remains separate from protected baselines and its predecessor; an initial build is not relabelled as the final deployed artifact.

**Evidence gate:** IN00 can pass without later route implementation or financial effects; no gate requires its own future output as a prerequisite. Record provisional versus frozen versus actually measured performance separately. Later runtime/package evidence must still prove the intended bindings and no duplicate executable route.

#### G.2 Qualification-only financial setup is distinct from ordinary Run

IN05-S.Q must have genuine pending-close and already-filled-close evidence. Creating those recovery test states is permitted only by a separately authorized, bounded, isolated qualification setup using the existing qualified risk/submission/single-actor/emulator/financial recording code and normal ownership. Use fresh test account/database/namespace/operation identities and independently declared controlled source/fixture inputs. Preserved baseline packages/data and earlier failed or recovered ledgers remain unchanged. Do not create the setup state by modifying balances, inserting fake fills, editing a ledger/checkpoint or rewinding a real account.

The qualification effect policy identifies the setup operation, permitted private resources, existing producing financial code, resulting order/fill/close state and its recovery owner. No live broker, existing Development account or ordinary client-selected Run is authorized by this exception. Keep the recovery target's true pending/filled state and source/receipt provenance; normal setup may place the declared test order, while recovery itself adopts/reconciles the existing operation without a new entry, duplicate close or strategy replay. Preserve the setup and recovery receipts as distinct facts. A failed setup/recovery retains its actual records and material owner until normal reconciliation or verified safe quiescence; it cannot be counted as success.

The proof therefore does not depend on first passing an ordinary UI/API financial Run. Recovery setup may use the already-qualified isolated financial fixture path under its explicit qualification permission; ordinary application entry submission stays fenced until the current compatible recovery runtime passes IN05-S.Q. A normal API or UI caller cannot request this exception to bypass the gate. Existing financial/protection/durability checks apply to setup and recovery; no new generic fault/permission framework or financial algorithm is introduced.

**Evidence gate:** separately identified setup creates the actual two required financial states and the current recovery runtime reconciles them with exact receipts, no duplicate submission/replay, normal durable accounting and owned closure. Ordinary Runs remain blocked before IN05-S.Q. The test's setup permission expires/ends with its owned qualification and never enables Development. The present plan update creates no account/order/state and grants no permission to run this proof now.

#### G.3 Financial facts must refresh without a new workflow row

Snapshots and the five operator decisions remain immutable. Broker submission, fill, fee, close, retirement and reconciliation facts can arrive later and have their own correlated financial revision. Correlate them to the correct run/source/evaluation/intent/order/position using the existing financial read model and receipts; never mutate a captured decision, reuse a historical receipt or infer a financial state from the strategy row's color. `RiskApproved`, submission pending, actual submitted, filled, position closed and financially reconciled remain distinguishable observations.

A workflow `afterRow` cursor alone is insufficient. Reuse the existing run/financial query revision or affected-row/view refresh mechanism so a change to an already-displayed row's financial facts is fetched even when there are no new workflow rows. Expose the observed revision/coverage, deduplicate receipts by their original identity and prevent a stale response from overwriting a newer financial view. Preserve normal handling of delayed/correcting financial events through the source read model rather than inventing event order in the UI. Do not add a new event bus, replay strategy or refetch/serialize the whole session for every UI frame.

The current-run financial view continues to reconcile while financial work remains pending, even after source replay ends or the last strategy row is shown. A financial update refreshes relevant visible rows/details/positions/summary; an evicted/reopened page or UI reconnect obtains the latest authoritative financial view for that run. Data/projection unavailable remains explicit. Completed calculations, current financial closure and Save status stay separate, and original signal DateTime is never replaced by a fill/update time.

**Evidence gate:** within an existing controlled lifecycle, read the last workflow row, then allow genuine later submission/fill/close/fee/reconciliation facts with no additional workflow row. Actual HTTP/UI updates must show those facts and final cash/position/closure while the original snapshot and five decisions remain unchanged. Check the existing merge/reconnect path with duplicate/stale revision delivery and bounded page eviction; no resubmission, new strategy evaluation, unbounded cache or invented financial arithmetic is allowed. Add these assertions to the current UI matrix where possible, not a separate broad test campaign.

### H. Focused bridge implementation — inside existing IN01/IN05

Implement [bridge design 2.9](ES-Daily-InMemory-Financial-Bridge-Design-v1.md), aligned with design 1.6/specification 1.5/startup 0.9. These are internal steps, not new work packages, an exception or a broad risk protocol. Preserve current economic code/policies, immutable snapshots, best-effort realtime evaluation and no strategy replay. This document implements nothing and releases no effect gate.

#### H.1 Freeze the two source contracts

PreparedHistorical uses the actual selected host-owned RAM producer, resident immutable history/configuration and fresh Run/clock/claims. Explicit Prepare establishes source provenance; startup loads saved configuration/data and actual runtime ownership; Run does not prepare, rescan/hash history or recertify it through a native sidecar. LiveNative separately binds the real live-cache/producer lease. Optional native replay identifies its own backend/proof and measured costs, and is not a default prerequisite.

Specify owner/epoch, coherent sequence/watermark, instrument/session, raw mappings, event/receive/availability cuts and clock domains, immutable-view lifetime, bounded retention and independent exit subscription. Preserve raw/native producer semantics rather than rebasing one Wave/header/history coordinate to satisfy another reader. Prepared rows cannot acquire invented native IDs. A source lease/progress observation is not a durable source commit, broker ACK or fill. Unavailable producer facts still permit the unconditional snapshot and all five decisions; financial protection authority gates opening, not snapshot creation.

#### H.2 Replace producer AND protection consumers

Freeze a narrow call map and replace all ordinary-observation dependencies below. Do not leave a legacy tick writer running behind a changed consumer. Existing legacy obligations keep compatible exits/recovery until actual closure.

| Hotspot | Required change |
|---|---|
| Worker ObservedNativeJournalEpoch / ActualNativeJournalWriter / NativeJournalOriginalCommandProducer and registrations | Remove mandatory source journal/hash/ACK certification from the default RAM route; use its actual bounded owned source. Preserve old components only under explicit legacy compatibility. |
| Core ForwardFactsOnlyAsync / EsDailyFactOnlyNativeIntake | No actor source commands, manufactured source history, MessagePack encoding or content hashes for ordinary observations. |
| EsDailySnapshotProtectionAdmission, protection/risk codec, bounded exit cursor and opening handoff | Consume an explicit versioned RAM/live source/protection proof. Do not weaken full-journal validators or fabricate EsDailyCommittedExitFrame v1 fields. Preserve genuine parameter-publication SQL association and financial authority. |
| EsDailyMonitoring.Start/Observe and monitor/late-fill catch-up | Reuse the same exit mathematics incrementally on ordered RAM facts. Retain the possibly executed opening interval until actual fill/protection initialization and hand it over exactly once under H.3. Replace frame hashing/serialization and repeated whole-suffix reconstruction/dedup with actual owned identity/sequence; no stop/risk/economic retuning. |
| Resident Before/Commit/AfterSource, Paper reconciliation and broker coverage | Preserve source/quote/handoff/matching order; remove unconditional per-price reconciliation, coverage queries and readback. Trigger bounded reconciliation from real outcomes/financial owner work. |
| Financial intent/protection and recovery readers/read models | Version targeted durable records honestly; distinguish new source leases from actual durable order/fill/accounting receipts and retained legacy anchors. |

Use the [source-contract trace](D:/IFM/Backtesting/ApplicationIntegration-v24/bridge-design-revision-review/source-contract-review.md) and [independent qualification review](D:/IFM/Backtesting/ApplicationIntegration-v24/bridge-design-revision-review/plan-and-qualification-review.md). Confirm actual final consumers; moving I/O into another helper/background writer does not satisfy F.4.

**Gate:** a normal compatible build and focused source/proof/ordering tests, with the new route unselected/off. Across ordinary source/monitor observations there is zero per-observation SQL append/read/readback, source actor command, JSON/MessagePack serialization, canonicalization/hash, proof file, sidecar proof RPC/ACK or reconciliation/coverage query. Required live inbound transport is separately measured. No unbounded per-tick receipt list or full-prefix scans replace the database journal.

#### H.3 Independent ordered exits and exact recoverable state

The same exit policy consumes required trade/declared quote/extreme/clock facts even between ITIs, while strategy is busy/cancelled, or while UI/Save is disconnected. Define and preserve qualified source-versus-quote-versus-handoff/fill ordering; do not introduce hindsight fills, invented liquidity or an executable workflow event per tick.

The sole price/quote/exit pump must not await a future broker fill/timer/task that requires later virtual-time prices. At a material boundary, transfer recoverable ownership durably to the normal financial owner, then allow the independent pump to advance. Pending/accepted-for-submission, broker ACK, Submitted, fill and retirement remain distinct actual observations. Bounded admission applies before accepting new material work; required processing of existing exposure remains owned.

**Late opening fill or commission visibility:** before the order can execute, arm bounded coverage at the earliest possible execution cut under the qualified source/quote/admission order. Keep all policy-relevant ordered observations until actual fill identity, execution cut, required commission/cost facts and protection initialization are available. The actual fill cut is distinct from proposal time, report-arrival time and the current cursor. Map it to the declared producer domain with explicit same-time ordering. Missing or ambiguous mapping is not permission to use the latest price or a guessed ordinal.

PreparedHistorical pins immutable source indices and the bounded source view needed for that interval. LiveNative uses a declared bounded retained slice or an equivalent incremental tracker proven to preserve the same policy state while fill/cost facts are pending. Freeze the numerical capacity/retention bound and its owner/release rule before qualification, within existing memory limits. If required coverage is missing, overwritten, out of epoch, gapped or over capacity, retain the actual financial owner and available protection, fence new entries and invoke the selected existing safety/recovery policy. Do not silently trim the interval or loosen protection. This adds no per-observation SQL, hashing, serialization or historical strategy replay.

Initialize from actual fill/entry/locked-threshold and required fee facts, consume the retained interval in policy order through an explicit handover watermark, then continue strictly after that watermark. Serialize the catch-up/live transfer so each required observation affects the monitor exactly once; duplicate or reordered fill/commission notifications adopt the same fill/owner and cannot restart protection or close submission. Do not repeatedly rescan the complete post-entry prefix. The independent source/quote pump must not await a future fill or delayed commission report; required data remains bounded and owned while those reports are pending, including after UI Stop.

If catch-up discovers an already-touched stop, latch the same stable close operation through the normal durable financial path. Submit/reconcile using the actual current executable source/quote and existing broker/emulator ordering. Never fabricate a historical fill, rewind live time, rerun entry operators or claim synchronized and delayed reporting must have identical execution PnL. Existing stop calculations, fee requirements and accounting remain unchanged.

At exit detection latch one stable close identity, position/owner/policy and source cut. Persist it through the existing durable financial command/event/idempotency path before it can be forgotten. Further prices, Stop/retries and recovery adopt/reconcile the same close. Distinguish before append, committed before dispatch, dispatched/unknown reply, accepted pending fill, filled pending accounting and actual retired ownership. A callback returning success or a terminal UI row cannot clear the gate.

Post-crash startup reconciliation, valid-position/risk assessment and urgent-close ownership belong to the portfolio risk manager. Refer to revision 2.7's deferred design TODO above. The strategy entry gate remains closed until that owner can reconcile actual and potential broker exposure and confirm risk clearance; independent financial reconciliation and urgent exits must remain able to run.

The missing pre-close volatile extreme/stop/cursor recovery mechanism is not silently fixed or replaced with a guessed historical state. Record unavailable protection as uncertainty for the later risk policy. Exact reconstruction is not the only possible policy. Current scoped bridge qualification preserves material durability, normal independent exits, pending/filled-close reconciliation and truthful stop/retain behavior without claiming full crash restart. Do not add per-tick SQL, strategy replay or a broad risk-manager implementation before the deferred design review.

#### H.4 Targeted financial durability and retained lifetime

Preserve normal risk, protected single actor, broker/emulator matching, costs, accounting and financial owners. Durable material handoff records capture bounded source/decision/protection context; actual close/amend/protection, order/fill/fee/cash/grant/capacity transitions retain normal integrity/persistence. Keep derived marks distinct from actual value postings under the current cash policy. Do not relabel every price row a financial event or suppress a real posting to pass a performance count.

Best-effort snapshot/decision audit and PostgreSQL read models are separate bounded observers, not executable signal replay or a source-progress gate. A required pre-handoff financial commit failure cannot be called Submitted and must not rerun strategy. Technical failures cannot become green happy No Trade.

UI Stop cancels new strategy admission only. Source/quote/clock, close, fills/accounting and callbacks continue under actual material ownership until flat/drained/joined, or remain retained with evidence and new entry blocked. Cover partial allocation, source gap/EOF while open, unknown close, incompatible proof, relevant financial recording failure and failed disposal/join. Never synthesize an EOF fill quote, alter balances directly or abandon late real fills. Save failure cannot replay; Save/Discard cannot discharge an obligation.

#### H.5 Shared recovery before ordinary effects

After IN01.I wiring, build the exact compatible recovery runtime and qualify IN05-S.Q using G.2's separately authorized, bounded isolated setup. Produce genuine pending-close and already-filled-close states through qualified normal financial code; recovery adopts/reconciles without new entry or strategy replay. Cover new protection/close proof versions and applicable retained legacy formats. A v1 committed anchor cannot be forged and an old fixture qualifies only the state/format it actually produced.

G.2 is a noncircular setup permission, not a market-journal exception or ordinary client bypass. No state is created by this documentation. Preserve original setup/failure/recovery records. Missing current-package material durability, independent-exit or scoped pending/filled-close evidence leaves ordinary financial Runs blocked; full startup/crash recovery is deferred under revision 2.8 and is not certified by this gate; it cannot be closed by a stale executable or pure double.

#### H.6 Morning Bull first, then the successor matrix

After authorized IN05-S.Q, qualify ordinary resident Morning Bull profit first through the new bridge and existing normal financial code. Reuse prepared inputs, create fresh trading/clock/claims/book/grant/ownership, and inspect actual stop levels, opening/close receipts, economics, durable readback and real joined closure. Then Morning Bull loss, No Trade and repeat profit in the same resident host. No Trade has no trade orders/fills or unrequested value changes beyond its declared established baseline.

**Focused late-fill catch-up qualification:** these cases extend the existing IN01/IN05 ordering/protection tests; they add no new work package, fault framework or research rerun.

| Case | Required evidence |
|---|---|
| Opening fill notification delayed beyond an extension and raw stop touch; commission delivered separately and late | Actual execution/source cut is retained, required fee facts are honored, and the once-only catch-up reaches the same policy state and stop-trigger decisions as synchronized observation at a common source cut. A touched stop yields one normal durable close intent; later actual executable quotes determine execution and accounting, not a fabricated historical fill or forced PnL equality. |
| Duplicate/reordered fill and commission notifications, including an observation at the catch-up/live handover cut | No missed or double-applied observation, second initialization, duplicate close or lost activation/ratchet; material identities remain the original ones. |
| Unknown/ambiguous fill cut, source epoch gap and retention-capacity exhaustion | Explicit fault, retained actual owner/protection and fenced new entries; no initialization from the newest price, silent clipping, fake continuity or fake flatness. |
| UI Stop or slow/disconnected UI/audit while an opening report/catch-up/close is pending | Entry admission stops but bounded source/quote/clock retention and required financial continuation remain owned; no future-fill/commission wait deadlocks the sole price pump. |
| Many nonmaterial observations while fill/commission is delayed | Zero per-observation SQL/readback, hashes, encoding, source-journal/proof work or repeated whole-prefix scans. Report peak retained range/bytes and actual financial-transition writes separately; overflow behavior is exercised rather than increasing bounds. |

Profile a short representative sample early to estimate 09:30–11:00/full RTH; measure the full claimed window for acceptance. Count N ordinary observations, T ITI/milestone groups and M actual material transitions separately. Flat streams at two N values and an open-position/nonmaterial stream must keep source SQL/proof counts zero; setup/material counts cannot scale automatically with N. Report source/monitor/reconciliation, SQL/transport/ACK, serialization/hash, allocations, managed/native/RSS peaks, bounded backlog and actual joins by purpose. Historical approximately 1.3-second nonfinancial timing is not a financial measurement.

Preserve the 120-second short-case ceiling; 64 MiB prepared context; approved 128 MiB incremental strategy/replay with separately bounded financial host; and existing 64 MiB result, 16 MiB export, 1.5 MiB response and 4,096-row UI limits. Separate cold startup/load, explicit Prepare, accepted-Run-to-first-decision and actual joined terminal time, material I/O, UI/query/render and Save. Do not hide work outside the case timer or silently raise limits. Freeze actual budgets under G.1 before IN03.

IN02-B.Q then proves actual current-run HTTP/Rust UI, including G.3 late financial revisions without new workflow rows. IN03-B.Q adds genuine four-strategy/full-RTH data and reuse; short controlled waves do not prove those windows. Extend to all eight profit/loss cases on the same exact successor package, plus No Trade and narrowly affected failure/ordering cases; retain the accepted numeric oracles without retuning. IN06-B.Q proves actual UI invocation, reload/Stop/Save, financial durability, flatness and shutdown.

In parallel after IN01.I: IN04-D.Q qualifies genuine LiveNative/hot-cache ITI/milestones initially nonfinancially; IN05-D.Q requires it and IN05-S.Q; then IN02-D.Q and IN06-D.Q. IN07-B/D require their respective IN06 gate and explicit activation. No concurrent cross-mode ownership feature is added; Development and financial execution remain stopped this turn.

#### H.7 Evidence reuse, successor packaging and rollback

Retain IN00's frozen seven-role v1 build-readiness/inventory; changes require separate successor source/packages/configuration and affected qualification, not resetting IN00 or mixing DLLs. SP16/SP18 and the 303-group/6,060-decision repeated runs remain nonfinancial source/business/performance references. V33/TFV8 eight-case results remain their original controlled financial/economic/protocol evidence, not a new bridge/current UI/current recovery pass. The 38 pure successor cases retain only the contracts actually tested; newer origin/bootstrap/source/protection changes need exact separate results. Incomplete builds/unexecuted checks remain Pending. Reuse only affected evidence; no full research rerun or Rust rewrite is introduced.

Preserve DR1/SB1/V33/original V8, accepted task-local TFV8, legacy research, prepared revisions, IFM databases/broker data and original failed/recovered records. Version source versus durable financial/protection receipts/readers explicitly. Keep compatible recovery for retained old obligations; never rename sparse data a complete journal or rewrite financial history. Freeze the final whole consumed API/host/native/UI/contracts/readers/mode configuration at IN06; a compile is not runtime/activation proof.

Rollback selects a compatible whole application package/configuration. Stop new entries, actually drain or retain original financial ownership and its required source/exits, then switch. No database restore, balance change, deleted fill, fixture account substitution or lost obligation undoes a submitted trade. A restarted producer gets its actual new epoch, not a fabricated continuation ACK. IN07 observes the actual post-selection source/UI/financial state; physical legacy removal follows accepted cutover and retained-obligation compatibility.

**Present authority:** documentation only; no source/test/config/schema edit, build/test execution, service/financial setup, Development/financial execution, per-tick-I/O exception, deployment, commit or push is authorized. H adds no package. Integration remains **1/8 qualified (12.5%)**, IN00 build readiness only; IN01–IN07 remain Pending. Keep Implementation, Qualification and Activation separate.

## Historical revision 2.1 — accepted in-memory delivery plan

**Five revision 2.1 clarifications:** (1) a firm in-memory strategy-input boundary and minimum host; (2) an explicit visibility cursor and deterministic virtual-time/timer ordering; (3) a small low-overhead C# fault foundation, with advanced financial fault campaigns deferred; (4) memory ceilings rather than allocation reservations; and (5) early measurement and progressively lower working targets while preserving the 120-second hard ceiling. No milestone is added and no implementation acceptance changes.

### Historical implementation authorization and evidence — 2026-12-24

**Latest fixture authorization:** use new, independently qualified short SyntheticControlled fixtures for IM04–IM08, profit first. This explicitly amends IM00's long-fixture selection while preserving the original README/profile receipt and V33 data. Keep the same normal C# workflow, risk, single actor, protection and emulator, genuine source commits/native ACKs and 120-second case ceiling. Freeze new source/calibration/publication pins and input-only expectations before financial execution. See [the fixture amendment](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/tools/backtesting/InMemoryCSharp/ShortFixtureSelection.md). Development remains stopped. Historical pending-choice statements below record the previous blocker, not a request to pause this authorized work.

The subsequent user instruction is to complete all nine IM milestones, stopping only for a verified blocker, then finish the C# plan through SP19. It authorizes necessary candidate implementation and isolated paper/emulator qualification. Development, live brokers/accounts and the separate Rust production roadmap remain excluded. Preserve DR1/SB1, research baselines and all sealed evidence. Earlier drafting-only execution stops in this document describe its publication history, not a request to stop the now-authorized implementation.

- **IM00 accepted:** exact composition, independent original V33 profit/loss pins and No Trade recipe frozen in [the candidate profile](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/tools/backtesting/InMemoryCSharp/README.md) and [the frozen input receipt](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/im00-frozen-profile.json).
- **IM01 accepted:** bounded immutable typed context, original input pinning, fresh availability cursors and copy-on-write overlays; 11 focused checks passed. Full replay composition remains IM02, not implied by loader acceptance.
- **IM02–IM03 accepted:** actual candidate policies, normal policy projection and frozen synthetic publications produced 40 ITIs, 160 snapshots and 800 decisions. NoFault/null-observer parity passed across fresh scopes. One observed wave took 12.17 seconds, with sampled incremental private memory 27.9 MiB and compressed evidence 4.34 MiB. This qualifies evaluation and fault infrastructure, not financial profit/loss. [Evidence summary](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/prepared-candidate-NoFault-f16700e55a914b9eb1761da0111bc7c7.json.gz.summary.json).
- **Financial compatibility:** one shared optional journal reader and genuine postcommit cache preserve normal default database behavior and existing protection checks. Candidate assemblies and focused commit/cache tests are being qualified. Native ownership is not fabricated, and no per-row input database fallback is allowed.

The corrected IM04 candidate passed package admission (1,266 pins) and financial construction. Its first actual attempt failed because the new memory receipt branch updated only the child supervisor, bypassing the existing authenticated parent progress publication. A read-only database inspection confirms real source replay progressed; absence of per-row files was not proof of a startup stall. The original 120-second budget remains unchanged. Private run 
inancial-lifecycle-c2279973b7ef4d62b51800d64e468b20 was safely operator-quiesced after zero material effects were verified; its dump and 2,940 files remain preserved. Its original failed/unjoined ledger is unchanged and it is not a lifecycle pass. The coarse actual-completion progress bridge builds with 46 focused checks passing. Qualify the future unadmitted-startup cleanup connection before retrying. IM05–IM08 remain gated.

**Verified IM04 blocker:** the corrected V6 run failed its 75-second preparation window (120 total, 45 reserved cleanup) at 75.025 seconds; its last published authenticated native/source checkpoint was raw 894 of the required 1,407-row prefix. The source/financial compatibility boundary and bounded choices are documented in [the blocker decision note](backtesting-inventories/2026-12-18/IM04-Prepared-Source-Performance-Blocker.md). Exact-scope operator quiescence preserved the complete database and 3,048 files, left the original failed/unjoined ledger unchanged and proved all private test processes/ports stopped. No financial orders, fills, positions, receipts or workflow decisions existed in that run. New recommended short synthetic fixtures require an explicit change to IM00’s frozen fixture selection; no old source is silently shortened. IM05–IM08 and SP16–SP19 remain gated.

The machine-readable [work ledger](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/work-context.json) records accepted IM milestones. No previous V33 run is relabelled as acceptance of the new profile.

**IM07 accepted — bounded failure campaign:** [Root acceptance](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/IM07-acceptance-v1.json) and [independent verification](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/independent-im07-verification-v1/verification.json) qualify all16 cases against the same V7 C# workflow. Reused immutable inputs and fresh case-local state produced14 reached/fired/matched scripted faults plus actual malformed-load rejection. Before/after faults cover all five operators, missing EMA20 remains typed InputUnavailable, technical faults remain Error, duplicate ingress produces one test handoff, and known rejection/cancellation occur before any financial adapter. The initial10/16 failed attempt remains preserved. The only corrections were harness-owned synthetic calculation validity and exact AFTER-fence assertions;31 focused checks and independent review passed, with unchanged strategy/risk/financial modules. The final campaign completed in10.5771917s including package checks, preparation, output writes and process exit. This does not qualify financial outages, broker rejection, fills or recovery. Development remains stopped; DR1/SB1/V33 and all original evidence are preserved. IM08 remains pending.

### A. Deliver the C# proof before expanding the Rust implementation

**Latest IM08 evidence:** [accepted qualification](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/IM08-acceptance-v1.json), [consolidated performance](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/im08-rust-handoff-v1/Performance.md), [frozen handoff manifest](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/im08-rust-handoff-v1/freeze-manifest.json) and [final OS absence](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/independent-im08-v8-verification-v1/os-absence.json). The bundle pins65files including61 curated contract/policy/driver source copies, along with original inputs, package manifests and results. Full financial reuse means fresh OS/account state with unchanged prepared files/history; the separate two-run pure qualification proves same-process immutable context reuse. One warm observation2.2963s supports a provisional5s pure target; use115s as a provisional financial working target while retaining120s hard. Small sample counts do not establish tail latency or long-run no-growth guarantees. Earlier blocked evidence and recoveries remain separate.

The immediate deliverable is a small application-backtesting harness that can execute **one Morning Bull wave at a time through the existing C# workflow**, using prepared immutable data and fresh trading state. Deliver the cases in this order:

1. Morning Bull profitable full lifecycle.
2. Morning Bull losing full lifecycle, after the profitable case is accepted.
3. Morning Bull explained No Trade, after the losing case is accepted.

Each prepared case has a **120-second hard wall-clock ceiling, not a target duration**. Minimize actual elapsed time and allocations from the first runnable case; do not consume the allowance through artificial pacing or unnecessary work. Deterministic failure-injection capability is part of this first C# deliverable: install and verify its passive/NoFault form before the first profit run, then prove a small focused edge/known-error/unexpected-error catalogue. The C# work establishes a usable reference and portable cases for later Rust work. It is not a production rollout, an exhaustive chaos framework, or a new strategy implementation.

Do not optimize trading parameters, change the selected Morning Bull stop policy, reconstruct research results, or substitute a new calculator to make these cases pass. Select the exact existing strategy/policy package and independent fixture oracles in IM00. Preserve the distinction between supplied/synthetic-controlled fixtures and genuine source-derived evidence.

### B. Minimum architecture composition

```mermaid
flowchart LR
    P[Prepared immutable context and one wave] --> L[Bounded memory loader]
    L --> R[Visibility cursor and virtual-time driver]
    F[Deterministic fault script] -. test boundaries .-> L
    F -. test boundaries .-> R
    R --> S[Unconditional immutable snapshot]
    S --> W[Same five C# workflow operators]
    F -. test boundaries .-> W
    W --> N[Explained No Trade]
    W --> X[Existing risk / single actor / emulator]
    F -. test ports .-> X
    X --> C[Actual close and flat state]
    N --> V[Final result and evidence verification]
    C --> V
```

| Component | Minimum responsibility |
|---|---|
| Offline preparation | Produce the required history-derived calibration, parameters, indicators, calendar/contract facts and short wave once, with versioned provenance. Reuse this output across cases. |
| Prepared-data loader | Load the required context and wave once into shared immutable typed arrays; verify their package identity and structural encoding at the load boundary. Borrow read-only slices for cases instead of copying or reparsing the same data. |
| Fresh run scope | Create new mutable strategy/session state, identifiers, queues, orders, fills, cash/positions and case-local evidence. Shared caches may contain only verified immutable context. |
| Replay driver | Own the visibility cursor and jump to the next supplied event or due logical timer. Deliver ordered ITI, required price observations/milestones and execution prices through the normal serialized route, including the independent exit path. No wall-clock pacing of historical market time. |
| Snapshot builder | Capture the actual input cut without an eligibility-admission gate. Store bounded resolved values and provenance; do not copy months of history into every snapshot. Missing/invalid business values retain their typed diagnostic representation. |
| Workflow | Invoke the same five C# operator implementations and normal target/group resolution. Operators make their own business decisions from the snapshot and declared immutable bindings. |
| Financial adapters | When separately authorized, reuse the existing risk, single actor, submission, emulator, protection, fill, close and financial-recording code. Keep financial durability and ownership checks. |
| Fault injector | One small harness-owned dispatcher/decorator at named boundaries. Parse/index its bounded script once at load. NoFault performs no per-record allocation, reflection, formatting, logging or fault-evidence creation; only necessary boundary checks remain. Actual fired faults retain bounded evidence. |
| Result recorder/verifier | Retain the snapshot, all five operator outcomes/explanations, event links, injected faults and final assertions. Verify durable financial state at final readback when execution was authorized. |

**Firm memory boundary:** after loading the prepared package, every market/strategy-data lookup must be served from the snapshot or its declared read-only in-memory context. This includes prices, bars, indicators, calendar/contract facts, calibration and effective parameters. There are no filesystem, network or database fetches for these inputs during replay, no repeated JSON/controller-state reconstruction per market record, and no live parameter preparation. A small C# host contains only the driver, snapshot/normal workflow components, bounded results and the existing execution components actually required by the selected case.

IM00 must name the exact component/port whitelist and classify each dependency as shared immutable context, fresh case state, financial persistence/authority, or deferred integration. Keep full provider/download/feed bootstrap, UI, archive scanning, unrelated actors, native optimization and broad transport/control frameworks outside this profile. Reuse in-process ports; retain an existing required execution transport only as an explicit, measured dependency of the normal financial components. This does not authorize another transport implementation.

**Financial boundary:** the existing actor may own account/position state in memory, but real order/fill/value-change recording, ownership and required financial checks remain in the normal adapters. Record their necessary I/O separately in the timing report and include case-specific costs in the full case deadline. An in-memory journal/mock cannot qualify actual financial durability. Bounded decision evidence stays in memory until the existing contract requires persistence, including any required pre-handoff commit and final readback; there is no per-market-row audit database round trip by default.

If a reused component requires external strategy-input I/O or a production-code hook to satisfy its contract, record the precise compatibility gap. Do not silently bypass a guard, recreate the whole host, or weaken the firm memory boundary to make the case run. Resolve the smallest isolated adapter gap explicitly before implementation.

Required existing parameter datasets may be frozen read-only bindings in the prepared context until the same C# operators no longer require them. This milestone does not remove production parameter mechanisms. Every effective value consumed by a decision must remain identifiable in its snapshot/evidence.

Normal target resolution remains visible. A case may declare Morning Bull through an existing supported workload configuration; it must not force eligibility or alter group resolution to suppress an otherwise normal target. Any additional snapshots/targets generated by the shared entry route remain traceable.

### C. Memory and validation rules

**Explicit user scope amendment for IM08:** retain the128MiB incremental limit for **strategy/replay work**, while measuring and bounding the existing financial host separately (C# owners, required native process, PostgreSQL and NATS). This is the user's explicit answer, not an inferred financial-host exception. See [the pinned amendment](D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/IM08-memory-scope-amendment-v1.json). Report the measured baseline, sampling coverage, allocations and actual process/resource guards for each scope. Do not move the baseline after case preparation, call worker-only numbers aggregate memory, raise any existing resource guard silently, or change the120s hard deadline. Other64MiB context/8MiB wave/16MiB evidence limits remain unchanged. Prior blocked evidence is preserved and does not become a pass through this amendment; new qualification is required.

1. Load the **required prepared subset**, not both raw-tick years or the whole application data estate. Prefer compact typed arrays and shared read-only views. A fresh case borrows immutable context and allocates only its mutable state and bounded output; avoid object graphs, duplicate arrays, per-record JSON and per-record database work. Add pooling only for a measured allocation hotspot, not as a new memory-management framework.
2. Build each decision snapshot from small resolved scalar values and stable provenance. Do not copy historical arrays into snapshots. Immutable prepared arrays cannot be returned to a pool or modified while any case uses them; temporary buffers cannot be reused while a snapshot/evidence object still borrows them. Persist self-contained decision snapshot values, not dangling buffer pointers. Derivation references must resolve for the supported evidence lifetime.
3. Validate originals and calculate reusable features during preparation. At case load, check the package's version, identity/hash, declared sizes, ordering, time/source cut and structural encoding once in memory. Hashes use established libraries; preserve original numeric precision.
4. Load validation must not become a hidden strategy-eligibility gate. A representable trigger with missing/invalid business data still creates its snapshot and reaches the owning operator. Truly undecodable or structurally unusable fixtures fail as InvalidFixture; that is not a No Trade result.
5. During execution, retain normal strategy decisions and material financial safeguards. Strategy-input reads follow the firm memory boundary in B. Validate the reusable package once at preparation/load; do not repeat its hash, serialization or database checks at each signal. Required financial authority/durability checks remain real. An incompatible reused adapter is an explicit IM00 gap, not a reason to reintroduce the full feed harness or silently remove a component guard.
6. Verify the result/audit at meaningful boundaries and at case completion. Market records may remain in memory; order submission, fills, financial value changes and existing required financial checkpoints retain normal durable recording. Audit buffering is bounded and cannot turn a failed write into success.
7. Freeze explicit input/event/snapshot/evidence limits before implementation. The initial **ceilings** are **64 MiB prepared context, 8 MiB wave arrays and 16 MiB case evidence**, with **128 MiB maximum incremental case memory above the measured idle host**. These are limits to qualify, not reservations, preallocation sizes, expected usage or measured achievements. Size arrays/buffers to the actual fixture and share them rather than allocating to the ceilings. Report actual idle/shared context, peak private memory, managed heap, allocated bytes and case increment separately. An oversized input fails clearly; do not silently raise the envelope or load unbounded history.

### C.1 Visibility cursor, virtual time and data lifetime

Loading the full short wave does not make its future values visible. The replay driver maintains a case-local delivery/availability cursor. Every lookup for a snapshot, indicator/configuration version, market price or execution input respects that cursor and the declared availability/source cut, as well as the normal freshness rules. A generic “latest value” lookup over the entire loaded array is forbidden. A captured snapshot remains unchanged when later inputs arrive. Fault variants use copy-on-write overlays for the affected values/events; they never mutate shared context or expose future data.

Logical time advances directly to the earliest next input or due timer needed by the existing workflow, protection, emulator or exit path. Preserve the normal equal-time ordering and source ordinal; freeze that rule in the case contract instead of inventing a new price-versus-timer priority. Settle work due at the current cut before advancing when its normal contract requires settlement. A future logical timer must not hold the current frame waiting for physical seconds or deadlock advancement. Keep every price observation required for crossings, trailing stops, matching and exits; no stride, coalescing or prepared milestone may change those outcomes.

The physical monotonic clock is used for cancellation, the hard deadline, bounded joins and measuring actual I/O. A replayed trading hour does not take a physical hour. Fault delays declare logical-delay versus physical-timeout semantics; only an explicitly selected physical-timeout case may deliberately consume real waiting time, still within its bound. The ordinary NoFault path never sleeps to emulate market time.

### D. Case and oracle contract

Each case declares: case/schema version; strategy and policy package hashes; source classification/provenance; prepared-context hash; contract and session/calendar/time-zone identity; starting account and empty trading state; costs, sizing and margin policy; deterministic IDs/seed where needed; ordered ITI/price/execution inputs; maximum event counts; fault script; expected operator/financial outcomes; and required final state.

Use the existing qualified Morning Bull profit/loss fixtures and independent expected values where compatible. Their earlier acceptance does not automatically qualify this new runner. An expected result must be frozen independently before the run and must not be generated from the run's actual output.

Input ordering must include enough genuine observations to produce entry and exit conditions. Do not invent ITI events for a price-only threshold crossing. Prepared milestones must either be derived by the existing trigger logic from supplied observations, or have an explicit independently qualified fixture/provenance contract. Execution prices must reach the existing emulator matching path; a strategy exit intent is not a completed close.

For the first No Trade case, select an actual Morning Bull business non-qualification with otherwise usable data, preferably inside its normal morning horizon. Freeze the precise owning operator and explanation in IM00. Missing publisher/parameter preparation or a technical exception must not be relabelled as a valid happy-path No Trade.

Every usable trigger must have its immutable snapshot and five linked operator records. Distinguish Evaluated, NoTrade, NotApplicable/NotReached, Rejected and Error according to the normal contract, with reasons for downstream non-execution. Do not fabricate evaluation of an operator that did not run. A green/approved risk decision is not TradeSubmitted: that label requires an actual observed submission handoff. With financial execution disabled, an approved intent is recorded as execution disabled, not as a filled/profitable trade.

### E. Failure injection is part of the first deliverable

Implement a small scripted injector using existing harness ports/decorators. It must be available and demonstrably passive **before IM04**, so later failure tests do not require rewriting the runner or strategy. IM03 delivers one bounded data script and one dispatcher/decorator, not a plugin system, expression language, generic interception framework or production strategy branch. Parse/index the script once; use fixed named boundaries and occurrence counters. The NoFault fast path creates no per-record objects/logs and does not allocate a record for every boundary it passes.

The required first C# foundation is NoFault plus typed missing input, known pre-handoff rejection and unexpected exception actions at the load/snapshot/operator/pre-submission boundaries. Before/after operator hooks preserve what actually ran. Duplicate/delay/drop actions are added incrementally only when the selected focused case needs them and a real existing input/callback port is available. Comprehensive randomized campaigns, financial outage/recovery and guaranteed-exit fault matrices belong to later scoped Rust/risk work.

Each fault entry contains `FaultId`, named boundary, before/after placement, trigger/event selector, occurrence number, action and bounded arguments, deterministic seed where applicable, expected failure class and expected side-effect state. Record requested, reached, fired and observed separately. A case expecting a fault cannot pass if its fault never fired. NoFault and replaying the same fault script must be reproducible.

| Boundary family | Delivery tier | Injection capability | Required observation |
|---|---|---|---|
| Package/load | C# foundation | Controlled malformed/omitted input or load exception on a copied case package | InvalidFixture or explicit load failure; original package unchanged. |
| Snapshot/input cut | C# foundation; disorder extensions as needed | Typed missing/stale/unavailable value, duplicate/out-of-order input or capture-boundary exception | Actual snapshot/technical incident and source identity; no invented default or silent dropped trigger. |
| Each of the five operators | C# foundation | Before/after hook; known typed rejection/error; unexpected exception type | Original owning operator, decision/error, explanation and which later operators ran or were not reached. |
| Risk/submission boundary | Pre-handoff: C# foundation. Post-handoff: later gated extension. | Before handoff rejection/exception; later after-handoff lost-result/unknown-outcome script | Distinguish NotSubmitted from Submitted/OutcomeUnknown using actual evidence. Never resubmit or label flat merely to complete a test. |
| Emulator/fill callback | Later gated extension; not an IM03 prerequisite | Delayed, duplicate or explicitly absent callback through the test port | Existing matching/deduplication behavior and actual fill/position/account state. No fabricated fill. |
| Financial record/exit boundary | Later Rust/recovery scope unless an existing qualified port is explicitly selected | Before/after existing recording/exit port hooks | Existing commit and exposure evidence; no weakened durability, suppressed exit or automatic strategy replay. |
| Finalization/cancellation | Minimal pre-material-effect case in IM07; extend only as needed | Cancellation or verifier/cleanup exception | Original cause, completed/pending work and preserved state. A timeout cannot become a pass. |

Faulted variants must not mutate the shared prepared context or the original fixture. Apply faults at their declared boundary: malformed-package faults may act before load, while duplicate/out-of-order event faults act after successful load so the loader cannot sort, filter or validate them away. After-hook faults must preserve any decision, submission or financial commit that already occurred; they cannot retroactively report NotSubmitted or undo a recorded result. All delay/drop actions are bounded by the same physical case deadline.

The later financial rows describe extension points and future gated qualification; they are **not** required capability or completion gates for IM03/IM04 or this first minimal C# proof. They do **not** authorize financial execution now or require a recovery protocol. Keep stable portable point names/contracts in the Rust handoff, with unsupported points explicitly unimplemented/unqualified. Execute a post-handoff fault only after its existing recovery path and separate execution authorization cover it.

Maintain two independent result dimensions: **execution outcome** (for example NoTrade, Error, Rejected, CompletedTrade, FinancialOutcomeUnknown) and **test verdict** (passed expected outcome, failed, timed out, inconclusive or retained for recovery). An expected injected exception can satisfy a test assertion while the workflow still visibly records Error. Never change it to green/NoTrade or discard the original exception to satisfy the test.

“Unknown failure” means the runner can contain and report an unexpected exception/failure class that the strategy has no dedicated handling for. It does not mean every possible failure has been enumerated or recovery proven. Rust may use different error types; retain portable normalized categories plus the original implementation-specific diagnostic.

The initial C# fault catalogue is intentionally small: structural load failure; one typed missing business input; unexpected exceptions at the five operator boundaries using the same generic hook; a known pre-handoff rejection; one duplicate trigger/one-shot case added at IM07; and cancellation before a material effect. Run only the financial subsets authorized at that time. Larger outage, exit-loss, partial-fill and crash-recovery matrices are Rust/recovery follow-up work with explicit status, not implicit passes.

### F. Financial resilience and current stop

Best-effort real-time evaluation and **no production strategy replay** remain unchanged. Deliberate historical replay in a test is not recovery/re-dispatch of missed live strategy intent. Do not replay the strategy after an ambiguous financial handoff.

The current instruction keeps all financial execution disabled. Implementation may later build/load fixtures, test pure decorators and run authorized nonfinancial evaluation, but an intent-only run cannot qualify profit, loss, actual fills, realized PnL or financial durability. IM04/IM05 full lifecycle acceptance therefore requires a later explicit release of isolated financial testing. No live account/broker access is part of that release by implication.

For an authorized financial fault after handoff or while a position is open, preserve the actual grant, orders/fills, account and journal state. If existing recovery cannot resolve the outcome, report FinancialOutcomeUnknown/RecoveryRequired, retain evidence/resources appropriately and stop that case. Do not clear a position, reset the database, force a synthetic close or declare flatness. Broker-handoff and guaranteed-exit resilience remain the portfolio risk/execution design's responsibility; broad resilience is not invented in this harness plan.

### G. Minimize runtime; retain the 120-second hard ceiling

For each **prepared case**, start the physical monotonic timer when the runner accepts the case command, before loading its prepared inputs. Include memory loading/structural validation, fresh mutable state, replay, all normal required execution/financial acknowledgments when authorized, final audit/readback, normal case cleanup and joins. End only when the actual terminal outcome and required evidence are complete. The logical market clock cannot reset or extend this physical deadline.

One-time fixture preparation and a declared reusable private test-host startup are separately measured. Any case-specific preparation is included in its case time; it cannot be hidden in a warmup phase. Report cold-start and prepared-run timings separately. Reuse immutable context only under a declared cache key; a changed policy/input/version forces explicit preparation/revalidation.

A valid profit/loss case must close and be flat before 120 seconds. A valid No Trade must finish with all required decision records and no submission/fill/exposure. An expected fault case must reach its specified observable safe terminal outcome within the same bound, or report timed out/inconclusive/recovery required; an expected exception alone is not permission to abandon an open position.

Begin timing and allocation measurements in **IM02**, from the first runnable/NoFault case; do not defer performance discovery to IM08. Report load, fresh-state setup, replay/workflow, authorized execution/durable I/O, and verification/cleanup separately, without adding overlapping spans as wall time. Record original input/trigger counts and actual five-operator outcomes, so apparent speedups cannot come from omitted work.

**120 seconds is a safety ceiling.** The engineering goal for a warm, evaluation-only in-memory wave is low-single-digit seconds; this is an aspiration, not a measured promise or financial-lifecycle acceptance. Establish a tighter working budget from the first measured case, optimize the dominant cost, and reduce the working target as repeatable results support it. Full lifecycle targets must include the existing real financial acknowledgments and final verification. Passing at 119 seconds is within the ceiling but is not evidence of an efficient architecture.

Record cold start, first prepared run and the required warm repeat separately. Report actual sample count and elapsed/allocation results; do not claim statistically meaningful tail latency from a tiny case set. IM04 measures profit as soon as authorized, IM05/IM06 measure their cases, and IM08 consolidates evidence/reuse rather than beginning profiling. Do not add an exhaustive benchmark programme or performance framework.

Use a few boundary counters/monotonic spans, not per-row serialized logs, repeated controller parsing or database readbacks. Keep the original fault and first blocking stage visible promptly; no blind retry/bootstrap loop, hidden case work or silent deadline extension.

### H. Ordered implementation milestones

| ID | Work and dependencies | Acceptance gate | Current status |
|---|---|---|---|
| IM00 | Freeze the minimum component/port whitelist, all-memory strategy-input map, separate required financial I/O, existing C# policy, three independent oracles, visibility/equal-time rules, actual-size ceilings and authorization. Inventory compatible V33/SP evidence and exact binding gaps. | Concrete in-memory profile; no live-input dependency or hidden full-host bootstrap; every necessary exception explicit. | Accepted; frozen profile and original oracle pins. |
| IM01 | Build/load the compact context and one-wave packages; depends on IM00. Use shared immutable typed arrays/read-only slices and copy-on-write fault overlays sized to actual input. | Package/provenance verified once, no future lookups beyond the cursor, no duplicated history or allocations to the ceilings; no raw archive import per case. | Accepted; bounded immutable context and cursor qualification. |
| IM02 | Compose one minimum host/fresh run scope, cursor-safe virtual-time driver and existing in-process interfaces; depends on IM01. Start coarse timing/allocation measurement with the first runnable case. | Fresh state; all strategy inputs in memory; normal event/timer order and exit path; no look-ahead, real-time pacing or stale callbacks; measured costs within the ceiling. | Accepted; actual C# policies, normal projection and measured in-memory wave. |
| IM03 | Implement one small indexed fault script/dispatcher for the C# foundation and separate execution/test outcomes; depends on IM02. Complete it before first profit execution. | NoFault parity with no per-record allocation/logging; actual fault-fired evidence; known/unexpected errors retained. Advanced financial faults are not prerequisites. | Accepted; passive fault foundation and genuine five-operator boundary checks. |
| IM04 | Morning Bull profit first; isolated financial execution authorized. | Same C# workflow/risk/single actor/emulator; actual open/protection/close, independent economics, flat durable state, all five records per snapshot, whole case ≤120s. | **Accepted:** fresh V7/minimal13-row fixture,112.2135684s; gross1250/fees2/net1248/cash101248; normal reconciliation, retirement, joining and infrastructure stop. Original retained lifecycle remains failed; separate recovery completed. |
| IM05 | Morning Bull loss after IM04; prepared inputs reused with fresh trading state. | Actual normal stop/close, independent loss/costs, flat durable financial state and whole case ≤120s. | **Accepted:** same V7 and lossV2 inputs,88.3628133s; entry6002.25→initial10-point trailing stop5992.25; gross−500/fees2/net−502/cash99498; normal reconciliation, retirement, joining and infrastructure stop. |
| IM06 | Morning Bull explained No Trade after IM05. | Intended business reason, complete linked five-operator decisions, no order/fill/exposure routes, unchanged account by capability absence; whole process ≤120s. | **Accepted:** V7-aligned package, prepared complete no-wave input, fresh run,2.4164052s including pin checks/startup/output writes/exit;4snapshots/20decisions, RD.WAVE_NOT_YET_OBSERVED and explained downstream blocks. Financial ports uninstalled; no DB durability claim. |
| IM07 | Execute the small authorized edge/known/unknown-fault catalogue on the same runner; depends on the three baselines. | Deterministic actual fault firing, correct visible outcome/verdict, no duplicate submission, no error masked as NoTrade, preserved financial uncertainty. Unsupported financial fault scopes remain explicitly unqualified. | **Accepted:**16/16 cases,10.5771917s whole campaign,max recorded case2.5010848s;16fresh run IDs,14matched scripted faults plus malformed-load rejection;60snapshots/300decisions/600hash links. NoFault reaches pure risk approval; duplicate produces one test handoff. Actual financial adapters absent; post-financial faults remain unqualified. |
| IM08 | Repeat profit with shared immutable context and fresh state; consolidate the measurements already collected since IM02 and freeze the Rust handoff. | Same oracle; no copied history/state leak/unbounded growth; actual warm-repeat runtime, allocations and lowered working budget recorded within the hard ceiling; portable contracts and limits retained. | **Accepted:** V8 fresh financial repeat110.8950022s; same oracle, two filledorders/flatcash101248, durable financial and252source/projected events/36finalizations verified, all private services stopped. Pure same-context fresh-state repeats qualify79,568,896B strategy/replay increment and2.2963s warm observation. Financialhost measured separately per user amendment. Rust reference freeze includes65files/61curated source copies. |

These nine milestones are an execution sequence, not nine new production subsystems or replacements for the historical SP package ledger. Do not add another harness certification framework. Reuse compatible existing evidence; run focused tests only where changed behavior or missing evidence requires them.

### I. Evidence and Rust handoff

For each case retain one small result bundle: case/context/policy identifiers and hashes; input source classification and event ordering; requested/reached/fired fault information; immutable snapshots and five linked operator outcomes/explanations; actual submission/fill/close references if authorized; expected versus observed values; final account/position/durable state; elapsed stage times and memory; and original error/timeout/recovery status.

The Rust handoff must define implementation-neutral fixture, snapshot, fault-point and normalized result schemas, numeric/tick/rounding contracts, a logical event-order contract and tolerance rules justified by the existing policy. Preserve the C# source/package and expected-oracle versions. Rust must run the same three baseline cases and focused fault scripts before its broader failure campaigns. A Rust panic/error need not copy a C# exception name, but must preserve the expected failure category, stage, observable side effects and financial outcome.

Completing this first C# deliverable means all three authorized prepared cases and the scoped fault foundation/catalogue pass, the repeat/time/memory gate passes, and unsupported cases are listed honestly. It does not claim all four strategies, all market feeds, full research-corpus parity, every unknown failure, production recovery or rollout are newly qualified.

### J. Disposition of previous SP16/performance work

| Existing work | Disposition under revision 2.1 |
|---|---|
| Accepted DR1/SB1/V33 and SP00–SP15 scope | Preserve unchanged; reuse only compatible, explicitly scoped fixtures/code/evidence. Earlier acceptance remains 16/20. |
| Full archive → native/C# feed → snapshot SP16 case | Deferred as a separate integration workload. It is not a prerequisite for the minimal in-memory Morning Bull cases and is not marked passed. |
| Archive scanning, broad host startup, native build optimization and control-store/fence optimization experiments | Pause and preserve their exact candidate/artifact state. Do not finish or select them merely to satisfy the new first-case path. Reuse a qualified component only if IM00 identifies it as necessary. |
| Per-market-row raw database/readback qualification | Not part of the default minimal case. Preserve earlier evidence; retain any actual financial/component-contract requirement. Do not silently remove a required guard from a reused component. |
| SP17 UI/query and Harness Case Editor | Later TODO. The first runner needs clear case/fault/result output, not a new editor or UI subsystem. |
| SP18 performance | First qualify this profile's ≤120s prepared cases and bounded memory. Broader live-feed/storage throughput remains separately unaccepted. |
| SP19 and Rust production migration/recovery | Later scoped compatibility/resilience/rollout qualification. The portable C# case/fault/result bundle is the immediate handoff. |

No partial SP16 attempt, optimized build, component benchmark or old happy lifecycle may be relabelled as completion of the new profile. Current Development and financial stops stay in force. This revision changes documentation only.

---

## Historical baseline work packages and qualification record — reference only

The sections below preserve earlier anchors and acceptance history. Their immediate execution ordering and broad prerequisites are superseded by revision 2.1 above. They do not authorize further full-feed optimization, code changes or execution. Historical failures and qualification limits remain valid evidence; do not rewrite them as successes.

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

## 2. Simplified delivery order — basic Morning Bull profit first

### 2.0 Deliverable and working foundation

Deliver one small, reproducible, snapshot-driven Morning Bull profitable lifecycle using the **same existing C# workflow, risk decisions/sizing, single-actor submission, emulator matching, protection and closing logic**. Make only the narrow harness wiring/data adaptations needed to exercise that path. Do not implement a second strategy, risk manager, order submitter, matcher or exit algorithm.

The four-strategy research route already works within §49's declared scope: all 499 component sessions, the 428 comparable legacy trades, separately reported excluded days and one owned research example. Retain its reproducible commands, prepared data and explicit modeled execution assumptions. Research can continue independently of financial bootstrap. Modeled research execution is never presented as emulator fills or broker/ledger durability.

The first new integration goal is one actual Morning Bull profit open/close. It is not a production deployment, complete application startup, eight-case certification or failure-recovery exercise. There is no new implementation or execution authorization in this documentation revision.

### 2.1 Minimum execution path

`Prepared case data → immutable snapshot(s) → existing shared C# workflow/group resolution → existing risk and single-actor submission → existing emulator/protection/close → basic result report`

- Feed prepared strategy-specific snapshots directly to the existing shared entry route. Preserve four-target/five-operator evaluation, explanations and sole-winner selection; only Morning Bull may submit in the first case.
- For source-driven research, keep the approved serialized ITI plus price-milestone route and independent exit observations. Snapshot injection is an explicit historical test input, not replay of missed live strategy signals.
- Reuse immutable history/indicator/calibration inputs when needed to produce snapshots. Do not rebuild six months of history, import 133 sessions or republish a full deployment on every attempt merely to reconstruct configuration already available as case input.
- Supply only the small genuine execution/protection tape and clock/source behavior required by the existing execution owner. A fixed 1,406-frame native prefix is not a default requirement. If an exercised owner requires native initialization or acknowledgements, identify the exact requirement and smallest supported preparation; never invent an acknowledgement or protection receipt.
- Prefer one runner/process with a logical clock and supplied inputs. Use existing private PostgreSQL/NATS/storage only where an exercised component actually requires them. Do not construct replacement controller/worker/SDK infrastructure to qualify a basic case.

### 2.2 What financial preparation actually needs

| Required input/owner | Minimum responsibility |
| --- | --- |
| Contract and execution data | Explicit historical contract, session/timezone, tick size/value, quotes, costs and genuine entry/exit inputs. No live front-contract discovery or feed startup unless the consumed code requires it. |
| Account/portfolio/fund/configuration | A small isolated funded case with the configuration, references and published versions actually read by the existing risk/submission code. Load prepared inputs through supported normal import/setup interfaces. Do not simulate the whole administrative startup sequence by default. |
| Current financial authority | Fresh actual account/position/capacity/authority state produced by existing owners. Keep their identity, margin, reservation and submission checks. An old retired grant or authored Ready flag cannot authorize a new trade. |
| Execution and close | Existing single actor, emulator, required protection/monitor owner and normal exit mechanism. The harness supplies observations; those components generate orders, fills and close decisions. |
| Financial recording | Existing event/journal/order/fill recording required by those components. Inspect their normal records; no replacement financial ledger or new recovery protocol. |

Do not remove or weaken a real risk rule to make a case pass. Do not force an opening/closing fill, expected PnL or successful validation. Missing required data is a case/setup issue with a concrete explanation.

If a normal component cannot consume prepared configuration without unrelated full-host startup, record **one specific compatibility seam**: caller, required data/effect, existing interface and smallest harness adapter. Prefer reuse or a narrow infrastructure binding. A production strategy/risk/submission/emulator behavior change is outside this basic scope and must be raised explicitly. Do not keep adding unrelated normal application actors simply to make the whole host available.

### 2.3 Implementation milestones (B0–B5)

These milestones refine existing SP packages; they are not six additional work packages or new acceptance credits.

| Milestone | Work | Concrete completion condition |
| --- | --- | --- |
| B0 — Select the concrete basic path and inputs | Inventory existing working research code and financial components. Mark current additions Reuse, Simplify or Defer. Complete the small composition record in §2.3.1 with exact existing runner, entry methods, owners and data bindings. Preserve DR1/SB1 and all old attempts. | One selected execution path, prepared-data handoff and minimum dependency list; no unresolved mandatory service or default return to full bootstrap. Resolve this boundary before B2 actor/service expansion. A broad bootstrap failure is not automatically a basic-run dependency. |
| B1 — Reuse the shared C# decision route | Supply prepared immutable snapshots to the existing entry/operators/resolver. Keep the independent expected result outside runtime inputs. Reuse accepted research/decision evidence; check only affected wiring/data mappings. | Correct Morning Bull selection and normal order intent, with all target/operator explanations; no technical stop relabeled as a happy No Trade. No emulator effect claimed yet. |
| B2 — Connect minimum financial setup | Use the existing account/fund/authority, risk, single actor, emulator and protection components. Supply the actual configuration/reference data they require from explicit reusable case inputs. Adapt only harness boundaries. | An executable basic composition with fresh mutable trading state and genuine normal authority. Each dependency has an exercised reason; no default full-host qualification gate. |
| B3 — Ready for one lifecycle | Record the consumed code/config/data/costs, minimal isolation and normal financial prerequisites, ordered §2.4.1 fixture and §2.6.1 error/wait behavior. Reuse compatible checks; check only actual changed boundaries when implementation/testing is later authorized. | One reviewable command, selected runner, input/event-order table, fixed attempt wait limit and basic assertions. B3 is a scoped basic-run readiness claim, not whole SP11c/SP12b/Q14 acceptance; the lifecycle stop remains in force. |
| B4 — First Morning Bull profit | Only after explicit release of the lifecycle-test stop, run one opening and closing position through the unchanged C# workflow/risk/submission/emulator path. | Observe the actual order/fill/position/close chain and pass §2.4. Diagnose a failed attempt before repeating expensive preparation. No loss or recovery suite is required to obtain this first result. |
| B5 — Expand the basic runner | After B4 passes, use the same runner and interfaces for Morning Bear profit, Afternoon Bull Fade profit, then Afternoon Bear Extension profit. Fresh state; reused preparation; strategy-specific inputs and independent expected outcomes. | Four basic profitable full lifecycles, each with actual output evidence. Loss cases and broader repeat/recovery/overlap qualification follow as separate work. All-four research remains usable throughout. |

### 2.3.1 B0 completion record — one concrete path, not a new framework

Before adding B2 actors, services or bootstrap machinery, record the following in one small table. Name actual existing file/type/method or normal interface and consumed version; “same code” or “reuse the harness” alone is not a completed selection. The plan does not preselect the failed full-bootstrap runner as the basic runner.

| Boundary | B0 must identify |
| --- | --- |
| Runner and case command | The existing research/basic runner to reuse or minimally extend, its executable entry and planned command; which old full-host launch path is not consumed. No second runner/controller framework. |
| Shared strategy entry | The exact immutable-snapshot entry, four-target/five-operator workflow and resolver used by the working C# research path. |
| Risk and financial handoff | The existing risk/sizing and single-actor submission entry, the actual account/capacity/authority inputs it reads, and its real result/receipt. No authored approval or replacement risk path. |
| Emulator and close | Existing broker/emulator matching/fill callbacks, position/protection/monitor owner and normal exit/closing submission entry. |
| Prepared-data seam | Existing snapshot/configuration/import/setup ports, reusable artifacts and any smallest harness-only adapter. Separate reusable configuration from fresh run/account/grant identities. |
| Required infrastructure | Only the actual transport/store/native/clock services those calls require, with an exercised reason; mark the rest Defer. |

Use existing compatible evidence and direct source/interface tracing first. Where a binding is genuinely unproven, choose one focused construction or supplied-input check when later authorized; do not build a parallel DI/probe framework. If the selected ports cannot accept prepared inputs, expose that exact seam before growing actor registrations or metadata publication. An unsupported existing contract is not permission to fabricate a successful financial response.

This record is a B0 deliverable, not a claim that all names/bindings are already selected or working. The basic case remains a separately qualified subset of the existing financial path; it does not introduce a production profile or relax existing financial effect permissions.

### 2.4 Basic first-case inputs and assertions

Declare contract/calendar/session/timezone, trigger identity/time/horizon, snapshot facts/missing values/configuration, entry and exit observations, order type/side/quantity, clock/source assumptions, margin, starting cash, commissions and slippage. Distinguish immutable scenario data from fresh actual financial state; take a new immutable snapshot for each trigger/update and never mutate it during evaluation.

Keep the original independent Morning Bull profit oracle unchanged. The explicit one-contract scenario is entry 6002.25 and exit 6010.25 at $50/point: $400 gross less $2 fees gives $398 net, subject to the declared zero-slippage execution assumptions. The preserved original $50,000-capital fixture is below its declared $51,001 minimum funding. Use its separately versioned $100,000 funding supplement for this case, giving expected final cash $100,398. Do not fit inputs or change expectations from observed output. The January 3 research-model profit of $345.50 is a different case/model.

Basic acceptance requires:

1. The same C# workflow evaluates the supplied data and explains all four targets/five operator outcomes. The intended Morning Bull setup is selected; no invalid configuration stop counts as success.
2. Existing risk and submission code actually accepts the one intended opening order through the single actor. A green decision without an order receipt is insufficient.
3. The emulator produces the actual opening fill and one open position under normal matching/cost rules.
4. A genuine later observation triggers the normal protection/exit path and closing submission/fill. Entry eligibility does not block existing position protection or closing.
5. Expected quantity, direction, entry/exit prices, fees and net PnL match observed outputs; final position is flat with no extra orders or unresolved financial work. Existing normal order/fill/journal/cash records agree with the result.
6. Record failures and the owned runtime's stop outcome. Do not delete or reset unresolved financial state to obtain a clean report. An explained No Trade belongs to a diagnostic/negative case, not this profitable lifecycle.

Existing financial checks and required persistence stay enabled. Full database archives, restart/reload certification, failure injection, percentile benchmarks and exhaustive negative matrices are **not** additional basic-result prerequisites. Do not claim those guarantees from a happy case.

### 2.4.1 Reuse the existing fixture with explicit event ordering

Start from the preserved candidate fixture `.artifacts/sp12/lifecycle-fixtures/morning-bull-profit-v4/` and its independent expectation/funding supplement; reuse the existing F1 input-contract inventory at `.artifacts/sp15-financial-readiness-v1/morning-bull-contract/contract.json`. These are input/evidence references, not proof that the simplified composition works. Reference or version a reduced input descriptor if necessary; do not overwrite the original fixture, rebuild its schema framework or fit data to an observed output.

B0 records the actual timestamp/source identity and existing consumer for each row below. Logical time advances in the declared order; wall-clock delays are not a substitute for completion evidence.

| Order | Supplied input or observed boundary | Required ordinary behavior |
| --- | --- | --- |
| 0 — Fresh initial state | $100,000 initial cash; no open position, pending order or unsettled prior financial work. Load declared reusable market/configuration facts and initialize fresh authority through existing owners. | Verify the small initial-state tuple once through those owners. Do not reuse a prior retired grant or reset unresolved exposure. |
| 1 — Entry evaluation | Declared eligible Morning Bull trigger and immutable four-target snapshot batch. | The existing C# workflow/risk decides and submits the intended one-contract order through the single actor. Its actual result is observed, not injected. |
| 2 — Opening execution | Genuine quotes/observations needed by normal emulator matching and the resulting normal fill/position callbacks. | Confirm the opening fill, actual position and required protection/monitor readiness before supplying the later profit-exit observations. Do not mark the position/protection ready in the harness. |
| 3 — Profit-exit observations | The fixture's genuine later price/extension observations and required logical clock/timer advances. | Feed execution quotes to the existing emulator/protection path. Only actual ITI or declared strategy price milestones invoke entry evaluation; do not route every quote through the entry workflow. Exit handling stays independent of entry eligibility. |
| 4 — Closing completion | Existing exit/closing submission, emulator fill and ordinary financial completion callbacks. | Observe the close, flat account, expected fees/cash/PnL and existing financial records; no forced fill or scripted close result. |

For every new workflow trigger/update, capture a new immutable snapshot from the declared input cut and available actual state; never mutate or reuse the entry snapshot as if it contained the post-fill position. Ordinary fill/account callbacks remain the source of current financial state used by existing risk/submission owners.

Name the exact normal exit mechanism and minimum execution/protection tape. If native detector initialization, source acknowledgements or warmup are indispensable, state their required data/state and smallest supported preparation, plus what is reusable across fresh runs. Neither zero native preparation nor the old 1,406-frame prefix is assumed. A missing supported initialization seam is an explicit B0/B2 issue, not permission to invent native state or restart the whole market host.

### 2.5 Deferred work and retained evidence

After the four basic profit cases, schedule loss cases, fresh-state repeats/history-reuse proof, duplicate/overlap/cancellation/interruption/reload tests and fuller durability qualification. Broader source/feed/rollover integration, production actor/SDK/access certification, full package promotion/rollback, UI/ES/VX/Market Outlook parity, the optional Harness Case Editor and performance/storage certification remain later tasks. Keep existing implementations/evidence; defer qualification or simplify composition rather than deleting useful work.

New broker/exit outage resilience remains a separate portfolio-risk-manager design. Rust strategy migration and ML calibration research remain future work. Neither is needed for the basic C# backtest.

SP11/SP12 retain their later full-reference/freeze/qualification requirements. B3 records only the minimal consumed runtime and prerequisites for this basic claim; it does not require blanket whole-package acceptance. SP13 IDs are unchanged: profit-first expansion uses SP13.1 → SP13.3 → SP13.5 → SP13.7; loss/repeat/regression claims require separate qualification. Section 64 records the accepted candidate scope. Current package acceptance is 16/20 (80%).

### 2.6 Short feedback loop and reporting

Find the earliest failing call/result from preserved evidence first. Reproduce it with a focused test at the existing interface before another integrated run. Do not rerun an eight-minute prefix just to discover the next configuration error. Reuse prepared data and compatible results; a failed readiness/bootstrap package is retained evidence, not a prerequisite to reuse wholesale.

The basic report contains inputs/versions, snapshots/operator explanations, real submissions/fills, position changes, existing financial record links, expected/observed economics, final state, stage durations and known limits. Record elapsed preparation separately from strategy and execution time; there is no latency guarantee from one run or from assertion counts. Add broader observability/qualification only in response to a concrete defect or later claim.

### 2.6.1 Simple original-error and bounded-wait contract

Use the existing API results, exceptions, owner status and available projector/command diagnostics. An explicit error or terminal rejection ends the affected basic attempt promptly with the original operation, stage and reason. Do not continue polling a success-only condition after an observed failure, relabel a configuration failure as No Trade, or report only the eventual generic timeout when an earlier recorded error is available.

For an asynchronous step with no immediate result, record its actual completion condition, available failure source and last observed state. A fixed attempt deadline/wait ceiling is selected in the B3 case configuration before execution. All unavoidable waits use the remaining allowance and applicable existing API limits; stage changes, retries or status messages cannot reset or extend it. On expiry, report the blocked operation and last real completion/state, distinguishing a known original error from an unexplained timeout. Do not choose or claim an unmeasured production latency target here.

Use the runner's existing cancellation/timeout facility; do not add a new controller, watchdog hierarchy, OS-process certification suite or failure-reporting framework for this milestone. Preserve existing financial stop/retention behavior. An uncertain order/fill remains unresolved under its existing owner; never resubmit, reset or force-close it merely to obtain a passing attempt. Any necessary transient behavior remains the existing owner's behavior, not a new harness retry protocol.

Do not launch another expensive integrated attempt until the known blocker has been inspected and its specific fix checked at the smallest relevant interface when later authorized. A documentation review, readiness label or timeout adjustment is not that fix.

### 2.7 Current stop and authorization

This revision is documentation only: no application/harness code changes, builds, test runs, new startup attempts, Development or lifecycle execution. Preserve DR1/SB1 and all research/financial attempt evidence. Before B4, present the minimal B3 command/data/assertions and obtain explicit release of the lifecycle-test stop. No production rollout, commit or push follows any basic-case result.

## 3. Work-package execution contract

Revision 1.9 §2 governs the basic milestone. The complete package-acceptance deliverables below remain for whole-package claims; they must not recreate a production qualification gate before B4. Record the smaller actual consumed scope and its limitations.

Each package shall maintain: exact requirement IDs and scope; source/configuration/package manifest; named owner; hard dependencies; artifact paths/hashes; focused checks and expected outcomes; actual results; open blockers; reused evidence/invalidation rules; resource/cleanup outcome; and acceptance status. A check described here is future work, not a test already run.

Package acceptance requires reviewable artifacts plus relevant passing gate slices. Missing inputs/unsupported existing contracts are explicit blockers attached to affected claims. Inventory completion can be accepted with an honest missing-data register; it cannot confer the missing runtime/parity qualification. A passing component is not automatically a passing complete application.

## 4. Work packages

The SP00–SP19 inventory is retained. Use the clarified basic B0–B5 delivery order in §2 first; broader exit criteria describe later full package acceptance unless they are exercised prerequisites of the basic path. No accepted status is reset or advanced by this revision.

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

**Later full-package qualification:** The SP11a–c exit criteria below apply to their complete package claims. They are not blanket prerequisites for the separately scoped B3/B4 basic case. B0/B3 identify its actual consumed versions and necessary normal financial bindings; they do not claim full SP11 acceptance.

**Requirements:** APP-04/05, RUN, NUM, WIRE, ACC-02/04. **Gates:** Q11 and relevant Q01/Q16.

**SP11a — BootstrapPackageReady, before SP10:** After the implemented runtime components and SP09b focused safety checks, build the complete required bootstrap package into private versioned output. Inventory actual controller/launcher/worker/native dependencies where used, runtime/ABI/schema/encoding versions, exact SDK/fork, configuration and discovery paths. Capture source-to-package hashes, effect/clock/capability bindings and enforcement receipts. Qualify supported controller/worker/control-state combinations and rejection of mixed/unknown versions without starting a full strategy run. Earlier focused component fixtures may have their own labeled manifests; they are not integrated acceptance.

**SP11b — SharedReferenceQualified, after SP10:** On the bootstrap candidate, capture effective dependency/effect/clock bindings and shared operator/evaluator/policy hashes for Development and accepted snapshot profiles. Prove infrastructure differences are explicit and economic behavior is shared; audit providers/caches/history/parameter access including missing-field fallback. Verify the Development composition root supports the same snapshot entry in an isolated nonexecuting qualification host. Bind SP10 evidence to the package actually consumed; changed artifacts require the §6 invalidation path.

**SP11c — LifecyclePackageFrozen, after SP12a:** Package all exercised financial, broker/emulator, monitoring, oracle/verifier, controller/worker and required runtime assets after adapter implementation. Create a new immutable lifecycle manifest identifying the complete transitive consumed-artifact/configuration/SDK/schema/clock/effect closure, source/configuration/preparation recipes, case/oracle catalog and supported resource profiles. Record additions/differences from SP11b and requalify affected component/decision/enforcement checks before accepting the freeze. Only immutable input-derived resource substitutions declared in the recipe may vary per run. No late build/copy may alter that manifest's files in place. For the later full qualification claim, SP12b rechecks actual runtime readiness on this exact frozen manifest. This full SP11c/SP12b promotion is not a prerequisite for the basic B3/B4 result associated with SP13.1; the basic result remains explicitly scoped and is not automatically promoted to full acceptance.

**Deliverables/exit:** Separately identified bootstrap, qualified shared and frozen lifecycle manifests, reproducible compatibility/contract/evaluator evidence, exact allowed binding differences and new candidate reference identity. Runtime preparation and the eight-case matrix require their appropriate stage, not blanket completion of all SP11 stages. This is not current Development rollout: the current environment and DR1 remain unchanged. Full source/financial/UI rollout dependencies remain for SP19. No accepted DR1 manifest is rewritten.

### SP12 — Qualify actual financial lifecycle adapters and independent oracle

**Later full-package qualification:** The following complete adapter/freeze/readiness criteria do not reinstate a full-bootstrap gate before basic B4. The basic path still enforces the actual financial owners, authority, risk, execution/protection and recording contracts it consumes, with its independent oracle and scope recorded at B3. Full SP12 acceptance remains pending.

**Requirements:** FIN, REC, LIF-01–03, CLK, APP/EFF lifecycle permissions. **Gates:** Financial Q08/Q09/Q10/Q13/Q15; Q14 prerequisites.

**SP12a — FinancialAdaptersReady:** After SP11b, implement the following actual adapters/oracle and focused component checks. For full-package qualification, a component runtime probe has its own owned manifest and applicable SP09 enforcement. Basic B0–B3 checks use §6 proportional consumed-version evidence and existing enforcement; they do not require building a new manifest hierarchy. Neither kind of check implicitly releases the first lifecycle stop. Emit the exact artifact inventory consumed by SP11c. Trade-dependent acceptance that requires an actual lifecycle remains explicitly Pending, assigned to SP13.1/SP13r.

Use the existing real isolated single actor/emulator/ledger owners. Qualify current authority, contract/side/quantity/funding/capabilities, broker inputs, actual fills, fill-bound position/protection, later observation/native-extension adapters and shared monitoring/close path. Pin each scenario's source/execution/cost assumptions and actual baseline financial state. Add independent expected order counts, tick prices, fee/cash/journal arithmetic, final flat position and receipt/revision linkage before accepting outcomes.

Use existing supported financial reload/rehydration verification without replaying strategy or resubmitting. Missing reload support limits durability qualification and is a blocker for a full durability claim, not permission to invent a recovery protocol. Ensure fee/slippage treatment is not doubled and authority references agree with actual owners.

**SP12b — LifecycleReady (later full qualification, distinct from basic B3 readiness):** After SP11c freezes the implemented adapters, verify actual resolved package paths/hashes, financial schema/route/isolation, effect/clock mapping, authority/catalog/policy compatibility, enforcing-owner limits and independent oracle on that exact package. Close pre-trade readiness checks; label trade-dependent assertions Pending for SP13.1/SP13r. A prior component package or pre-freeze readiness run cannot substitute. This check neither creates a happy result nor requires replaying a prior trade.

**Deliverables/exit:** Clock/adapter and real capability evidence, reviewed independent financial oracle, owned fresh-state recipe, lifecycle readiness report and supported durability check inventory. No authored expected row/exit reason/closing fill may be written as application truth. No current/live account is authorized.

### SP13 — Basic profit cases first, then the full profit/loss matrix

**Requirements:** LIF, FIN, target rules, ACC. **Full qualification:** Q14 and the applicable later ApplicationLifecycle gates. **Initial milestone:** §2 B3/B4, not blanket SP11/SP12/SP13 acceptance.

Keep the original case identifiers but change delivery order. First prove Morning Bull profit through the basic same-C# risk/submission/emulator path. Once its complete basic lifecycle passes, expand to the other three profitable cases before requiring the loss/recovery matrix. Existing normal financial checks and recording remain active in every case.

| Delivery order | Case ID | Scope |
| --- | --- | --- |
| 1 | SP13.1 | Morning Bull profit — first actual open/close and basic accounting proof |
| 2 | SP13.3 | Morning Bear profit — same runner, original ATR/H2 and genuine downward-extension behavior |
| 3 | SP13.5 | Afternoon Bull Fade profit — normal up-wave/Short binding and midpoint exit |
| 4 | SP13.7 | Afternoon Bear Extension profit — actual-fill target and original time window |
| Later | SP13.2, SP13.4, SP13.6, SP13.8 | Respective authentic loss cases, with normal adverse/protection behavior and net costs |
| Later separate checkpoint | SP13r | Fresh-state repeats, reuse, duplicate prevention, supported financial reload, overlap, cancellation and interrupted-run handling; no strategy replay |

Each basic profit case retains its independent input/expected result, four-target/five-operator explanations and actual single-actor order/fill/position/exit/close/fees/cash records. NoTrade is not a profitable lifecycle. Use fresh mutable state and reusable prepared inputs. A pass covers only its exercised code/data/economics and ordinary completion, not failure recovery or production readiness.

Full SP13 acceptance remains later: eight compatible financial outcomes, required repeats, both-morning/both-afternoon overlap, supported durability/reload and applicable pressure-history/fallback/negative coverage. Preserve existing results and requalify affected cases after consumed-code or input changes. These later obligations are not mandatory gates between the initial four basic profit cases. Do not resume a completed strategy attempt to manufacture a regression; do not add a new broker retry or outage-safe exit protocol here.

**Deliverables/exit:** Initially one clear Morning Bull profit result, then four basic profit reports. Whole-package completion additionally needs the later loss/regression matrix; no production rollout is implied.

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

This is the later full-qualification ownership map, not a blanket B3/B4 prerequisite list. Revision 1.9 §2 defines the smaller basic claim. Retain every deferred gate as pending; continue enforcing the real checks in the components actually used.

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

## 6. Proportionate artifacts, testing and change control

### 6.1 Basic-run evidence

Identify the consumed code/binaries, prepared data, configuration, execution assumptions and independent oracle once per relevant change. Preserve prior immutable packages and results; do not overwrite them. Record the actual case inputs, decision/order/fill/close chain, existing financial records, final state and failure/stop outcome. Keep secrets out of evidence.

A basic run does not require a new whole-application manifest hierarchy, full database dump, every inherited SDK/access test or a separate no-trade full-bootstrap attempt. Reuse an existing facility when actually needed; do not bypass its enforced checks. A change to strategy/risk/submission/emulator semantics is not a routine harness simplification.

### 6.2 Focused checks and reruns

| Change or milestone | Basic scope | Later scope |
| --- | --- | --- |
| Snapshot/data mapping | Affected actual C# input/operator/group result; missing inputs remain explicit | Wider encoding/source/negative matrices |
| Financial harness binding | Actual required API/owner/data/costs; focused reproduction of the concrete blocker; existing authority/capacity checks stay active | Exhaustive access/SDK/ownership certification |
| First lifecycle | B3 readiness and explicit stop release, then one B4 Morning Bull open/close with §2.4 checks | Repeat/recovery/overlap/failure-injection suites |
| Other strategy profit input | Same runner; affected setup and independent economics; fresh state/reused preparation | Loss cases, full pressure/fallback and final same-runtime matrix |
| Failure | Inspect earliest actual error and preserved state, reproduce at the smallest interface, then rerun the affected case after the fix | Broad reruns only when a later claim or shared change requires them |
| Documentation only | Check archives, links, revision and scope consistency | No build, startup or test launch |

Use evidence-based invalidation. Changed consumed code or data invalidates affected claims; unrelated evidence remains reusable with its scope recorded. Do not merge incompatible cases into a final matrix. Do not repeat the complete corpus, market startup or long prefix for every harness edit.

### 6.3 Later package and release acceptance

The full SP11–SP19 claim still needs appropriate immutable runtime/configuration/SDK/schema/effect/clock closure, compatibility and financial/source/UI/recovery evidence. Record deferred gates rather than marking them passed or not applicable to evade a full requirement. Production deployment, recovery guarantees and latency percentiles require their own evidence and authorization.

Verify DR1/SB1 against their existing frozen source/package/configuration records when accepting the relevant package/final scope; never rewrite those baselines. No prior verdict is changed by this plan revision. Keep best-effort realtime evaluation, immutable snapshots and no strategy replay.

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

## 8. Historical revision 1.1 review-gap closure — not basic-run entry gates

This table retains the earlier full-qualification obligations. Revisions 1.8–1.9 supersede its original delivery barriers for the basic milestone: SP13r does not block the initial four profit cases, and whole SP11c/SP12b promotion is not required before basic B4. It remains pending evidence for later full-package/final-matrix acceptance.

| Reviewed gap | Explicit plan disposition | Required future evidence |
|---|---|---|
| Bootstrap packaging was after integration | SP11a precedes SP10; SP11b follows actual integrated evidence | Exact owned controller/launcher/worker package paths/hashes, ABI/schema/control compatibility and enforcing-owner receipts |
| W05/W10a supervision and SDK/NATS work were insufficiently carried forward | SP00 crosswalk; SP09a enforcement/SDK disposition before SP09b and bootstrap runtime | Actual bounded limit checks, enforcing-owner/resource matrix and pinned fork/fixture evidence or demonstrated unused path |
| No post-first-trade regression barrier | Later SP13r/final-matrix obligation; does not block B5 profit-first expansion under revision 1.9 | Separate same-runtime cancellation/interruption/reset/reuse/existing-financial-durability results, no strategy resume or new resilience promises |
| Financial additions/final matrix package were not explicitly frozen | Later full SP12a → SP11c → SP12b → SP13 acceptance; basic B3/B4 uses §2/§6 consumed-scope evidence | Final lifecycle manifest, exact readiness/first-profit/regression/matrix identities and append-only invalidation/rerun ledger |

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

## 50. Revision 1.8 — simplified basic-run scope adopted

This is a documentation checkpoint, not a new runtime acceptance. The user reprioritized a basic working backtest with minimal changes to the existing C# workflow, risk, submission and emulator. Section 2 now controls delivery: prepared snapshots/data, minimum genuine financial setup, one Morning Bull profit, then the other three basic profits; broader loss/recovery/production verification follows. Section 6 and SP13 are aligned with that sequence.

The accepted research scope and its numerical/coverage limitations in §49 remain unchanged. Financial lifecycle readiness and the first actual open/close are still unqualified. Existing large financial startup attempts remain preserved diagnostic evidence; their full actor, import, source-prefix and package-certification machinery is not automatically the dependency set of the simplified runner. The exact remaining catalog/deployment stall must be diagnosed from its original records, not hidden by a longer timeout or labeled as a strategy No Trade. Reuse a fix only if the minimal path actually consumes it.

DR1/SB1, original oracles and all candidate evidence remain preserved. This revision changed Markdown documents only and started no build, test, Development or lifecycle. Package status remains **13/20, 65%**; the B0–B5 milestones add no completion credits.

## 51. Revision 1.9 — four basic-scope review clarifications

All four revision 1.8 findings are addressed in the active plan:

| Finding | Clarification |
| --- | --- |
| Older full-package/regression gates could restore heavy startup | SP11/SP12 and §8 now label their complete gates as later qualification, distinct from basic B3/B4 and profit-first B5. |
| Minimum runner and handoff remained too abstract | §2.3.1 requires one concrete existing runner/interface/data-binding record before B2 infrastructure expansion, without another framework. |
| Happy-case execution/exit ordering was underspecified | §2.4.1 reuses the existing fixture, fixes fresh initial state and actual fill/protection/exit/close ordering, and requires the smallest supported native/clock preparation. |
| Errors could be hidden by polling until timeout | §2.6.1 requires prompt original-error reporting and fixed bounded waits using existing facilities, with no new retry/supervision system. |

Morning Bull profit remains first through the existing C# workflow, risk, single actor and emulator. Only after its basic result passes does the runner expand to the other three profits; broader loss/recovery/UI/production verification follows. There is no new work package, execution authorization, acceptance credit or runtime result. DR1/SB1 and all prior evidence remain preserved; development and lifecycle tests remain stopped. This revision changes Markdown documentation only, with no code change, build, startup or test run. Overall acceptance stays **13/20, 65%**.

## 52. B0–B1 implemented — supplied Morning Bull snapshots through the existing C# workflow

The subsequent user instruction authorized B0–B1 implementation and focused decision-only checks, while retaining the Development and financial lifecycle stops. **B0 and B1 are complete for this basic scope.** This does not accept another whole SP package: overall acceptance remains **13/20, 65%**.

The selected existing `ResearchRetainedCompositionProbe` has an explicit pinned prepared-case mode. It calls `HistoricalResearchWorkflowRunner.EvaluateAsync` → `HistoricalSnapshotWorkflowEvaluator.EvaluateGroupAsync` → the unchanged `EsDailySnapshotWorkflow`. The concrete composition record names normal risk, single-actor, emulator matching, protection and closing ports, their minimum data and the genuine existing financial-session prerequisites. B1 needs no database, NATS, native replay or full application host. B2 must bind the required normal financial stores/authority/bootstrap/transport/clock rather than bypassing them.

One actual prepared group produced four immutable snapshots, twenty explained operator results and exactly one Morning Bull long-one-contract **ES20261218 limit intent at 6002.25**, in **0.6894243 seconds** of evaluation. Regime and Market were Eligible, Selection Selected, Composition Composed and pure Risk RiskApproved. The other three targets have explicit direction/window exclusions and downstream dependency decisions. This is a component measurement, not a production latency guarantee. `TradeSubmitted=false`; no actual opening, closing, profit, cash or durability result is claimed.

Two original failed decision attempts remain preserved. The first exposed stale code-owned market identity; a separately versioned identity supplement binds the selected unchanged calculator/protection code. The second exposed missing `History.Qualified`/`PriorSessions` in the old fixture; a separate explicit SyntheticControlled supplement reuses the existing five-session controlled recipe and stored rosters, adding only those two fields and dependent integrity hashes. Neither supplement is authentic historical-data qualification. Original fixture/source/economic values and independent expectations are preserved. Expected results are outside runtime inputs; no technical failure is relabeled No Trade. Wrong-pin and existing-output boundary checks pass without evaluation or overwriting retained output.

The harness alone was built; the shared strategy/Core/Domain modules were reused. No new controller, financial system, strategy rule or recovery protocol was introduced. Best-effort realtime evaluation, immutable snapshots and no live strategy replay remain unchanged. DR1/SB1 and all prior results are preserved. B0/B1 started no Development or financial lifecycle and no PostgreSQL/NATS/native service; a prior failed V17 pretrade child/native process remains separately retained pending its original owner's safe stop/join, and is not consumed by this path.

Evidence and repeatable decision-only command: [B0–B1 result](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/basic-morning-bull-b0-b1-v1/README.md). The original revision 1.9 plan bytes are retained alongside that result as `implementation-plan-r1.9-before-B0-B1.md` (SHA-256 `c6d3d54489ce4fd485ddaaf80f500e29f8c96cd82e1cc107159fe73cce42b433`). Next is **B2 minimum financial binding**, followed by B3 readiness. The financial lifecycle stop is still in force; B4 requires its explicit release. No commit, push or deployment occurred.

## 53. B2 partial implementation — prepared financial setup and deployment-contract blocker

The subsequent B2 instruction authorized minimum harness wiring and focused checks while retaining the Development and lifecycle stops. Three subagents investigated/implemented/reviewed the financial and execution boundaries. **B2 remains blocked and incomplete**; overall acceptance remains **13/20, 65%**.

The existing harness `FinancialRootFacade` now has `ImportPreparedCaseFinancialSetupAsync`: actual owned frame/startup checks, four genuine Published catalog readbacks, original scoped opening-capital authority and the normal `FinancialCaseSetupOwner.ImportAsync`. Typed parameters are copied through the existing normal codec before asynchronous work. Prepared and historical setup modes exclude each other in both directions. No history receipt, Ready state, grant or financial success is authored. Only three harness files changed; application strategy/risk/single-actor/emulator/protection/recording logic is unchanged.

The changed module built cleanly with zero warnings/errors. Five no-effect entry-guard checks passed; independent source/artifact review passed. These are pure construction/guard evidence, not actual financial initialization. B1 source/runtime pins remain unchanged. No service, financial owner, grant, order, Development or lifecycle was invoked, and DR1/SB1 remain frozen.

The exact remaining compatibility blocker is normal assigned-deployment creation. The existing application deployment actor requires historical guard calculation and history-based activation preparation before producing the genuine persisted deployment and original publication association consumed by `EsDailyPaperOwner.EnsureSnapshotAsync`. Root parameter/assignment import alone is insufficient. Direct session startup would also leave the normal paper owner's private active state unset, invalidating its protection/closing path. Neither fabricated Assigned metadata nor a full-history startup retry completes this basic scope.

The smallest proposed follow-on is an explicit candidate application prepared-deployment input/effect path with genuine persisted publication/deployment receipts. It must preserve normal current financial risk/capacity, real grant/session ownership, native/source monitor protection and financial recording; it supplies no trade eligibility or spending approval. This exceeds §2 B2's **“Adapt only harness boundaries”** limit and needs a reviewed scope decision before implementation. The actual native/source/monitor/quote ports already exist; determining the minimum valid tape prefix is later readiness qualification, not another missing deployment API.

Evidence: [B2 partial result and verification](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/basic-morning-bull-b2-v1/README.md), [concrete blocker/change proposal](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/basic-morning-bull-b2-v1/prepared-deployment-blocker.md). The prior plan bytes are retained as `implementation-plan-before-B2-checkpoint.md` alongside the result (SHA-256 `3963798caf1b5e2fa19b7494155dcbb811a5bcd5e82823924292604f4d582b4b`). B3 was not started, and B4 still requires explicit release of the lifecycle-test stop. All older results/resources are preserved; the prior failed V17 pretrade child/native stop remains pending under its original owner. No commit, push or deployment occurred.

## 54. Authorized candidate prepared-deployment port — B2 implementation complete

The user explicitly approved the candidate application prepared-deployment port and completion of B2 while preserving the existing risk, single actor, emulator and protection checks. This extends §2's harness-only boundary for this specific candidate contract/effect slice. **B2 source wiring and focused component verification are complete; runtime readiness remains for B3.** No whole SP package is newly accepted; overall status remains **13/20, 65%**. The earlier blocked reports remain historical evidence.

An optional owned prepared-configuration origin on the existing deployment request uses the same normal actor, publication/assignment APIs and persisted checkpoint stream. The prepared path is Requested → ChildrenPublished → PortfolioPublished → Assigned, with no GuardCalculated or Activated state and no trade eligibility/financial approval input. An actual owned Backtesting scope is checked before Begin commit and subsequent effects. The held case/data body, run/frame/resource tuple and request values are bound together; hash labels alone are insufficient. The guard parameter references the actual persisted prepared-Begin checkpoint under explicit prepared origin, never a fabricated calibrated event.

The existing financial root now composes genuine deployment → normal book/financial setup and original publication/policy readbacks → normal paper owner/grant/single-actor initialization → installed monitor and real source-journal protection admission. Published configuration projection uses the existing catalog/permission resolvers and pure projection against supplied immutable target bases, without the historical refresh/import path. Strategy, risk, single-actor, emulator matching, protection/exit and financial recording implementations are unchanged. Original errors and one fixed attempt deadline remain visible.

Four candidate modules built with zero warnings/errors. Seventeen application component checks and nine no-effect harness checks passed, followed by independent review. Legacy requests decode and retain their existing operation hashes; the optional wire extension is not claimed byte-identical. These checks prove source wiring/component behavior, not actual financial initialization, persisted deployment, runtime grant/authority, minimum native prefix, fills, exits, PnL or durability.

Evidence, exact selected module paths and B3 handoff: [B2 completion report](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/basic-morning-bull-b2-port-v1/README.md). The plan before this checkpoint is retained alongside it as `implementation-plan-before-B2-port-checkpoint.md` (SHA-256 `44481b734f9ac273f39acc98046c5cf6dcad81e1908ba0f1c2144eb6ee81c445`). DR1/SB1, B1 and every prior attempt remain preserved. Development, services and financial lifecycle execution were not started; the previous failed V17 pretrade child/native retention remains separate. Next is B3's minimum invocation/readiness qualification. B4 still requires explicit release of the lifecycle-test stop. No commit, push or deployment occurred.

## 55. Selected exits and B3 infrastructure qualification checkpoint

The user selected Morning Bull dual extension protection and retained Morning Bear DD1750, then resumed B3 readiness with Development and financial lifecycle tests stopped. [The explicit selection](C:/repos/IFM/Documents/system/ES-Daily-Selected-Exit-Policies-2026-12-21.md) preserves all legacy research and fixture expectations. These are the research/new-engine targets; the compiled candidate monitor still has the legacy exits. Recording selection does not implement or activate a policy.

Before selected-policy readiness, bind the versioned monitor policy, actual-fill frozen five-minute ATR14 and full cost model, complete ITI extreme-field updates and persisted protection state. Preserve legacy contracts/checkpoints. Keep the old first-extension $398 fixture unchanged and create a separate dual-stop tape and independently authored oracle. The bounded implementation inventory is linked from the [B3 checkpoint](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/basic-morning-bull-b3-v1/README.md).

B3 is currently scoped to qualify common nontrading financial startup only, with strategy evaluation, orders, Development, lifecycle and selected-policy qualification explicitly disabled. Candidate-only logical transport/resource bindings and isolated packages have focused component and independent review evidence; those checks do not establish actual book/grant/monitor readiness. The C-root attempt stopped safely at the unchanged disk guard. Fresh D-only helpers retain original disk, memory, deadline and preservation limits, without moving or deleting existing data. All 595 pins in D-root gate v8 validated independently.

The subsequent fresh D-root attempt passed disk admission and exposed `ACCESS.NATS.SOCKET_DESTINATION`: logical private port 15222 was authorized, but the selected low-level socket module still requires 14222. It failed before financial actor/bridge startup or order activity. The complete database archive, decoded SQL, metadata and process-ownership evidence were preserved and independently reviewed. Root's exact-owner quiescence then joined native/child/controller and stopped private NATS/PostgreSQL without deleting files; original failed records remain unchanged. The narrowly scoped socket/termination endpoint correction and actual readiness retry remain required. No runtime readiness or financial reconciliation is claimed. The checkpoint records follow-on evidence as it is completed.

The socket correction subsequently passed 26 focused checks, independent repetition, selected-lineage verification and sealed-package review. The next actual run passed transport admission and all 1,406 required source-prefix observations, then failed before opening-capital import with `BACKTEST.FINANCIAL.FROZEN_INPUT_INVALID`. Complete active-startup database/event/NATS state was preserved and independently classified; an exact-identity operator force join stopped that failed attempt without deleting data or claiming normal financial retirement/reconciliation. The original failures remain immutable.

The exact frozen-input mismatch was reproduced using the actual four published catalogs and original identities: the domain canonical hash is uppercase, while this harness boundary requires lowercase. Normalize only the blueprint's frozen source-hash binding; preserve domain/baseline hash conventions and financial validation. The isolated component builds cleanly and eight focused materialization regressions pass. The next actual startup passed that boundary and reached portfolio/policy import, then failed normal fund creation because the harness had inserted a contract projection without its event-sourced aggregate. Replace that shortcut with the existing normal Add contract command and genuine source/projection readback; remove the consumed duplicate direct projection insertion. Keep normal fund/securities/risk validation intact and preserve the partial configuration before operator quiescence. Actual book/grant/owner/monitor/protection readiness and normal retirement remain unqualified. See the B3 checkpoint for exact package, invocation and operator-shutdown receipts.

The normal Add prerequisite also required a finite access declaration: only Add and its result events for the same pinned contract were added, with foreign contracts/unrelated operations still denied. That parent-owner change passed 43 focused policy checks, independent review and actual delivery to the normal Add handler. Actual handler validation then exposed inconsistent authored metadata (`OnTheRun=true, Rollover=false`), confirmed from the persisted command using the selected normal codec and validator. Make front-contract membership explicit and consistent in B3 preparation data, preserving native economics/evidence and normal validation. The rejected attempt is preserved/operator-quiesced. Its blocked generic validation-diagnostic publication is a separate open qualification issue; do not hide it with a longer timeout, broad permissions or a happy-case acceptance claim. Original failures and exact shutdown evidence remain linked from the B3 checkpoint.

The explicit front-membership correction subsequently passed 19 focused normal-codec/validator/compatibility checks and independent review. Gate13 completed genuine normal contract Add/readback and all 1,406 source-prefix observations. It committed book creation, the controlled $100,000 opening, a stored Matched reconciliation and fresh-backtesting qualification (financial revisions 1–4). A socket-read fault then canceled the await for RefreshAuthority operation `69cddadd-5a3f-21f5-0a09-31a28632c637`, which has no matching receipt; cancellation does not establish that the operation was never submitted or applied. Current authority is NeedsRefresh with spending disabled; no trade orders, fills or positions occurred.

This is now a **qualified B3 blocker**, not another configuration-only shutdown. The first original socket exception was not captured, and existing cleanup requires a paper ActiveGrant that this partial startup never constructed. The complete financial/source/NATS state is archived, the current owners are fenced against new business, and original private components remain retained. No force-kill, financial-state reset, fabricated grant or retirement/reconciliation claim was used. Next work is bounded sanitized first-fault capture and a supported original-identity partial-financial-startup cleanup/recovery path, followed by a fresh bounded qualification. See [the qualified blocker and minimum next work](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/basic-morning-bull-b3-v1/qualified-blocker-v1.md). Generic validation-diagnostic propagation also remains open; selected-policy C# bindings and the separate dual-stop fixture remain prerequisites before selected-policy lifecycle readiness.

Standard NTFS compression restored C: headroom using only this task's generated package copies. All 5,509 logical file paths and hashes matched before/after; no files were moved/deleted and DR1/SB1 were untouched. Post-compression gate validation passed all 595 pins; runtime data remains on D:.

DR1/SB1, sealed packages, research originals, fixtures/oracles and prior failed attempts remain preserved. No Development, strategy entry evaluation or financial lifecycle ran. B3 remains unqualified; B4 still needs explicit release of the lifecycle-test stop. Overall acceptance remains **13/20, 65%**. No commit, push or rollout occurred.

## 56. B3 continuation — original financial failure and replay-clock correction

Subsequent first-physical-task diagnostics identified a normal `FinancialOperationException`, `FINANCIAL.34112` (`AuthorityRevoked`), before the secondary NATS receive/admission failure. The harness passed its historical business clock to the financial work gate but omitted it from the underlying `PostgresEventTransaction`; enlisted financial validation therefore used system time for historical authority expiry. The candidate now binds `timeProvider: actualBusinessClock` to that transaction. Nine focused checks verify exact raw/enlisted clock identity, asynchronous frame advancement and unchanged expiry rejection. This is a narrow harness binding correction; normal financial authority validation remains enabled. A merged bounded B3 attempt remains necessary before readiness can be claimed.

The material failed run B926 and diagnostic runs A2d/029b are now operator-quiesced through exact-identity reviewed procedures. Their databases, unresolved commands and original evidence remain preserved. Independent 029b review verifies all 282 table counts and 98 complete nonempty contents, the balanced $100,000 opening/Matched reconciliation, revision 4 NeedsRefresh with spending disabled, and no receipt for the original RefreshAuthority operation. All five exact owned processes/private listeners are absent; excluded V17 identities/listeners are unchanged. This retires private compute/infrastructure only; it does not resolve the pending financial operation or qualify normal financial retirement.

The future no-grant partial-startup cleanup and bounded read-only normal-store proof have component evidence against a separately restored database copy. They do not grant spending, replay commands or erase the primary failure. The selected exit Contracts/Domain implementation is being connected to genuine actual-fill completed-five-minute ATR, declared full costs and complete native extreme-field observations. Legacy defaults, checkpoints, research results and the original $398 first-extension fixture remain preserved. Selected-policy lifecycle readiness still requires those bindings and its separately authored tape/oracle.

Current detailed evidence: [B3 continuation](C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/basic-morning-bull-b3-v1/continuation-2026-12-22.md). Development and financial lifecycle tests remain stopped. No package acceptance changes: **13/20 (65%)**.

## 57. B3 scoped readiness complete — actual parent and wrapper success

The V11 isolated nontrading command completed with exit zero in 210.73 seconds. Actual parent Completed, Retired, Joined, FinancialReconciled and SafeInfrastructureStop are true; the controller terminal is Passed with no pending obligations. The wrapper joined the owner/consoles, stopped private services and reported no failure, cleanup failures or uncertain resources. Actual preparation/export/materialization and normal unused-grant retirement passed: revision 7 → 8, cash $100,000, all 38 capacity scopes released, broker ownership released and no orders, fills or positions. Complete originals were preserved before normal resource retirement. No strategy entry evaluation, financial lifecycle or Development was executed.

Final corrections were structural comparison of detached receipts, finite preservation capacity for the actual schema/data, and explicit serialization of genuine callback counts. Actual-exit, identity, financial, overflow and exposure guards remain enabled. The same C# strategy/risk/single-actor/emulator and selected exits were unchanged by these fixes. Earlier failed parent records remain failed; exact-identity procedures preserved their data and stopped only their leftover infrastructure. DR1/SB1 and excluded V17 remain preserved.

The [B3 readiness report](D:/IFM/Backtesting/B3-Ready-for-Lifecycle-v1/README.md) links exact command/data/assertions, the immutable held B4 packet, oracle, independent actual qualification and remaining sequence. [Root acceptance](D:/IFM/Backtesting/B3-Ready-for-Lifecycle-v1/root-readiness-acceptance.json) binds actual run `a05867f0df114bcab959fff0f9673ca9`, admission `7f57ed79b48790fcd63fbdec2aedb157fadb09025c089fc5d447bcd1fc7059d0` and existing frozen-reference verification. Pre-checkpoint plan bytes are retained alongside the report.

Next is B4 Morning Bull profit, followed by the other three basic profits, then loss/repeat/recovery/feed/UI/performance/full acceptance work. At this checkpoint the financial-lifecycle-test stop remained active; the subsequent explicit release is recorded in §58. The held admission remains disabled and immutable. Development stays stopped. No commit, push or rollout is authorized. Overall acceptance remains **13/20 (65%)**; B3 readiness does not promote a full package.

## 58. Explicit isolated financial lifecycle release

The user explicitly authorized: “Yes, release isolated financial lifecycle tests and continue the remaining plan, starting with Morning Bull profit. Use subagents, preserve DR1/SB1, and keep development stopped. Stop only for a valid blocker.” This satisfies §2.7 for isolated financial lifecycle execution. [Immutable release receipt](D:/IFM/Backtesting/B3-Ready-for-Lifecycle-v1/explicit-lifecycle-release-v1.json).

Derive a new reviewed admitted successor from the exact qualified case/package/oracle; never edit the held packet or old readiness evidence. Resolve concrete consumed-path compatibility defects without bypassing normal risk/submission/emulator/protection checks. Execute B4 first, then follow the remaining sequence and qualification dependencies. Development/live broker routes, commit, push and rollout remain unauthorized. No lifecycle result is claimed by this authorization. Acceptance remains **13/20 (65%)**.

## 59. B4 actual opening and retained-exposure recovery blocker

The user released isolated financial lifecycle tests for the remaining plan while preserving DR1/SB1 and keeping Development stopped. The subsequent V23 candidate ran the same C# workflow, normal financial risk, single actor and emulator. Four immutable snapshots and twenty operator decisions were recorded; Morning Bull passed all five stages, acquired genuine protection and submitted order ESD/101/701/401/1. The emulator filled one ES20261218 contract at 6002.25. Cash 99,999 and financial revision 8 confirm the opening commission was recorded. **No closing order, profitable round trip, B4 pass or whole-package acceptance is claimed. Status remains 13/20, 65%.**

The parent received authenticated progress only from preparation. Original source records prove processing continued through raw 1466, while parent progress stopped at raw 1398. The unchanged 60-second no-progress watchdog fenced the worker before extension 1469; cancellation and incomplete drain followed. The five-file future progress bridge now forwards genuine completed/ACKed frames during the financial lifecycle. Four modules build cleanly; nineteen focused actual-record checks and independent review pass. Identity, phase, source, monotonicity and original deadline guards remain. This correction does not reopen the already-fenced run.

A real +1 position remains in the isolated emulator, with the original active grant, broker epoch 1/commit 7 and retained native/clock frame. No reset, drop, ownership release, forced shutdown, strategy replay or fabricated closing quote was performed. Development remains stopped and DR1/SB1 are preserved.

Existing normal execution recovery building blocks can restore durable state, but the harness has no qualified retained-run host to bind the original financial grant, broker history, clock, pending source frame and frozen exit state after this fence. Controller recovery authenticates/fences/joins and does not resume trading; the fresh-start path must not initialize over these financial records. This is the current qualified execution blocker. A candidate-only retained-run recovery host is proposed for explicit scope review, using the existing financial recovery and exit code, before further lifecycle execution. The original failed test must remain failed even if a separate recovery succeeds; an ordinary fresh-state B4 pass is still required before B5.

Evidence and proposed scope: [retained financial recovery blocker](D:/IFM/Backtesting/B3-Control/financial-lifecycle-95b1e56fe9f04e34940eb900b209b50f/retained-financial-recovery-blocker-v1.md), [independent original-cause inventory](D:/IFM/Backtesting/B3-Control/financial-lifecycle-95b1e56fe9f04e34940eb900b209b50f/independent-open-position-progress-cause-v1.json), [future progress component peer](D:/IFM/Backtesting/B3-Candidate-Components/lifecycle-source-progress-v1/independent-peer-v1.json). No commit, push or rollout occurred.
## 60. Authorized minimum financial recovery for the retained V23 position

The user authorized minimum harness recovery using existing financial code, closing the retained position without strategy replay, then a fresh Morning Bull profit run. This resolves the recovery-scope decision in §59. DR1/SB1 remain frozen; Development and live routes stay stopped. Overall acceptance remains **13/20 (65%)** until the relevant qualification gates pass.

Recovery reuses the original database, grant, reservation, broker ledger and financial lane. Preserve originals and prove exclusion of the exact old physical submitters before normal checkpoint restore, ownership capture, Adopt and Arm. A closing-only host uses the existing matched closing submission and normal durable financial accounting. It must disable opening APIs and alternative command subscriptions. No capital reset/import, replacement grant, new entry, eligibility replay or direct ledger adjustment is permitted. Any market data supplied for matching must be a genuine declared original quote with original source identity, availability and timestamps, passing normal chronology and freshness checks.

Root captured the original database as a complete custom archive and successfully decoded all 348 table-data sections. Runtime, controller and NATS files were copied with source/copy hash comparisons; exclusive empty ownership lock files are recorded as metadata and remain held by their original owners until the explicit exclusion step. [Original preservation](D:/IFM/Backtesting/B3-Control/financial-lifecycle-95b1e56fe9f04e34940eb900b209b50f/recovery-originals-69c3c906b1424d398d21be71b6e286bd/preservation.json). These are preparation proofs, not financial recovery success.

The failed V23 remains failed. Record the recovery close economics and final financial/account/broker state separately. Only after verified flatness, accounting, retirement and owner joins may a fresh-state Morning Bull profit run qualify B4, using the corrected genuine source-progress bridge and the unchanged independent case/oracle.
## 61. Minimum recovery completed; fresh Morning Bull final-readback qualification

The retained V23 position is now closed without strategy replay through the existing execution recovery, normal matched closing, fill accounting and standing-grant retirement. Genuine original quote 1470 filled the closing order at 6009.75 against entry 6002.25; two commissions totalled $2, resulting in $373 net and cash $100,373. Normal retirement event 3367/revision 10 and released broker epoch 3/commit 12 are preserved. A separate server-read-only normal financial observer verified balanced Fund 701 accounts, flat released broker, no active grant and zero fund capacity; independent raw readback confirmed all 38 portfolio capacity scopes zero. Exact original compute/services were subsequently quiesced with data preserved. The recovery runner's final-report failure remains recorded; the original V23 happy lifecycle remains failed. [Recovery implementation and evidence](D:/IFM/Backtesting/B3-Candidate-Components/retained-financial-recovery-v1/README-recovery-v1.md).

The fresh V27 Morning Bull run completed the genuine source through raw/ACK 1712 and EOF. Actual entry 6002.25, exit 6010 and $2 total fees produced the independent expected $385.50 net; the broker is flat, cash $100,385.50, released epoch 2/commit 15. This is not yet a full B4 pass. Final readback failed because the harness compared the quote-inclusive live owner hash with the last durable financial checkpoint. Normal unmatched quote publication intentionally updates the live quote cache without committing a financial checkpoint. The minimum correction compares stored financial evidence with the same committed owner cut while retaining live state stability, ownership, generation, revision and checkpoint integrity guards. It must not persist unmatched quotes, fabricate financial commits or change normal financial calculations. [Actual failed-run evidence](D:/IFM/Backtesting/B3-Control/financial-lifecycle-c54d93027a034f2cbc4f4a0669728752/independent-v27-actual-files-v1.json).

Preserve and verify the financially closed V27 account before exact compute retirement, qualify the bounded read-only correction, then execute one fresh Morning Bull profit attempt. Require full normal completion, retirement, joins, infrastructure cleanup and independent oracle before B4 acceptance. DR1/SB1 remain frozen, Development remains stopped, and acceptance remains **13/20 (65%)**. No commit, push or rollout occurred.

## 62. B4 Morning Bull profitable lifecycle accepted

Fresh V28 passed the full basic lifecycle through the same C# workflow, normal risk, single actor and emulator. One contract opened at 6002.25 and closed at 6010 through the selected dual stop: gross $387.50, fees $2, net $385.50, final cash $100,385.50 and flat. Four immutable snapshots produced twenty operator results with no audit failures; all 1,712 source observations reached acknowledged EOF.

Both final financial readbacks passed, including trial balance, two durable posting receipts, zero outstanding positions/obligations and joined financial writers. Normal standing-grant retirement, all 38 capacity scopes released, complete preserved database archive, physical joins and private NATS/PostgreSQL shutdown passed. The wrapper exited zero in 263.35 seconds with independent assertions and HappyLifecycleQualified true, no failure, cleanup errors or uncertain resources. Expected outputs remained outside execution.

The bounded correction compares stored financial evidence with the same committed owner cut. Live quote hashing stays unchanged; no unmatched quote persistence or invented financial commit. Ownership, revision, store integrity and capture-race guards remain. Fifteen focused actual-checkpoint/quote checks and independent repetition passed. Separate V23 recovery is closed without strategy replay; original failures remain failed.

[Acceptance and exact evidence](D:/IFM/Backtesting/B4-Morning-Bull-Profit-Passed-v1/README.md). DR1/SB1 and protected old resources are preserved; Development stays stopped. B4 does not promote whole SP packages: **13/20, 65%** remains. Proceed with §2.3 B5's other three profitable lifecycles, then later qualification. No commit, push or rollout occurred.

## 63. Three Morning Bull research variants verified; application remains paused

The user requested research confirmation of original first-extension exits, the first dual stop using frozen actual-entry ATR, and the revised dual using the entry trade's locked threshold. A new isolated offline study reused qualified original tick tapes, ATR receipts and full intrinsic-time extreme-field exports. Entries, costs, preactivation stops, cutoffs and Morning Bear DD1750 remained unchanged. Capacity was independently recalculated across 438 offers on the original 482 comparable sessions, retaining 17 legacy exclusions.

All three variants retain 241 Morning Bull trades and the same 428 portfolio entry identities, with no additional afternoon displacement. Independent verification passed all variants' raw-price paths, exact native DC threshold identities, observed first-touch exits, costs, capacity and 18 metrics rows. Original and first-dual results reproduced exactly. Failed initial research/verifier attempts remain preserved. The successful study documents 15 original raw-ATR decimal/binary export differences of at most one ULP in a lineage-only side check; stored native/trade thresholds, normal rounded distance, prices, costs and exit arithmetic remain exact.

Full-period Morning Bull net is $13,479.34 / $18,466.84 / $21,866.84 for original / ATR dual / entry-threshold dual. Portfolio net is $41,951.06 / $46,938.56 / $50,338.56; corresponding portfolio drawdown is $6,535.50 / $6,012.50 / $6,661.00. Revised exits improve 53 of 137 activated Morning Bull paths, worsen 80 and tie four against the original. Higher net comes from larger gains on fewer paths; improvement frequency and annual uniformity do not improve.

[Verified report](D:/IFM/Backtesting/Research/morning-bull-three-exit-variants-analysis-v1/review-report.md), [paired trades](D:/IFM/Backtesting/Research/morning-bull-three-exit-variants-analysis-v1/paired-trades.csv), [root research acceptance](D:/IFM/Backtesting/Research/morning-bull-three-exit-variants-v2/root-research-acceptance.json), [independent verification](D:/IFM/Research/morning-bull-three-variant-peer-v1/actual-independent-result-v4.json). No application edits, services, financial lifecycle or Development were performed by this research. Partial candidate implementation and all original references remain preserved. Stop here for user review before further application work. Package acceptance remains **13/20, 65%**.


## 64. SP11–SP13 focused candidate lifecycle closure

SP11, SP12 and SP13 are accepted for the planned supplied/synthetic-controlled candidate ApplicationLifecycle scope. Acceptance is now **16/20 packages (80%)**; SP16, SP17, SP18 and SP19 remain. The core SP11–SP13 requirements are unchanged.

The existing eight-case V33 financial matrix is reused. New focused evidence consists of eight actual cold reloads on independently restored database/ledger copies, all four morning/afternoon overlap pairings, and duplicate/cancellation/late-start/interrupted-run control checks against exact V33 assemblies. Normal checkpoint-plus-tail loading matches both the captured source cut and the complete latest stored history. The later HostShutdown/Disarmed tail is preserved. Current financial flatness comes independently from the broker ledger, normal financial reads, posting receipts, retirement and zero capacity; historical actor intent/exposure records are not presented as current broker positions. No strategy replay or resubmission ran.

SP11 uses a new external qualification/reference receipt; the existing V33 role manifests, labels and binaries are unchanged. Shared-root, operator, SDK/access, pressure/fallback and negative evidence is reused only through recorded compatibility. Three loss cases provide exact-whole-V33 fresh repeats. Morning Bull profit is a compatible fresh repeat across V29/V33: six economic/financial modules, case/oracle/effect policy and prepared-history recipe bytes match, with distinct fresh successful states. It is explicitly not labelled an identical-whole-runtime repeat, and no claim is made that every case was repeated on V33. The governing reuse rules and required repeat coverage are mapped in the independent verdict; no requirement was waived or rewritten.

[Qualification report](ES-Daily-SP11-SP13-Focused-Closure-V33-v1.md), [root acceptance](D:/IFM/Backtesting/B3-Control/sp11-sp13-closure-v1/sp11-sp13-root-acceptance-v1.json), and [independent combined verdict](D:/IFM/Backtesting/B3-Control/sp11-sp13-closure-v1/independent-three-package-closure-verdict-v1.json) retain the exact inputs, actual results, old failed probe/test diagnostics, compatibility arguments and scope limits. The reviewed pre-update plan/specification are archived byte-identically under the task's reviewed-documents directory.

The private restored-copy PostgreSQL instance is stopped. All original V33 clusters remain stopped; original archives/cases/oracles, sealed runtime files and DR1/SB1 integrity checks pass. Application source and the candidate Git status are unchanged. Development stays stopped. No commit, push, deployment, new financial retry/forced-close protocol or production/outage-safe trading guarantee accompanies this closure.

Next is SP16 real preparation/feed-to-snapshot integration in owned candidate resources, with financial execution disabled by default. SP17 UI/query integration, SP18 performance/storage measurement and SP19 final compatibility/migration/rollback/rollout qualification follow. The Harness Case Editor remains an optional future TODO.


## 65. SP16 historical resident source integration accepted

SP16 is accepted for the nonfinancial historical resident profile authorized by startup plan revision 0.4. Overall completion is **17/20 packages (85%)**. SP17, SP18 and SP19 remain unaccepted. This acceptance does not enable Development, financial execution, a live broker or native-process feed transport.

The optimized source path explicitly prepared the real November 3, 2026 original archive once: 2,000 prior completed bars, a 190,523-row causal detector/RTH prefix, 114,371 original morning trades and 203 causal indicator cohorts. Payload contract v2 stores a source-only seed and compact shared-provenance rows; the 24,911,314-byte payload fits the unchanged 64 MiB limit. Version 1 retains its 4,096-row limit; v2 explicitly declares up to 150,000 compact trades, with no change to the 16 MiB export quota or 64 MiB typed-result reservation cap.

Two fresh actual resident-controller runs load the same prepared context and process 09:30–11:00 without source archive, store, preparation or datasource calls during Run. Each captures 303 genuine trigger groups, 1,212 immutable target snapshots and 6,060 operator decisions. Every business header and explanation matches the independently qualified full-source digest; source coordinates and availability cuts match exactly. The morning contains 81 prior-RTH DC, 71 wave-direction and 151 EMA-stack No Trade outcomes, with explained downstream blocks. No InputUnavailable result is relabelled as happy No Trade, and no submitted trade or financial lifecycle is claimed.

Seed restoration, dense/original coordinates, source gaps, missing masks, asynchronous/delayed/stale/future/corrected cohorts, shortened-session/rollover/history boundaries and late preparation memory semantics are covered by the new focused tests and precisely mapped compatible component evidence. A real Stop revision race was fixed: same-generation positive observed revisions remain valid for cancellation despite later progress; future/zero revisions, wrong generation and conflicting operations remain fenced. Actual cancellation joins and fresh restarts pass without replay. Model-declaration hashes are computed once at cold binding and remain separate from source archive and preparation-implementation hashes.

Acceptance and frozen gate/evidence pins: [SP16 acceptance](D:/IFM/Backtesting/SP16-Closure-v1/acceptance-v1.json), [resident source report](D:/IFM/Backtesting/SP16-Closure-v1/resident-provenance-qualification-report-v2.md), [independent gate review](D:/IFM/Backtesting/SP16-Closure-v1/independent-gate-review-v2.md). Cold load timing excludes the fixture's separately performed JSON decode; measured resident execution is not full API startup. Earlier failed attempts remain unchanged. All reuse is scoped; the older SP04 owner tests are not declared a blanket current-owner pass.

Native-process/live publication transport stays explicitly deferred under startup revision 0.4, not relabelled Passed. PostgreSQL wire integration, full legacy export, complete UI/query/ES-VX-Outlook coverage, broader storage/latency qualification, migration/rollback and rollout remain outside this acceptance and are tracked under SP17–SP19 as applicable. All-four selected-strategy resident runs and full-day throughput require their own inputs and scope. DR1/SB1/V33/V8 and earlier research/financial evidence remain frozen.

## 66. SP17 UI/query integration accepted

SP17 is accepted for the declared historical resident profile, using genuine SP16 rows plus explicitly labelled display-only/visual-only fixtures and separately linked original SP13 financial receipts. Original timestamps, all five operator decisions/explanations, appended status, normal captions and ES/VX rendering are retained. Missing Outlook is NoCoverage. Approval is visibly distinct from submission; partial/waiting/unavailable results are not fabricated decisions. Eight historical financial cases retain original run IDs and economics. Actual native viewport images and focused query/UI tests qualify the presentation scope; no full Development startup or live publication is claimed.

Save/export is explicit after terminal completion. Save failure leaves strategy completion unchanged; Retry Save or Discard does not replay strategy. Large legacy export remains bounded at 16 MiB. The optional immutable Harness Case Editor remains a future TODO; BS06 configuration editing is separate. [SP17 acceptance](D:/IFM/Backtesting/SP17-UI-v1/acceptance-v1.json).

## 67. SP18 scoped performance baseline accepted

The genuine prepared 09:30–11:00 Morning Bull replay processed 303 trigger groups, 1,212 snapshots and 6,060 decisions in 1.184 seconds, with 1.189 seconds through join. Preparation/loading/query/export are separate costs. A fresh-owner warm benchmark with 100 warmups and 500 measured cases per path averages 0.112 ms for No Trade and 0.378 ms through selection/composition/RiskApproved, with p99 0.333/0.763 ms. This excludes broker submission, financial host and durable I/O; it is not a production SLA. Query boundary allocations remain separately recorded, including the large cold detail export. Unmeasured SQL/network/new financial costs are not zero. Original financial/V8 evidence is reused only at original scope. [SP18 acceptance](D:/IFM/Backtesting/SP18-Performance-v1/acceptance-v1.json).

## 68. SP19 scoped C# baseline/fallback dossier complete

The scoped C# implementation through SP19 is complete: **20/20 work packages (100%)**, with the explicit claim register in the [final dossier](D:/IFM/Backtesting/SP19-Dossier-v1/README.md). This is completion of the historical resident baseline/fallback scope, not qualification of every broader profile retained in this plan. Current optimized nonfinancial C# evaluation/UI and frozen V33 financial fallback remain distinct. V33's eight lifecycles do not qualify newly rebuilt candidate financial binaries. DR1/SB1/V33/V8 remain preserved. Earlier status and failed-run sections remain historical evidence.

The external compatibility verdict binds the unchanged pure business cores, contracts, numeric A/B and source decisions without rewriting old PendingQualification receipts. Package/configuration selection, v1/v2 constraints, invalidation, source-only rollback and preserved existing financial recovery are recorded. No live migration, whole deployed API/UI startup, new financial outage resilience, native/live feed qualification or all-four/full-day resident dataset qualification is claimed. Development rollout, new financial package activation and the separate Rust implementation require their own qualification/authorization. Development and financial execution stay stopped; no commit, push or deployment occurred. [SP19 acceptance](D:/IFM/Backtesting/SP19-Dossier-v1/acceptance-v1.json).



## 69. Current typed snapshot financial bridge qualified

The isolated candidate now runs all eight controlled profit/loss lifecycles through the high-performance typed snapshot workflow and the existing risk, single-actor submission and emulator code. One exact task-local `TypedFinancialBridge-v1/execution-candidate-v8-final` package passes all eight with fresh private financial state and reused prepared inputs. Full invocation times are 86.7–115.3 seconds, including infrastructure, durable accounting and shutdown; these are separate from pure strategy latency. This package is distinct from the original protected InMemoryCSharp V8.

Every case proves the protected actual handoff, opening/closing fills and fees, durable balanced postings, flatness, normal grant retirement, all 38 capacity scopes zero, complete operator decision persistence and clean joins/shutdown. No Trade audit waiting is separated from native financial callback/acknowledgment work; approved entries retain their pre-handoff audit confirmation. Verified reconciliation precedes joining the resource monitor and deliberately stopping native. Strategy/risk arithmetic and economic broker rules were retained. Earlier failed runs remain failed with their original records and separate recovery/quiescence evidence.

[Accepted eight-case report](D:/IFM/Backtesting/TypedFinancialBridge-v1/final-qualification-v8-v1/README.md) and [aggregate verification](D:/IFM/Backtesting/TypedFinancialBridge-v1/final-qualification-v8-v1/aggregate-v1.json). DR1/SB1/V33/original V8 and research baselines remain preserved. Development remains stopped. This closes the declared current typed financial-harness qualification gap; running Development, live/native feed and financial UI cutover retain their separate qualification scope. No legacy execution code was removed.
