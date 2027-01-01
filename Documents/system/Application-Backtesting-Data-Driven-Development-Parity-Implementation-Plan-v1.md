# Data-driven application backtesting with development parity: implementation plan

**Version:** 1.1  
**Date:** 2026-12-16  
**Status:** Proposed work plan; implementation and testing have not started under this plan.  
**Baselines:** [Design revision 1.3](Application-Backtesting-Data-Driven-Development-Parity-Design-v1.md), [specification revision 1.2](Application-Backtesting-Data-Driven-Development-Parity-Specification-v1.md).  
**Current authorization:** Documentation only. Keep application testing stopped. Do not edit application code, build/publish packages, restart services, run qualification, commit or push while preparing/reviewing this plan.

**Revision 1.1:** Resolves all six implementation-plan review gaps through staged case validation, non-circular integration/acceptance gates, early supervision, owned packaging milestones, persisted-control compatibility and explicit matrix invalidation. The revised dependencies and review closure are in sections 3 and 9. These are future activities, not permission to restart testing.

## 1. Delivery objective and boundaries

Deliver a harness that runs an accepted development application against complete immutable case data, retains the same enabled services and strategy/financial behavior, and produces independent signal, trade, financial and UI proof. Qualify Morning Bull profit first, then the other seven complete happy lifecycles, followed by a fresh repeat proving preparation reuse and normalized equivalence. These are controlled application tests, not historical-return or production-performance certification.

Future implementation changes belong in the Backtesting composition/adapters/controller/worker/preparation/observation/verifier projects and scripts. Accepted domain, Core strategy/financial, shared contracts/runtime, native trading implementation and common UI presentation are frozen dependencies. Existing uncommitted work must be classified, not reset indiscriminately. A file's location inside a Backtesting namespace does not automatically make a shared application behavior change acceptable.

No work package authorizes an application code change to make a test pass. A missing seam, environment-dependent registration, incorrect shared readiness or misleading shared tooltip is an explicit blocker. A separately authorized shared fix requires normal development regression and an accepted replacement reference; then affected harness qualification restarts against that reference. Prior authorizations must be assessed rather than assumed to authorize or forbid every existing change.

Use this plan alongside the specification requirement IDs. Verification activities below are **future acceptance work**, not instructions to start tests now. No testing restarts until separately instructed.

## 2. Existing foundations to reuse and current evidence limits

| Foundation | Reuse / required assessment |
| --- | --- |
| Isolated Docker infrastructure, generation resources and stack ownership | Keep dedicated backtesting PostgreSQL/ScyllaDB/NATS and run-owned resources. Prove ownership, fencing and reset behavior against the new contracts; do not recreate volumes. |
| Replay clock, scheduler, causal barrier and message provenance | Retain supported interfaces; reconcile root ordering, deferred obligations and final-cut semantics. Inventory additional enabled owners before claiming compatibility. |
| Prepared history and fresh-state receipts | Preserve immutable fixture validation and fresh ordinary imports/identities; extend causal coverage where required. Do not recalculate six months for every case or import prior trading state. |
| Normal workflow, single-actor route, execution monitor and financial accounting | Treat as accepted application dependencies. Existing financial fixes/recovery/history-limit work need their own baseline disposition. No alternate backtest strategy or ledger. |
| Controller, lifecycle scripts and originals collectors | Extend existing request fingerprint/idempotency, joined cleanup, attempt preservation and original-evidence mechanisms; retain compatible endpoints where possible. |
| Native UI/common widgets and existing observer/results routes | Supply correct normal data through supported isolated interfaces. Prove semantics; a sampled latest-state page cannot substitute for console append history. |
| Previous eight financial lifecycle passes | Retain as earlier scoped evidence. They do not satisfy the expanded development-parity/UI acceptance, and the later incomplete UI run is not a passing matrix. |

Start by examining these concrete locations rather than creating parallel systems:

- [Run host composition](../../TomasAI.IFM.Application.Backtesting.RunHost/ReplayApplicationHost.cs), [worker lifecycle](../../TomasAI.IFM.Application.Backtesting.RunHost/ReplayWorkerRun.cs), [preset model](../../TomasAI.IFM.Application.Backtesting.RunHost/ReplayApplicationPreset.cs).
- [Replay market owner and source model](../../TomasAI.IFM.Application.Backtesting/MarketData/ReplayEsMarketDataOwner.cs), [market API adapter](../../TomasAI.IFM.Application.Backtesting/MarketData/ReplayFuturesApplicationServices.cs).
- [Historical preparation](../../TomasAI.IFM.Application.Backtesting.Worker/Preparation/EsDailyHistoricalPreparation.cs), [single-actor qualification preparation](../../TomasAI.IFM.Application.Backtesting.RunHost/ReplaySingleActorQualification.cs).
- [Controller HTTP contract](../../TomasAI.IFM.Application.Backtesting.Control/BacktestingControlHttp.cs), [original collector](../../scripts/Backtesting/Collect-BacktestingApplicationOriginals.py), [eight-case driver](../../scripts/Backtesting/Verify-EightSingleActorLifecycles.ps1).
- Read-only reference inspection: [restricted analytics scope](../../TomasAI.IFM.Application.Api.Server.Core/Startup/Application/ApplicationAnalyticsScope.cs), [environment-sensitive workflow registration](../../TomasAI.IFM.Application.Api.Server.Core/DependencyInjection/Trading/RegisterWorkflowServices.cs), [normal input preparation](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Runtime/WorkflowInputPreparationService.cs).

The existing source names are entry points, not proof that they already satisfy the specification.

## 3. Work packages and dependency order

Stages below are the controlling dependency graph. An `i` suffix means **IntegrationReady**, proved with supported contracts/fixtures; it does not mean actual lifecycle acceptance. W11/W12 close live acceptance. Work may begin against stable upstream contracts, but a stage cannot exit before its listed prerequisites. W13 is packaging and runs before W06/W11, regardless of its numeric ID.

| Stage / gate | Required completed prerequisites |
| --- | --- |
| W00 CandidateIdentified | Existing-work preservation and authorization inventory |
| W01 ContractsInventoried | W00 |
| W02a SchemaReady | W01; implemented historical adapters are not required |
| W03a ControlReady | W00, W02a |
| W03b StateCompatible | W03a, deployed-control-format inventory |
| W04 AdaptersImplemented | W01, W02a provisional contracts/data |
| W05 SchedulingImplemented | W01, W04 source contracts |
| W10a SupervisionReady | W02a, W03a; no full application startup required |
| W02b CoverageValidated | W02a, W04, W05 |
| W02c MatrixDemandsReviewed | W01, W02a; reviewed before final freeze |
| W13a BootstrapPackageReady | Accepted reference from W00/W01, W02b, W03a/W03b, W04/W05, W10a |
| W06 StartupAccepted | W13a and resolved blockers affecting startup/clock/coverage |
| W07i VerifierIntegrationReady | W02b, W03a/W03b, W06 context; no successful trade required |
| W08i ResultsIntegrationReady | W02a metrics contract, W07i |
| W09i UIIntegrationReady | W01 UI seam, W04, W06, W07i, W08i; no live trade proof required |
| W10bi OrchestrationIntegrationReady | W02a schema, W03a/W03b ownership, W04/W05 capabilities |
| W13b FinalCandidateFrozen | W13a, W02b/W02c, W06, W07i/W08i/W09i, W10a/W10bi |
| W11 FirstHappyAccepted | W13b, basic supervision/control-safety proof, no blocker affecting the happy claim |
| W10b RegressionAccepted | W10bi, W13b, W11 and each scenario prerequisite; complete before expanding to the remaining seven cases |
| W12 MatrixAccepted | W11, W10b RegressionAccepted on the same frozen candidate, all remaining required live acceptance and eight-case/repeat evidence |

Independent schema/source/fixture work may progress while a runtime blocker is open, with its status visible. A provisional package cannot be treated as supported coverage. A reference/application/UI defect does not become a harness-only workaround.

### W00 — Preserve work and establish the candidate reference

**Requirements:** PAR-01, PAR-06..09; ENV-02, ENV-06..07; EVD-04.  
**Prerequisite:** Later implementation authorization; no current runtime activity required.

1. Inventory repository changes, previous execution/package hashes, known failures and retained originals. Classify each change as previously authorized shared fix, harness-only change, presentation change, or rejected/masking change.
2. Identify candidate accepted development artifacts without silently building the current dirty tree. Verify versions, process/native/UI identities and the source-to-package relationship.
3. Explicitly exclude the missing-parameter-to-No-Trade semantic workaround from a parity success claim. Propose its exact source/test disposition within the existing authorization record; do not revert unrelated financial fixes or user work.
4. Freeze candidate reference manifests and a requirements/blocker ledger. Record whether development/UI defects require separate qualification before adoption.

**Deliverables:** `work-disposition.json`, candidate `reference-baseline.json`, existing-evidence inventory, blocker ledger.  
**Exit:** Every existing change and candidate artifact has an explicit disposition; no reduced-scope result is promoted; reference acceptance/open issues are visible.

### W01 — Capability registry and early compatibility proof

**Requirements:** PAR-02..06; DEP-01..07; ENV-01, ENV-04..05; RDY-01, RDY-05..06; UI-01..02, UI-08, UI-11.  
**Prerequisite:** W00 candidate reference.

1. Capture effective configuration from JSON, command line, allowed environment, operational files and user/machine lookups; inventory service/actor/function/timer/subscription/UI owners and external effects.
2. Build the versioned harness capability registry from existing application registries plus explicit fingerprinted entries. Resolve all enabled dependencies to a fixed point, including normal analysis workflows, daily bars, VX, required options and background jobs.
3. Define per-owner readiness/API capabilities, dynamic instrument universes and supported historical adapters; reject unknown components and cycles rather than disabling them.
4. Inspect the existing seams for equivalent Backtesting composition despite Development guards, ordinary input preparation/time advancement, normal single-actor authority, common tooltip semantics and UI transport snapshot/follow boundaries.
5. Produce a contract-level compatibility proof for each seam before broad adapter work. Supported harness composition must keep application source/artifacts frozen. If the proof requires domain/Core/common UI changes, document the smallest separate proposal and stop the affected path.

**Deliverables:** `dependency-registry.json`, initial `required-inputs.json`, service/environment difference report, API/effect matrix, BLOCK-01..05 dispositions and any additional concrete blocker.  
**Exit:** Every enabled component/API has a declared dependency path and supported harness seam or a named blocker. No assumption of feasibility from reflection or a single successful trace.

### W02 — Case schemas, provisional data and staged coverage validation

**Requirements:** PKG-01..09; DAT-01..03, DAT-06..09; FIN-07; AST-01, AST-03..04; RES-01..03.  
**Prerequisite:** W02a needs W01 dependency/capability contracts, not implemented adapters. W02b needs W02a plus implemented W04/W05 source/clock contracts. W02c needs W01/W02a and is completed before final packaging. Source authoring may continue while a compatibility blocker is pending.

1. Deliver machine-readable root/nested schemas for cases, descriptors, configuration, sources, financial/ execution/resource profiles, assertions and optional orchestration. Reject duplicate JSON members, unknown properties, bad identities/units/hashes, cycles and unsupported values at loader boundaries.
2. Implement deterministic explicit resolution with exact replacement operations and old-value/hash checks; retain field origins, configuration variants and immutable fingerprints. Resolve no live/latest/profile fallback.
3. Move test-specific windows/policies/financial recipe values out of case-name execution branches and into normal typed publication data. Keep ordinary validators authoritative; do not change them or weaken risk to fit inputs.
4. Author one complete Morning Bull profit package, using the approved configured $25,000 margin baseline and factor-two funding as distinct from any actual broker/exchange margin observation. Pin the correct approved risk policy and all costs/latencies.
5. Supply complete reference/calendar/market/warm-up/configuration sources for every enabled dependency. Label synthetic/date-shifted content; a VX display companion alone is insufficient. Freeze independent expected trade/economics/No Trade rule assertions before execution.
6. Resolve compatible prepared history once for the final dependencies; retain source verification/equivalence. Plan additional normal producer seed coverage rather than treating the existing ES fixture as complete application state.

**Stage exits:**

- **W02a SchemaReady:** deliver machine-readable schemas, canonical identities, provisional first-case resolution and pinned assertion/metrics/resource model contracts. Validate syntax, hashes, provenance, units and resolvable data references. Planned adapters are marked Pending, never Supported/coverage complete. This stage supplies contracts to W03/W04/W10a and does not require those implementations.
- **W02b CoverageValidated:** after W04/W05, validate the actual supported APIs/producer versions and complete offline coverage of the Morning Bull package; materialize its `resolved-case.json` and compatible prepared-history descriptors. Missing/unsupported capabilities fail this stage. W06 supplies the later actual readiness proof; offline validation does not claim that proof.
- **W02c MatrixDemandsReviewed:** inventory all eight cases' intended signal/exit paths, configuration variants, source schemas/timeframes, calendars, pressure/guard history, execution models and assertion needs. Compare their dependency union to the planned implemented capability set before W13b. This is early contract/data-demand inspection, not execution or mandatory full authoring of the remaining seven cases before Morning Bull.

**Deliverables:** schemas, provisional and validated resolutions with explicit status, first complete offline package, source/provenance/origin reports, metrics/resource/assertion profiles and `matrix-demand-review.json`.  
**Exit:** W02a unblocks contracts; W02b closes actual offline capability/coverage checks; W02c closes matrix-demand inspection. No later consumer may treat a provisional package as CoverageValidated.

### W03 — Controller protocol, ownership and failure lifecycle

**Requirements:** CTL-01..15; ENV-02..07; EVD-04; RES-01..02.  
**Prerequisite:** W03a needs W00 ownership inventory and W02a request/schema identities. W03b needs W03a plus the existing persisted-control format inventory. Neither waits for a complete trading case or W06.

1. Preserve canonical submitted-request fingerprinting and durable operation receipts. Store the resolved-case hash separately; identical retries must not require now-unavailable original preparation to return their receipt.
2. Serialize Start/Stop/reset under one owner, enforce capability/run/generation/revision checks and conflict errors, and reject competing active Starts before resource allocation.
3. Implement the independent phase/outcome/reconciliation/worker/evidence fields. Reconcile existing controller APIs with these contracts and retain a compatible response/versioning strategy.
4. Model controller ownership epoch separately from run generation and admission closure. Recover/join the same authenticated worker; never restart trading as control recovery. Identify unsupported fencing as a blocker.
5. Implement Stop/EOF final-cut handling: drain only eligible due work and established durability; preserve later responses/unknown facts. Use existing normal cancellation only. Never advance business time to complete cleanup.
6. Retain immutable terminal records and separate late-evidence qualification invalidation; block unsafe reset when old workers or unpreserved financial evidence remain.

**Additional compatibility steps (W03b):**

7. Inventory deployed control databases, journals/event/receipt codecs, schema versions, API versions, fingerprint algorithms, ownership records and incomplete operations. Keep old original bytes/evidence immutable.
8. Select and document versioned readers/additive migration or a separate versioned control namespace with an explicit legacy-operation lookup/rejection strategy. A new store must not make an old operation ID appear new and execute it twice. Unsupported records fail closed.
9. Provide a rehearsable upgrade/recovery procedure, schema/codec compatibility fixtures, original-data preservation and an interrupted-upgrade recovery path. Never migrate/reset Development or financial stores as a control upgrade side effect.
10. Verify old identical retries with unavailable sources, old-ID/changed-input conflict, old failed/stopped/pending/unjoined records, controller-epoch takeover and crash during upgrade. No legacy terminal record is silently promoted to Passed or resumed as new trading. If compatibility requires editing a frozen shared contract or financial migration, raise PAR-06 instead of widening this task.

**Stage exits:** **W03a ControlReady** supplies serialized operations, safe final-cut/ownership logic and contract checks using isolated control/worker fixtures. **W03b StateCompatible** supplies a tested persisted-state decision/procedure and compatibility evidence before any upgraded controller/package is used for W06. Financial delayed-response/live lifecycle acceptance is completed later under AT-08/AT-11/AT-14; it is not claimed by fixtures alone.

**Deliverables:** protocol/error/state contract, compatibility inventory and version matrix, upgrade/recovery procedure, preserved legacy receipts, transition/pending-obligation evidence.  
**Exit:** ControlReady and StateCompatible must precede W13a. Live acceptance evidence remains separately tracked until its scenarios execute.

### W04 — Source-backed environmental adapters and isolated effects

**Requirements:** DAT-01..06, DAT-09; DEP-03..07; ENV-01..07; PKG-09; FIN-07.  
**Prerequisite:** W01 registry and W02a schemas/provisional source and configuration descriptors. W04 shall not require W02b CoverageValidated; its implementations are prerequisites for that validation.

1. Extend the existing market/reference/calendar/session/composition adapters to cover actual enabled consumers, including qualified ES/VX/required option universes, histories, prices, subscriptions, epochs, sessions and point-in-time discovery.
2. Bind every enabled job's source/read/write/publication/provider effect to verified data or run-owned destinations. Keep unsupported behavior a blocker; do not fake a healthy provider or suppress a job.
3. Validate stream identity, source order/gaps and related-source consistency; preserve event/receive/availability/known-at distinctions and normal no-event coverage rules.
4. Supply the normal parameter/catalog/assignment/financial setup APIs with authored data. Distinguish normal business seed imports from prohibited seeded final decisions/receipts.
5. Audit actual capability/source/destination access, rejecting undeclared behavior even if the registry had reported complete coverage.

**Deliverables:** required historical API/effect implementations, coverage/access receipts, normal import/publication evidence.  
**Exit:** AT-01..03 demonstrate the dependency closure, offline behavior, quiet subscription and explicit unsupported/source-failure semantics. No claim of exercising every enabled option strategy follows merely from supplying its data.

### W05 — Ordering, causal scheduling and normalized comparison

**Requirements:** TIM-01..08; RDY-03, RDY-07; DAT-03, DAT-07..08; RES-06.  
**Prerequisite:** W01 timer/clock inventory and W04 source contracts.

1. Bind each supported .NET/Rust service/DI container to the same declared run clock/generation through existing seams.
2. Implement the exact independent-root total key with phase before within-phase priority. Preserve causal descendants, zero-latency responses, tracked yielded dependencies and normal deadline equality.
3. Retain event ordering/completion traces, physical stall diagnostics and bounded queues. UI delivery and physical I/O scheduling cannot acknowledge/choose trading progress.
4. Implement role-based one-to-one ID normalization and exact/toleranced field comparators from pinned assertion profiles. Preserve raw evidence; do not normalize away a trade, price, fee or relationship difference.

**Deliverables:** ordering trace, clock/capability receipts, normalized comparison and field differences.  
**Exit:** AT-03/AT-05/AT-10 cover conflicting same-time priorities, causal children/future waits, source/cut boundaries, money exactness and material-difference rejection. Shared ordering incompatibility is raised rather than patched inside strategy code.

### W13 — Owned build, compatibility and package promotion gates

**Requirements:** PAR-01, PAR-04, PAR-06..09; PKG-02; CTL-02, CTL-06, CTL-11..15; ENV-01..07; RES-01..02; EVD-01..04.  
**Owner:** Harness build/package integration work, with reference identity from W00/W01 and control-state compatibility from W03b.  
**Prerequisites:** Stage-specific gates in the dependency table. This work package is deliberately placed before W06 in execution order.

1. Produce the explicit runtime package inventory: controller/host, launcher, worker, replay/native adapters and dependencies, runtime versions, configuration/schema/codec/API versions, artifact locations and consumed source/evaluator/runner identities. Map the launcher's actual discovery paths to those artifacts rather than relying on a successful build.
2. Build future harness components into private versioned output, referencing accepted application dependencies. Do not implicitly rebuild/overwrite the dirty Core/domain/native/common UI source tree. Compare reference hashes and resolved dependency paths before and after packaging; a necessary shared artifact replacement is a PAR-06/PAR-08 blocker/new-reference decision.
3. Verify the controller/launcher/worker and native protocol/schema compatibility matrix, W03b upgrade/legacy-operation lookup path, package manifests and expected failure on mixed/unknown versions. Do not use an old launcher/controller with an unverified new worker or silently reuse an arbitrary installed binary.
4. Bind package configuration to isolated resources, capabilities and explicit runtime/native paths; validate ownership/fencing, no operational fallback, resource enforcement owners and required data/schema references. Preserve previous versioned packages/evidence. Promotion/rollback changes an explicit harness package pointer only, never application/financial state.
5. Generate `runtime-package-manifest.json` with hashes/version/ABI/configuration relationships and a reference-preservation/compatibility receipt. Smoke/contract checks are identified by their actual scope; they are not a successful full application lifecycle.

**W13a BootstrapPackageReady:** accepted application reference, compatible control-state path, implemented required source/clock contracts, CoverageValidated first case and enforceable early supervision are packaged and checked before W06. Any startup probe uses this exact labelled candidate; no startup is permitted merely because schemas or timeout values exist.

**W13b FinalCandidateFrozen:** after W06 and implementation readiness of verifier/results/UI/orchestration, package the complete candidate and review the eight-case demand union before freezing. Include worker/controller/launcher/native dependencies, runtime scripts/evaluators, schemas/registry/ordering/metrics versions and accepted application/UI identities in the execution identity. Revalidate changed packaging dependencies and reference preservation; the first actual full startup/trading/visual acceptance on this candidate occurs in W11. Earlier bootstrap evidence is retained with its own identity and cannot be relabelled final-build proof.

**Deliverables:** build/source-to-artifact/dependency inventory, compatibility/version matrix, promotion/rollback procedure, bootstrap/final candidate manifests, reference hashes and package checks.  
**Exit:** W13a is required before W06; W13b is required before W11. Both are package readiness gates, not evidence of completed trading acceptance. Runtime blockers remain blockers.

### W06 — Full reference preparation and first Ready proof

**Requirements:** PAR-02..06; RDY-01..08; DEP-01..07; DAT-04..08; FIN-07; ENV-03..07.  
**Prerequisite:** W02b CoverageValidated, W03a ControlReady, W03b StateCompatible, W04/W05 required contracts implemented, W10a SupervisionReady, W13a BootstrapPackageReady and applicable startup/clock blockers resolved. The bootstrap package is labelled with its own artifact identity; this is not a final happy-lifecycle claim.

1. Replace harness-only workload narrowing with normal reference service activation through proven composition seams. Include ordinary workflow input preparation for required horizons and actual parameter/selection/composition readiness.
2. Initialize fresh isolated resources and financial state through ordinary owners; bind normal emulator/single-actor authority without importing earlier case identities.
3. Calculate pre-roll coverage, drive normal preparation sources/timers and retain a readiness vector at the admission cut. Verify no initialization orders or trade postings and no withheld stale ITI later released as fresh.
4. Exercise first-five-minute-input readiness with and without the needed completed bar. Diagnose exhausted input/cycles/physical stalls precisely.
5. Preserve compatible history reuse and fresh business/import identities. Record any normal in-session warming semantics and keep shared admission defects visible as BLOCK-02.

**Deliverables:** actual full-profile startup/readiness/coverage/access receipts and fresh-state/history evidence.  
**Exit:** AT-04/AT-05 prove ordinary preparation progresses and all required consumers are ready at the correct cut. Do not advance to a happy lifecycle merely because the process/worker is alive.

### W07 — Independent workflow, submission and financial verifier

**Requirements:** FIN-01..10; AST-01..11; EVD-01..05; CTL-07..08, CTL-14.  
**Prerequisite:** W02b frozen assertions and W03 final-cut semantics; source-role/evaluator implementation can begin with W02a contracts and original/fixture evidence. W06 supplies startup integration context, not a prior profitable lifecycle.

1. Implement the bounded typed assertion evaluator outside the trading process. Keep expectation creation separate from observed-output collection.
2. Audit all produced/admitted/filtered ITI events, roles, exact assignments and resulting workflow/stage histories. Match allowed No Trade codes and evidence, not merely nonempty reason strings.
3. Authenticate committed reservation/outcome/receipt and broker order relationships; distinguish risk approval, submitted, filled/open and closed. Reject wrong owner/hash, duplicates and unrelated/extra trades anywhere in the account/run.
4. Reuse original financial/subscription/projection reconciliation and collections, extending them without replacing the authoritative ledger. Verify expected quantity/side/exit/prices/costs/cash, flatness, capacity release and grant retirement.
5. Separate attempt outcome, scenario verdict and current qualification validity. Preserve pending final-cut operations and late contradictory facts without rewriting terminal history.

**Deliverables:** signal/workflow audit, independent case proof, normal financial/durability originals and explicit verdict/outcome records.  
**Exit W07i (IntegrationReady):** the evaluator and original collectors pass contract/fixture checks for risk-approval-only success, foreign/missing witnesses, configuration-error No Trade, extra trades and incorrect economics. Existing originals may be fixtures only with their actual scope disclosed. **AcceptanceComplete** for live submission/lifecycle evidence is recorded by W11 for Morning Bull and W12 for the matrix/regressions; W07i does not require those runs in advance.

### W08 — Retained result projections and arithmetic

**Requirements:** OUT-01..09; FIN-07..08; PKG-06..07; RES-04..05; EVD-03.  
**Prerequisite:** W02 metrics profile and W07i source-role/evaluator contracts with verified originals or labelled projection fixtures. An actual new profitable lifecycle is not a prerequisite for implementation.

1. Reuse existing result publisher/read models, implementing any missing harness-owned read-only projections for progress, summary, trades/fills, decisions, data/performance and settlement/details.
2. Pin trade/period/Long-Short grouping and exact gross/net/fee/cash arithmetic. Keep break-even/empty denominators, units and opening exposure classification explicit.
3. Define qualified realized/marked equity and period high-watermark calculations from authoritative valuation facts. Unknown marks stay unavailable, not zero.
4. Validate detail-to-total reconciliation with read-only multi-period/multi-trade projection fixtures and the actual first lifecycle. Such fixtures do not claim an expanded multi-trade application replay.

**Deliverables:** required result-view contract, metrics profile, source-linked result pages and independent arithmetic comparisons.  
**Exit W08i (IntegrationReady):** AT-13 projection/contract fixtures cover fields/periods/sides, missing marks, partial results and generation filtering. The actual first-lifecycle detail-to-total comparison is an acceptance obligation closed in W11, not a prerequisite for starting it. A common UI unable to render required views remains a presentation blocker.

### W09 — Normal UI publication delivery and native verification

**Requirements:** UI-01..13; OUT-01..09; EVD-03; ENV-03, ENV-07; RES-04..05.  
**Prerequisite:** W01 supported UI seam, W04 source contracts, W06 normal startup publications, and W07i/W08i authoritative comparison contracts/fixtures. Live trade and terminal-submission observations are supplied by W11, not required before it can start.

1. Bind the existing common UI to isolated normal producers/routes through supported configuration. Prefer supplying missing publications over changing rendering or adding backtest-only captions/tooltips.
2. Implement adapters only where needed and prove latest-state, keyed and append semantics. Latest reconnect replaces snapshots; keyed recovery includes removals; append recovery handles identity/order/retention gaps.
3. Close the snapshot/subscribe race through an existing atomic per-owner boundary or bounded subscribe-buffer-snapshot-follow. Bind pages/cursors to owner epoch/generation/cut, avoiding a false cross-store atomic snapshot claim.
4. Provide actual Outlook/ES/VX/calendar/health/workflow/detail/summary and result inputs, preserve normal timestamp/decimal formatting, append status messages and retain last-good data on disconnect/retirement.
5. Compare actual normal tooltips to source evidence. If the common formatter still says only “accepted evidence” for submitted trades, keep BLOCK-03 open; do not repair it in a harness-only alternate formatter.
6. Verify publication fixtures, reconnect/page/owner-replacement races, bounded-buffer overflow and real native views during replay. Record the distinction between negative market/P&L colors and pipeline errors.

**Deliverables:** per-owner delivery/cursor contracts, UI data completeness/formatting evidence and native observations.  
**Exit W09i (IntegrationReady):** publication/formatting/delivery fixtures and supported reference interfaces establish the expected panel and terminal semantics, reconnect and paging behavior. A known formatter/transport blocker must be resolved before W11. Actual native trading/receipt observations close the live acceptance portion in W11/W12. No live profitable replay is required to declare the implementation ready for that integration run.

### W10 — Early supervision, then fixed regression orchestration

**Requirements:** STI-01..07; RES-01..09; CTL-01..15; AST-08..09; PKG-01..04.  
**Prerequisite:** W10a needs W02a resource/profile contracts and W03a control/ownership interfaces; it does not wait for full application startup. W10b needs W03 safe ownership, W04/W05 adapter/trigger capabilities and the strict orchestration schema.

1. Implement a separate orchestrator with the fixed primitive catalog and explicit Before/After trigger edge, target-role validation and finite bounds. Reject arbitrary scripts/actions/foreign processes and any nonempty HappyLifecycle orchestration.
2. Journal action triggers/effects once across controller/observer recovery; a required action that never fires cannot pass coverage.
3. Inject transport loss only at the declared delivery boundary, retaining committed financial facts. Corrupt only disposable validation copies. Test quotas through isolated declared limits/adapters rather than consuming unrelated host resources.
4. Enforce attempt/phase/I/O/no-progress/cleanup budgets, queue item/byte bounds, memory/disk reserves, database pools and observer cadence without disabling enabled features or silently dropping required work.
5. Measure phase/queue/observer/disk/cache counters. Keep reusable preparation construction separately budgeted and reported. Preserve original/partial evidence on failure.

**Stage exits:**

- **W10a SupervisionReady:** implement/enforce total/phase/I/O/no-progress/cleanup budgets, queue item/byte and memory/disk/observer bounds and safe ownership/join. Verify enforcement with controlled isolated fixtures before W06. A profile containing numbers without an enforcing owner is not sufficient. This stage supplies protective guards to every subsequent runtime probe, including bootstrap startup.
- **W10bi IntegrationReady:** implement the bounded fixed primitive catalog, trigger/action journal and supported injection capabilities; pass schema/capability/fixture checks before W13b. Unsupported primitives remain blockers for their required scenarios, not silently skipped actions.
- **W10b AcceptanceComplete:** execute and preserve the applicable AT-08/AT-12/AT-14/AT-15 runtime regressions when their prerequisites exist, using the final candidate where release evidence requires it. The necessary basic Stop/fencing/resource safety proof precedes W06; trade-dependent fault acceptance closes after W11 and before expanding to W12's remaining seven cases, so a discovered implementation defect does not waste the full matrix. Scenario Verdict remains separate from attempt Outcome.

**Deliverables:** enforcement ownership/profile matrix, guard proofs, orchestration/action receipts, metrics and scenario verdicts.  
**Exit:** W10a precedes full startup; W10bi precedes final packaging; outstanding live acceptance is explicit and cannot count as complete merely because implementation is ready. Regression cases remain outside the eight happy matrix.

### W11 — Morning Bull profit full-parity milestone

**Requirements:** All applicable PAR/PKG/DEP/DAT/RDY/TIM/ENV/CTL/FIN/UI/OUT/AST/RES/EVD requirements; happy cases exclude STI fault actions.  
**Prerequisite:** W06 startup acceptance, W07i/W08i/W09i IntegrationReady, W10a SupervisionReady with basic control-safety proof, W10bi implemented, W02c MatrixDemandsReviewed and W13b FinalCandidateFrozen; no blocker affecting the happy claim. Live W07/W08/W09 acceptance is collected here rather than required beforehand. Testing authorization remains a separate prerequisite.

1. Verify the W13b final candidate, resolved Morning Bull case, source/config/registry/metrics hashes, assertions and resource budget. Recheck startup/readiness on this package; an earlier bootstrap-package proof alone is not final-build evidence.
2. Run one actual fresh-state Morning Bull profit attempt through the existing normal application, single actor and emulator. Use the prepared history hit; do not run loss/other strategies until this case passes.
3. Inspect real native UI during replay and retain normal publication evidence. Verify every processed workflow's stage/outcome and every rule-level No Trade against its authored allowed codes.
4. Independently collect/authenticate original submission/open/close/fill/fee/financial/subscription/projection evidence. Require expected normal exit and positive net result with exact expected economics, no extra trades, flatness and join.
5. Fail and preserve the attempt for any parameter/configuration error, missing required feature, misleading submission presentation, unknown financial outcome, incomplete evidence or unjoined worker. Diagnose the data/adapter/reference cause before the next attempt.

**Deliverables:** first complete parity case proof, native UI observation, retained originals and measured physical phase baseline.  
**Exit:** One Morning Bull profit Passed attempt and Passed scenario, closing its actual W07/W08/W09 acceptance obligations. Retain a per-requirement ledger of remaining matrix/regression coverage; implementation readiness is not full acceptance. No earlier financial-only, bootstrap-only or partial UI run substitutes for this milestone.

### W12 — Final eight-case matrix, repeat and independent release audit

**Requirements:** AST-05..11; EVD-01..05; PAR-08; DAT-07..08; TIM-07..08; applicable AT-01..15.  
**Prerequisite:** W11 pass on W13b artifacts, W02c demand review and W10b required runtime regressions accepted on that same candidate before executing the remaining seven cases. Other case-specific live acceptance closes during the matrix. No new execution capability or artifact change may be introduced under this package without the invalidation path below.

1. Complete/finalize remaining packages within their W02c-reviewed dependency/source/profile contracts, changing explicit case data only. Validate actual content/coverage with the frozen supported adapters before execution. Reuse compatible immutable history and retain provenance/risk differences. New capability demands return to the responsible work package; they are not patched into the frozen matrix.
2. Execute in order: Morning Bull loss; Morning Bear profit/loss; Afternoon Bull Fade profit/loss; Afternoon Bear Extension profit/loss. Each case starts fresh and must independently pass complete signal/UI/financial/durability/join checks before the next reset.
3. Preserve every attempt and verify original evidence before destructive cleanup. If interrupted, revalidate completed proofs and create new attempts for remaining/failed cases; never resume old trading state under a fresh-state claim.
4. Repeat Morning Bull profit with the same immutable package/final build and new mutable identities. Compare normalized decisions/executions/financial outcomes and history feature content. Verify no historical recalculation on a compatible full hit.
5. Independently audit all eight plus repeat: accepted artifacts unchanged, pairwise disjoint mutable identities, exact source/reference/configuration relationships, metrics/detail totals, no hidden feature suppression, complete originals, scenario/attempt outcomes and blocker/coverage status.
6. Summarize each requirement as Passed, Failed, Blocked or Unexercised with evidence links. Enablement/healthy startup does not count as exercise. Report later fault/partial-fill/options strategy coverage honestly rather than broadening the initial claim.

**Invalidation path:** A changed runtime harness/controller/worker/native/UI/application artifact, evaluator/runner implementation, capability/ordering/metrics schema or shared execution policy returns to the responsible package, compatibility/contract checks and W13b to produce a new final candidate. Repeat startup and Morning Bull profit, then restart the final eight-case matrix and repeat on that same candidate; old attempts remain archived, not combined into a same-build pass. A change only to case inputs/assertions creates a new case/package hash, reruns that case and every dependent case/comparison identified by the immutable dependency graph, and preserves otherwise unaffected proofs only after independent identity checks. A changed shared input package invalidates all its dependent cases. Documentation not consumed by execution does not change candidate identity. Append invalidation decisions/evidence to the ledger; never rewrite old results.

**Deliverables:** `matrix-proof.json`, `case-feature-coverage.json`, normalized repeat comparison, independent release/limitation report, invalidation ledger and final reference checks.  
**Exit:** Eight final-build happy proofs plus repeat and required regression/evidence gates; no unresolved blocker on claimed behavior. Commit/push/deployment remain subject to the applicable user instruction, not implied by completing this plan.

## 4. Specification-to-work traceability

Every numbered specification requirement is assigned below. Multiple packages may contribute, but each requirement has an accountable verification scenario. The ledger shall track individual IDs, not declare a whole family Passed from one broad scenario.

| Requirement IDs | Principal packages | Acceptance scenarios |
| --- | --- | --- |
| PAR-01..09 | W00, W01, W06, W11, W12, W13 | AT-01; reference checks at AT-06/AT-09 |
| PKG-01..09 | W02, W10 | AT-02, AT-13, AT-15 |
| DEP-01..07 | W01, W02, W04, W06, W13 | AT-01..05 |
| DAT-01..09 | W02, W04..06, W12 | AT-02..04, AT-09 |
| RDY-01..08 | W01, W05, W06 | AT-04..05 |
| TIM-01..08 | W05, W06, W12 | AT-03, AT-05, AT-10 |
| ENV-01..07 | W00..04, W06, W12, W13 | AT-01, AT-04, AT-09, AT-14 |
| CTL-01..15 | W03, W07, W10, W13 | AT-08..09, AT-14 |
| FIN-01..10 | W04, W06..08, W11, W12 | AT-06, AT-08, AT-11, AT-13 |
| UI-01..13 | W01, W09, W11, W12 | AT-07..08, AT-12 |
| OUT-01..09 | W08, W09, W11, W12 | AT-13 |
| AST-01..11 | W02, W07, W10..12 | AT-06, AT-09..11, AT-15 |
| STI-01..07 | W02, W03, W10 | AT-15 plus stimulus-backed AT-08/AT-12/AT-14 |
| RES-01..09 | W02..03, W05, W08..13 | AT-05, AT-12 |
| EVD-01..05 | W00, W07..13 | AT-06, AT-08..11 |

## 5. Artifacts and package boundaries

| Artifact | Owner / content |
| --- | --- |
| `reference-baseline.json`, parity/ownership ledger | W00/W01: accepted immutable application identity, effective inputs/services/effects and open blockers. |
| Versioned schemas, registry and resolved case | W01/W02: strict package/dependency/override/unit contracts and normal published configuration. |
| `coverage-report.json`, runtime access audit | W01/W04/W06: all enabled transitive coverage, unsupported paths, readiness and actual accesses. |
| Control journal, pending obligations and action receipts | W03/W10: operation/revision/ownership/terminal/pending financial facts, trigger effects and recovery. |
| Event-order and normalized comparison | W05/W12: causal cut/order/source relationships and explicit field normalization/tolerances. |
| Original evidence plus case proof | W07/W11/W12: exact owning financial/strategy/broker/subscription/projection facts and independent assertions. |
| Result profile/pages and UI evidence | W08/W09: metrics definitions, normal publication/cursor delivery, actual native inspection and coverage. |
| Resource/timing report and matrix | W10/W12: budgets/high-water/observer/cache/disk evidence, eight cases plus repeat, limitations. |

Artifacts carry schema/version, case/attempt/generation, input/reference hashes, original source descriptors and completeness disposition. Preserve compatible existing collector formats where practical; add explicit schema versions rather than silently changing meaning. Runtime credentials/capabilities never enter portable artifacts. Source archives and retained original evidence are not application-state caches.

Build/package output for future harness work is isolated from accepted application artifacts. Verify the packaged strategy/financial/native/UI identities rather than trusting project references or successful compilation. If building the harness necessarily replaces an accepted shared artifact or UI code, resolve that boundary through PAR-06/PAR-08 before qualification.

## 6. Blocker handling and stop conditions

| Issue | Earliest decision gate | Independent work allowed while blocked |
| --- | --- | --- |
| BLOCK-01 Environment-dependent composition / ownership interfaces | W01, before W06 | Schema, input inventory, offline source authoring and controller contract work through supported interfaces. |
| BLOCK-02 Normal readiness/admission race | W01/W06, before W11 | Coverage/pre-roll diagnostics, verifier and result projection work; no masking as No Trade. |
| BLOCK-03 Common UI tooltip/presentation/transport limitations | W01/W09, before UI acceptance/W11 | Real publication/cursor adapters, independent evidence and source data; no alternate renderer to hide the defect. |
| BLOCK-04 Full historical data/API coverage | W01/W04, before W06 | Strict packages, covered adapter capabilities and source authoring; keep missing dependency chain explicit. |
| BLOCK-05 Additional normal clock/timer compatibility | W01/W05, before W06 | Registry/time trace/control work; no silently skipped service or altered deadline. |
| Additional pending-response, action injection or fencing capability | W03/W10, before affected acceptance | Pure contracts/schema/evidence preparation; unsupported stimuli fail preflight and never authorize shared edits. |

For each blocker retain the exact source/call path, required reference behavior, missing input/interface, supported harness attempts, affected requirements/scenarios and smallest separate proposal. Mark whether it is missing data, harness capability, shared-code defect or a scope decision. Do not ask for a broad unspecified application rewrite. Present a concrete proposal for any necessary shared change; no such change is authorized by this documentation task.

Stop the affected qualification on unknown financial outcome, wrong ownership, missing originals, inconsistent source/configuration hashes, unexpected admission/order, unsafe reset, resource bound breach or unexplained UI failure. Preserve existing evidence before a retry. A local successful test does not erase a prior failed attempt or close a blocker on an unexercised path.

## 7. Verification and effort policy

After later authorization, use the smallest meaningful contract/integration check for each changed harness boundary, then the first real Morning Bull milestone. Do not rerun the eight-case matrix until its prerequisites are stable. Scope mock checks as contract tests; real isolated PostgreSQL/NATS/ScyllaDB, normal producers, native execution/market adapters and UI observations remain necessary where the requirement demands them.

The complete attempt budget starts at validation and includes preparation/replay/verification/retention/join, with cleanup reserve and the 86,400-second maximum. Resolve smaller explicit case budgets and finite resource profiles before starting; no automatic deadline extensions. Immutable fixture preparation is a separately reported operation, reused across compatible cases. No forecasted elapsed performance or speedup is claimed before full-parity measurement.

Detailed engineering duration estimates depend on W01's actual compatibility/data gaps. The plan therefore uses evidence-based gates instead of inventing a completion date or assuming all open blockers have harness-only solutions. Baseline timings and resource high-water marks come from W11, then comparable repeated measurements; performance work must retain the reference workload.

## 8. Completion checklist

- Accepted reference and all existing work dispositions are explicit; no application behavior was changed under a harness-only label.
- Every enabled dependency/API/effect has supported data/preparation/readiness or remains a visible blocker; required unknowns cannot pass.
- Cases/configuration/financial settings/execution/assertions are strict immutable data, with complete first-case example and no case-name execution choices.
- Ordering, pending final-cut obligations, control ownership/races and publication-specific snapshot/follow are verified.
- Required result views and source-linked arithmetic are present; actual native UI uses normal captions, values and definitive pipeline/submission semantics.
- Morning Bull profit passes before expanding; all eight final-build lifecycles plus the fresh repeat and required independent regressions/evidence pass with compatible history reuse.
- Matrices distinguish enabled/exercised/unexercised/blocked behavior and keep scenario Verdict separate from attempt Outcome.
- Original facts, failed/partial attempts and unchanged accepted artifact hashes are retained; no premature commit/push/deployment or production-return claim.

Creating or approving this plan does not run these activities. Testing remains stopped and application code remains unchanged until separately instructed.

## 9. Revision 1.1 review closure and acceptance ledger

Each stage records **NotStarted, InProgress, Ready, Blocked or Failed** for implementation readiness, with separate acceptance scenario/requirement results and exact artifact/input identities. Ready does not mean Passed. A work package may be IntegrationReady while its live acceptance remains Pending at W11/W12. A blocker cannot be hidden by declaring the whole package complete.

| Planning gap | Revision 1.1 resolution | Required ledger evidence |
| --- | --- | --- |
| 1 Package/adapters bootstrap cycle | W02a supplies provisional contracts; W04/W05 implement; W02b validates real coverage afterward | Provisional vs supported statuses and capability/coverage fingerprints |
| 2 Live acceptance blocked by its own prerequisites | W07i/W08i/W09i use contracts/fixtures; W11 closes first live financial/results/native acceptance | IntegrationReady records plus separate W11/W12 actual acceptance references |
| 3 Supervision too late | W10a is foundational and required by W13a/W06; W10b supplies later fault orchestration | Enforcing-owner/limit matrix and basic Stop/fencing/resource checks before startup |
| 4 Unowned build/package delivery | W13 owns bootstrap and frozen-final manifests, compatibility, deployment paths and reference preservation | W13a/W13b artifact receipts and source-to-package/ABI/version checks |
| 5 Persisted-control compatibility missing | W03b inventories deployed records and implements versioned compatibility/upgrade/recovery | Legacy operation/receipt/fingerprint fixtures, no duplicate acceptance and preserved original records |
| 6 Later cases can invalidate a frozen build | W02c inspects all eight demands early; W12 has an explicit return/repackage/requalification path | Matrix-demand review and append-only artifact/case dependency invalidation decisions |

Before W06, the ledger must identify the accepted reference, W03b compatibility decision, W02b supported coverage, W10a enforcing owners and W13a exact package. Before W11, it must additionally contain the reviewed eight-case demand matrix, final candidate manifest and implementation-ready verifier/results/UI with no blocker affecting the claim. Before W12 acceptance, every required live/regression obligation is closed on the appropriate final identity and all eight plus repeat meet the specification.

Documentation changes under the present request do not satisfy any runtime gate, authorize source edits/upgrades, promote packages or restart testing.

## 10. Open implementation TODOs

W00/W01 assessment (16 December 2026): [inventory, baseline candidates and compatibility blockers](backtesting-inventories/2026-12-16/w00-w01/W00-W01-Assessment.md). W00 inventory and W01 static inspection are complete; both packages remain **Blocked** for acceptance. No development reference is accepted, no runtime gate is satisfied, and testing remains stopped. The assessment records existing work without adopting or modifying application code.

Development reference recommendation: [DR1 source dispositions and package selection](backtesting-inventories/2026-12-16/development-baseline-recommendation/Development-Baseline-Recommendation.md) selects HEAD `5f41cce587fab9de6b7c5f20750502bebcf20ccf` plus the 18 verified frozen review-snapshot files, rejects three readiness-masking changes and defers 22 UI/harness files. Identity: `DR1-faa42a0360e0`. No existing complete binary set is recommended; a coherent development package and effective-configuration identity remain pending. This is a recommendation, not an applied source change, accepted runtime baseline or authorization to start W02/testing.

Authorized DR1 materialization follow-up: [isolated source, development packages and configuration receipt](backtesting-inventories/2026-12-16/dr1-materialization/DR1-Baseline-Receipt.md). The selected 18 files were frozen at `4e21ea662427327cdbaeb953e363657e8249db69`; clean-build discovery required preserving two existing ignored SystemAdmin readers unchanged, verified against original development PDB checksums. The supplemented source is `9d002d5b56ec58fd5af4730391cb492cd82e1107` on `codex/dr1-baseline`. This closes materialization/package/configuration-capture work only. Runtime qualification and W01 compatibility closure remain separate; testing is stopped and W02 is NotStarted.

W01 DR1 contract assessment: [remaining blockers, exact input demands and adapter contracts](backtesting-inventories/2026-12-16/w01-dr1/W01-DR1-Compatibility-Assessment.md). The dependency/contract inventory records 12 input contracts, 11 adapter contracts and BLOCK-01..07, including a separate common-presentation proposal SP-01. BASE-01 is closed for the static reference. The captured regime default is EmaStack.v1; ordinary multi-frame/global indicator health and ES/VX consumers remain independent requirements. W01 records dependency paths or named blockers, not Supported capabilities or an instantiated runtime graph. No application code, test, build, database access or W02 implementation occurred in this assessment; W02 remains NotStarted.

- [ ] **TODO-HCE-01 — Harness Case Editor.** Add a structured editor within the existing Backtesting Input workspace to create, clone and edit harness case data.
  - Manage configuration/profile references, source datasets, dates, capital/funding, execution settings and expected outcomes; show the resolved effective values and their origins.
  - Show required, supplied, missing and unsupported inputs, with field-level validation and dependency/coverage explanations from the harness backend.
  - Save editable drafts and publish validated, immutable versioned case packages. Edits to an existing published case create a new version; the selected execution version is frozen during a run.
  - Reuse the same schema/resolution/validation services as file-authored cases so the editor cannot bypass backend checks or change strategy behavior.
  - **Dependencies:** W02 case schemas/resolution and backend validation, W03 control contracts, and W09 Backtesting UI integration. Coverage validation uses W02b/W04 capabilities and must distinguish draft/schema validity from execution readiness.
  - **Before implementation:** add explicit editor design/specification requirements and acceptance coverage, place the task in the staged dependency graph, and record its UI artifact/packaging impact under W13 and the qualification invalidation rules.
  - **Acceptance:** a case can be created/cloned/edited, invalid or incomplete data is explained and cannot start a run, a saved package round-trips through the backend unchanged, and active/published versions remain immutable. Development strategy and financial execution code remain unchanged.

This TODO records planned work only. The editor is not implemented; testing remains stopped and no application code change is authorized by recording it.
