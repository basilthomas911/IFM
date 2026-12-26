# Data-driven application backtesting with development parity

**Version:** 1.3  
**Date:** 2026-12-16  
**Status:** Proposed implementation design; not implementation or qualification evidence.  
**Authority:** User direction: run the backtest like development/production, supply required data through the harness, preserve the strategy implementation, and raise any shared-code limitation explicitly. Testing is stopped.

**Revision 1.1:** Sections 17-25 resolve the nine pre-specification review gaps. They refine sections 1-16 and take precedence over ambiguous wording there. The derived [functional specification](Application-Backtesting-Data-Driven-Development-Parity-Specification-v1.md) provides requirement IDs and acceptance scenarios. Both documents are proposed contracts, not evidence that existing runtime blockers have been fixed. This revision changes documentation only.

**Revision 1.2:** Sections 26-32 resolve the seven specification-review gaps and refine earlier contracts. The paired specification is revision 1.1. The [implementation plan](Application-Backtesting-Data-Driven-Development-Parity-Implementation-Plan-v1.md) describes future work only; testing remains stopped and application code changes remain unauthorized.

**Revision 1.3:** Section 33 aligns implementation-plan revision 1.1 with staged validation/readiness, early enforcing supervision, owned packaging and persisted-control compatibility. Its paired specification is revision 1.2. All runtime gates remain unexecuted; documentation approval does not authorize application changes or testing.

## 1. Outcome and scope

An application backtest must run the existing application against an immutable, explicit test data package. The same strategy configuration must select the same workflow code, preparation services, calculations, admission rules, risk management, submission, monitoring, and accounting as the reference development application. The harness replaces environmental inputs and isolates resources; it does not replace trading decisions.

The immediate target is the four configured ES/Daily futures strategies, each with a profitable and losing complete open/close lifecycle. The first qualification is Morning Bull profit. A narrow trade scenario does not authorize disabling other features enabled in the reference application. Their required data must be supplied, or startup must report a specific coverage blocker. Daily, Weekly, Monthly, VX, options, and other services remain enabled wherever the chosen reference configuration enables or requires them. A feature can be enabled without being exercised by a particular case; reports must distinguish those claims.

“Development parity” is the first named reference profile. A production profile must be separately captured and compared; matching development does not establish production qualification. Application backtesting remains distinct from the Research/backtesting engine.

This document amends the [functional specification](Application-Backtesting-System-Specification-v0.1.md), [consolidated design](Application-Backtesting-System-Draft-Design-v0.1.md), and [implementation plan](Application-Backtesting-System-Implementation-Plan-v0.1.md). It supersedes reduced ES/Daily proof assumptions where those assumptions disable reference application behavior. Existing isolation, financial durability, original-evidence, Stop, and deadline requirements remain applicable. Prepared-history reuse follows the later [history reuse design](backtesting-inventories/2026-12-15/prepared-history-reuse.md); a fresh application run need not recalculate unchanged immutable history.

## 2. Non-negotiable implementation boundary

| Area | Requirement |
| --- | --- |
| Strategy and financial implementation | Use an identified, accepted development build. Preserve calculations, eligibility, stage transitions, freshness rules, sizing, submission semantics, exits, and accounting. No case-name conditions, manufactured approvals, or test-only results in these components. |
| Configuration | Use the same published policies and enabled feature settings as the selected reference baseline. Per-case differences are explicit input data, validated through ordinary configuration/publication rules. |
| Harness | Own case loading, source coverage, initial-data preparation, replay scheduling, isolated resources, supervision, observation, and assertions. |
| Environmental adapters | Implement existing interfaces for historical market/reference/calendar inputs, time, transport addressing, and emulator execution. Preserve their observable contracts and normal application consumers. |
| Shared-code limitation | If the existing application cannot run a required feature through supported input/time interfaces, open a documented parity blocker. Do not disable the feature, catch the failure as No Trade, or modify development code under the harness task. |
| Presentation | Reuse the development UI components, formatters, captions, colors, and publication semantics. Backtesting controls and evidence belong in the Backtesting workspace. Shared tooltip improvements require separate approval if they change the reference UI implementation. |

An unchanged source tree alone is insufficient: the service graph, configuration, input contracts, and application binaries must also be identified and compared. A development strategy fix can be proposed separately, qualified in development, and then adopted as a new reference build. It is never an implicit prerequisite hidden inside a test change.

## 3. Verified current gaps

These findings describe the current working tree and inspected run, not a newly approved baseline. Earlier eight-case financial passes cover the exercised route; they do not certify full application/UI parity.

| ID | Verified finding | Required disposition |
| --- | --- | --- |
| GAP-01 | `ReplayApplicationHost` loads base/development JSON, then changes configuration and service registrations. It installs `ApplicationAnalyticsScope.ForEsDailyReplay`. | Produce a complete resolved configuration and service-graph difference report. Replace workload restrictions with reference-profile behavior. |
| GAP-02 | `ApplicationAnalyticsScope` omits daily bars and VX, selects Daily, and excludes `WorkflowInputPreparationService`. Development enables `PublishAnalysisUpdates`. | Supply the required data and activate ordinary preparation for every enabled horizon. Do not admit an unprepared workflow. |
| GAP-03 | `RegisterWorkflowServices` conditions assignment enforcement and several registrations on `IsDevelopment()`. A Backtesting host does not automatically get equivalent behavior. | Resolve equivalent composition through existing supported interfaces; otherwise raise BLOCK-01 before implementation. |
| GAP-04 | `ReplayEsDataset`, `ReplayFuturesApplicationServices`, session preparation, and composition preparation are bounded ES-focused implementations. Unimplemented market API methods throw `ReplayNoCoverageException`. | Implement source-backed adapter coverage for the dependency closure of enabled features; fail preflight for unsupported required APIs. |
| GAP-05 | Historical/qualification preparation constructs some strategy definitions, windows, activation, and financial authority in code. `ReplayApplicationPreset` is not a complete reference configuration package. | Move authored values into typed, immutable case/baseline data; execute ordinary validation and publication commands. Retain validation in code. |
| GAP-06 | The inspected Morning Bull run had one Approved workflow and five parameter-readiness stops. An uncommitted shared change maps the exact missing-parameter failure to No Trade. | Exclude/revert that semantic change during a separately authorized implementation step. Missing required configuration must fail readiness or the run, not become a valid trading decision. |
| GAP-07 | Read-only UI adapters originally lacked normal Outlook/console data and use a separate chart publication path. A date-shifted VX display companion supplies price observations, not complete VX analytics. | Supply normal publication inputs and required analytics. Label synthetic sources. Verify the common UI without invented display values. |
| GAP-08 | The shared reason formatter can show “accepted the evidence” for a verified single-actor submission. | Track as a shared presentation defect, BLOCK-03. Financial assertions must use original submission evidence, independently of this text. |

Source locations: [host composition](../../TomasAI.IFM.Application.Backtesting.RunHost/ReplayApplicationHost.cs), [restricted scope](../../TomasAI.IFM.Application.Api.Server.Core/Startup/Application/ApplicationAnalyticsScope.cs), [workflow registration](../../TomasAI.IFM.Application.Api.Server.Core/DependencyInjection/Trading/RegisterWorkflowServices.cs), [input preparation](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Runtime/WorkflowInputPreparationService.cs), [historical preparation](../../TomasAI.IFM.Application.Backtesting.Worker/Preparation/EsDailyHistoricalPreparation.cs), [reason formatter](../../TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/Model/StrategyWorkflowStageReasons.cs).

“Legacy” in those sources identifies an existing general configuration path. It is not evidence that the C# workflow has been replaced by Rust. The harness must exercise whichever existing path the reference configuration selects, including legitimate separate analysis and execution roles.

## 4. Target architecture

```mermaid
flowchart TD
    C[Immutable test case and reference baseline] --> P[Resolve dependencies and validate source coverage]
    P --> I[Create isolated resources and prepare initial data]
    I --> A[Normal application startup and readiness]
    S[Historical or authored source streams] --> E[Replay environmental adapters and business clock]
    E --> A
    A --> W[Unchanged development analytics and strategy workflows]
    W --> X[Normal portfolio single actor and emulator broker]
    X --> F[Normal fills, positions, exits and durable accounting]
    W --> U[Normal UI publications and development presentation]
    F --> U
    W --> V[Independent read-only assertions]
    F --> V
    U --> V
```

The planner observes declared configuration and producer contracts. It does not decide market regime, strategy eligibility, order quantity, trade direction, or the expected result. Assertions never feed back into execution. Scheduling and environmental substitution are harness responsibilities; trade decisions remain application responsibilities.

## 5. Reference baseline and parity report

Before implementing a new replay path, capture an accepted development reference:

- Source revision, local modification inventory, managed/native/UI binary hashes, build configuration, runtime and schema versions.
- Resolved nonsecret configuration, including effective environment-dependent values, startup participants, hosted services, actor/function registrations, timers, subscriptions, and UI publication owners.
- Published parameter/catalog versions and hashes, effective-time rules, portfolio/fund assignments, execution profile, and applicable financial policies.
- Producer capabilities and the horizons/instruments/timeframes required by enabled application features, including features outside the named trade assertion.

Compare replay against that reference before startup. Allowed environmental differences are individually declared: run-owned addresses/paths/principals, historical-provider bindings, replay clock/scheduler bindings, emulator account identity and declared starting financial data, and Backtesting control/diagnostic services. Changes to enabled business behavior are blockers, not environmental exceptions.

Do not set the process environment to Development merely to bypass conditional registration: that can enable operational files and destinations. The reference comparison must prove equivalent behavior while retaining explicit isolated Backtesting ownership. If existing composition cannot express this, BLOCK-01 applies.

## 6. Versioned test package

Introduce a proposed `ApplicationBacktestCase.v1` schema and package loader. Existing source files can remain content-addressed external files; a package need not duplicate large archives.

| Package section | Required contents |
| --- | --- |
| Identity and provenance | Case ID, schema version, description, reference baseline hash, evidence class (`Recorded` or `SyntheticControlled`), and provenance for every transformed source. |
| Feature profile | Reference application profile plus explicit features under test. Enabled services are inherited from that profile; assertions may select a subset without disabling other services. |
| Configuration baseline | Typed published parameter/catalog payloads, dependencies, versions/hashes, assignments, effective dates, startup registry/producer configuration, and supported changes during the case. |
| Time | Exchange value dates, timezone/calendar version, preparation start, source-publication schedule, trading interval, business end, and physical supervision budgets. |
| Source manifest | Role, contract/series, schema, format, path/content ID, byte count/hash, coverage intervals, timestamp semantics, and any verified no-event/no-data coverage. |
| Starting state | Explicit fresh-state recipe, reference data, financial book/account/fund setup, starting capital, limits, assignments, and execution authority. No prior-run order/position/grant identities. |
| Execution model | Existing emulator profile, executable quote rules, margin/funding policies, commission/fees, slippage, response latency, rounding, and freshness settings. Explicit zeros are permitted; hidden defaults are not. |
| Reusable preparation | Content-addressed history/calibration inputs or validated seed artifacts, their producer/version dependencies, causal cutoff, and import validation. |
| Assertions | Expected signal roles, workflow decisions/stage outcomes, submission count and witnesses, fills/exits, P&L/fees/cash, financial durability, and UI observations. |

The schema must reject unknown fields, unresolved references, unsupported adapters, mismatched versions/hashes, ambiguous identities, and incomplete required coverage. Secrets and generated run identities are runtime bindings outside the portable case package. Reject conflicting payloads with the same published identity. The output records every resolved default supplied by an approved versioned profile.

An inheritance mechanism may reuse common reference/source packages, but resolution produces one immutable manifest and a human-readable difference from the reference profile. A case name never selects an alternate execution algorithm. Profit/loss expectations live only in assertions.

## 7. Required data and feature inventory

Generate an exact `required-inputs.json` for each resolved package from active configuration and existing application contracts. The following inventory is mandatory; metric/timeframe details are configuration-dependent, not a fixed minimum sufficient for every profile.

| Consumer | Required input data | Preparation and validation |
| --- | --- | --- |
| Application startup | Feature settings, parameter startup registry/generation, service/actor dependencies, source capabilities, storage schemas and versions | Run normal bootstrap/preparation and retain each participant's readiness result. A process being alive is not strategy readiness. |
| Contract/session authority | ES and required VX/option definitions, provider mappings, roll assignments, expiry/last-trade timestamps, exchange/currency, tick size/multiplier, holidays and session boundaries | Populate normal reference stores and registration owners from verified sources; preserve effective dates and normal rollover rules. |
| Tick/book ingress | Trades, bid/ask prices and sizes, book events where needed, source sequence, event/receive time, stream epoch and subscription state | Deliver through normal market-data contracts; retain ordering and quote-execution witnesses. Missing feed evidence is not a healthy default. |
| Indicator/ITI producers | Historical bars/trades and required warm-up for all configured horizons/timeframes; calculation configuration/version, session context and causal initial state | Execute normal indicator and ITI producers. Preserve warm/valid flags, source identity, bar-close/publication times and freshness. The strategy never receives future history. |
| Regime Discovery | Exact published regime policy and assignment; configured EMA/slope, RSI, ADX/DI, MACD, ATR/baseline, Bollinger, range/breakout/structure, volatility and VX observations | Use the normal snapshot request factory and preparation cache. The EMA-only and composite policies have different dependency sets; the reference configuration chooses the policy. |
| VX analytics and Outlook | Required futures contracts/rolls, prices, history, term-structure inputs and bands, plus ES session/EOD and other enabled Outlook indicator inputs | Run normal analytics/cache/publication owners. A single VX display price or VIX spot substitute cannot satisfy futures analytics requirements. |
| Market Condition | Published assessment profile, completed ATR and applicable baseline, quote/trade observations, feed quality, session calendar, economic events and download/coverage evidence | Prepare the ordinary assessment binding and event-risk cache. “No events” requires authoritative coverage, not an empty table alone. |
| Trade Selection | Published activation, deployment keys, catalog definitions/variants, construction and pipeline policies, portfolio/fund assignments, entry windows, filters and guards | Resolve through normal configuration/catalog readers. Publish complete versioned data before admission; no harness-selected winner. |
| Order Composition | Contract/option universe required by the enabled profile, qualified definitions, pricing policy, subscription/route plans, quote snapshots, and option pricing inputs where used | Use normal preparation and subscriptions. Implement every required historical API method; missing required option coverage must fail preflight even if a futures test does not trade an option. |
| Risk Management | Published sizing/stop/funding policy, coherent financial revision, cash, limits/usage, account/environment binding, authority epoch/lifetime, current composition and assessment | Create initial financial state through ordinary APIs/commands and let the normal risk implementation determine admission and quantity. Preserve expiry and same-revision checks. |
| Portfolio submission | Deployment/grant evidence, reserved capacity, owner/generation, candidate/intent hashes, broker identity and subscription ownership | Obtain real authority and submission receipts. A seeded receipt, fabricated approval, or directly inserted accepted order is prohibited. |
| Position lifecycle | Executable subsequent quotes/trades, normal stop/target/flatten policies, broker order/fill/fee observations, and mark/settlement sources where required | Normal monitors open/close/account for the trade. A full-lifecycle case must close by its configured strategy path, not EOF liquidation. |
| Recovery and durability | Fresh run-owned journals/outboxes/checkpoints and ordinary recovery configuration; scenario-specific interruption data only in recovery tests | Financially material orders/fills/postings remain durable. Expired market intent is not replayed merely to obtain a trade. |
| UI and operational features | Normal workflow/detail/summary, Outlook, ES/VX chart, calendar, console, health and scheduler publications required by the profile | Use normal publication semantics and common rendering. Verify data presence, identity, timestamps, updates and terminal meaning, independently of financial success. |

For every resolved requirement record: producer, consumer, instrument/horizon/timeframe, policy/schema/calculation version, original sources, needed and available intervals, warm-up length, maximum age, effective/known-at times, preparation owner, readiness proof, and blocker if unsatisfied. Include transitive dependencies and source APIs, not only fields read by the final strategy function.

Prefer original market inputs and normal producers for end-to-end tests. A supported validated history seed may accelerate preparation only if it reconstructs the same causal producer state. Directly injecting ITI/regime/selection results is a separately labelled component test and cannot satisfy application end-to-end acceptance.

## 8. Startup, replay and readiness

The successful run phases are `Resolved -> CoverageValidated -> ResourcesPrepared -> BaselineImported -> ApplicationPreparing -> ApplicationReady -> Replaying -> Draining -> Verifying -> Joining -> Terminal`. Outcome, reconciliation, and worker disposition are separate fields; section 19 defines exceptional transitions.

1. Freeze the reference build, resolved case, source hashes and allowed environmental differences.
2. Derive the complete input/service/API dependency inventory. Reject missing required coverage before resetting or starting a worker where practicable.
3. Create fresh isolated stores and initialize normal reference/configuration/financial data through the owning APIs. Reuse verified immutable history only.
4. Start the same enabled application services in the normal preparation/activation order. Bind historical environmental interfaces and the run's common business clock.
5. Publish preparation data at causal times. Wait for actual parameter generation, assignments, indicator warm-up, composition inputs, capital/authority and required subscriptions to become ready.
6. Retain a readiness receipt for every dependency before its first permitted consumer execution. Follow normal development behavior when a feature legitimately warms during the session; do not add blanket strategy suppression or extend freshness windows to hide an admission defect.
7. Admit recorded/authored source events and normal timers. The unchanged application derives ITI signals and workflow decisions.
8. Drain admitted causal work, reconcile original financial/subscription/projection evidence, preserve outputs, and join the worker before another fresh run.

If normal startup can report Ready while a required strategy preparation is unavailable, raise BLOCK-02. A harness preflight can identify incomplete input data; it must not conceal a shared startup/admission race and claim development-equivalent behavior.

## 9. Clock, causality and repeatability

All strategy-facing business time, timers, financial authority lifetimes, freshness checks and source publication use the existing injected run clock/scheduler contracts. Physical startup, I/O, diagnostics and shutdown budgets use physical time and cannot change trading eligibility.

Retain original event time, recorded receive/publication time and a clearly defined replay availability time. Where a historical source lacks receive time, specify a versioned causal availability model and label that limitation. Never replace an old observation's timestamp with the replay clock to make it fresh. Equal-time ordering uses stable source priority/sequence rules declared by the source contract; it must not depend on filesystem enumeration or thread completion.

Advance business time only after the required causal work for the current cut is acknowledged. UI rendering is an observer and cannot acknowledge, block or select a trading outcome. A deterministic replay must not require a workflow result or UI screen to be polled to make progress.

Preflight inventories all active timers and APIs. A business service using an unsupported clock, external provider or unsatisfied callback is a capability blocker. No physical sleep, skipped service or test-only stage result may replace it.

## 10. Fresh state and reusable history

Keep the existing immutable history reuse mechanism where it proves equivalence. Every run owns a fresh database/principal, mutable cache namespace, account ledger, orders/positions, workflow IDs, authority/grant, subscriptions and financial history. Normal import/publication creates fresh business identities even when feature content is reused.

Cache keys must cover original source hashes, parameters, calculation/calendar/schema versions and all dependencies affecting prepared content. Preserve the current conservative assembly fingerprint until a separately reviewed semantic fingerprint proves safe. Report cache hits, misses, calculations and preparation time; never bypass fingerprint validation to save time.

Extend reusable preparation to required additional histories only after proving normal-producer state equivalence. One completed scenario cannot become another scenario's starting trading state. Failed/partial attempts remain preserved; a retry uses new mutable state and can reuse immutable input artifacts.

## 11. Per-signal workflow and trade-state semantics

Create a read-only signal-to-outcome audit. Record each produced ITI identity, event kind, contract/horizon/time, analysis/execution role, assignment/session/policy, normal admission decision, resulting workflow ID(s), stage evidence, terminal reason, submission receipt/order reference and subsequent trade linkage.

The audit must distinguish signals observed from signals admitted by the normal workflow policy. Legitimately filtered or superseded signals retain the actual reason and freshness evidence. It must not force every signal through all five stages or invent a second workflow to satisfy a count. If development legitimately produces separate analysis and trading workflows, preserve both and label their roles. Unexpected duplicate execution is a failure.

| Meaning | Required evidence |
| --- | --- |
| In progress / awaiting preparation or submission | Real current stage and outstanding dependency; no terminal success claim. |
| Explained No Trade | A valid policy/eligibility/admission decision with its inputs, rule and reason. Required configuration/data failures do not qualify. |
| Trading workflow successful / all-green terminal submission | The existing trading path has verified the single actor's committed acceptance/submission evidence for the exact workflow, candidate, authority and order. Risk approval alone is insufficient. |
| Filled / position opened | Actual emulator/broker fill and position facts; distinct from submission acceptance. |
| Position closed | Actual closing order/fill, fees, realized result, released exposure/capacity and reconciled ledger. |
| Initialization/calculation/consistency failure | Retained error with dependency/stage and original diagnostic evidence; fails a happy test. |

The expected valid states are assertions on unchanged behavior, not permission to recolor errors. Missing-parameter statuses discovered in the inspected run must be eliminated by complete preparation or retained as failures. The readiness-to-No-Trade patch cannot be accepted as part of this design.

## 12. UI parity and definitive tooltips

Use the same API application publications and the same native UI models/components as development wherever the existing contracts permit. A transport adapter may carry equivalent publications over an isolated route, but must preserve identity, ordering, revision, append/update semantics, exact decimals, and source/business timestamps.

- Preserve Market Outlook labels, layout, semantic colors, values and normal warming behavior. Read the actual owning publication/cache, not an obsolete storage fallback.
- Display ES/VX history through the normal chart components, timezone conversion, series ordering and selected-session behavior. Keep provenance in Backtesting evidence rather than substituting status captions for market captions.
- Append distinct console messages in order using normal retention limits. Deduplicate repeated delivery by proper event identity; do not replace the console with the latest startup summary. Preserve history across observer refreshes and worker retirement.
- Preserve normal Strategy Updates, Details, Summary, calendar and health displays. Enable the normal publications that feed them; financial success cannot excuse blank required panels.
- An enabled feature with unavailable test data fails coverage qualification. Legitimately optional/missing fields retain the normal development explanation; do not invent values for visual completeness.

Required tooltip evidence includes: Regime Discovery's policy/regime and observed inputs; Market Condition's decisive checks; Trade Selection's chosen candidate or failed eligibility rule; Order Composition's instrument, side, quantity and price basis; Risk Management's sizing/authority decision and verified submission status/reference. Fill/closure are separate states. Do not fabricate a tooltip from the expected test outcome.

If the reference UI lacks these definitive explanations, record BLOCK-03 and propose a shared presentation change separately. Implementing different descriptions or green-state semantics only in backtesting would violate UI parity. Until resolved, independent Backtesting evidence can show actual receipts, but UI-semantic acceptance remains blocked.

## 13. Required implementation changes by component

Proposed new artifact/component names below are design targets, not existing interfaces or delivered features.

| Work item | Components | Change and deliverable |
| --- | --- | --- |
| H01 Reference capture | New harness baseline exporter/comparator | `reference-baseline.json`, binary/source hashes, resolved configuration and service/API/producer inventory. Capture no secrets or current development financial history. |
| H02 Case model | `ReplayApplicationPreset`, `ReplayEsDataset`, input-selection/controller preparation | Add typed versioned case packages, explicit configuration and sources, immutable resolution and content hashes. Preserve old formats only as labelled reduced proof profiles. |
| H03 Dependency planner | Harness preparation + existing parameter/producer contracts | Resolve all enabled transitive requirements into `required-inputs.json` and `coverage-report.json`, including unsupported APIs and known-at coverage. |
| H04 Startup composition | `ReplayApplicationHost`, `ReplayWorkerRun`, reference comparison | Remove harness-only business workload narrowing. Keep only declared environmental substitutions. Identify environment-guarded shared registrations before attempting equivalence. |
| H05 Configuration preparation | `EsDailyHistoricalPreparation`, `ReplaySingleActorQualification`, ordinary parameter/catalog APIs | Replace embedded test policy/window choices with supplied typed baseline data. Publish/import/assign through existing owners, preserving revision/hash checks and authority lifetimes. |
| H06 Workflow preparation | Harness startup coordination + existing `WorkflowInputPreparationService` | Activate normal preparation and required logical schedules for all enabled horizons. Verify actual cache/generation readiness; do not replace the producer with fabricated workflow bindings. |
| H07 Historical market API | `ReplayFuturesApplicationServices`, replay session/composition/reference adapters | Supply source-backed implementations for required ES/VX/options/history/reference APIs and subscriptions; preserve definitions, epochs and normal error behavior. Required unsupported methods fail preflight. |
| H08 Analytics coverage | Replay warm-up/data loading and normal analytics services | Supply daily/intraday and other required horizon history, VX inputs, configured indicator/ITI producers and versioned startup plans. Remove ES-only coverage assumptions from the harness selection. |
| H09 Calendar/environment | Replay calendar/reference adapters | Provide dated events, explicit no-event coverage, exchange sessions and provider availability at causal times. Retain normal validation and assessment logic. |
| H10 Financial/execution setup | Financial baseline recipe, replay execution binding, ordinary financial/portfolio APIs | Data-drive capital, limits, margin, risk and execution costs; establish real account/authority/grant through normal owners. Preserve existing single-actor submission, monitor and accounting. |
| H11 Time/capability support | Replay scheduler/barrier, adapter capability registry | Inventory active owners, prove registration and causal completion, and report shared-code compatibility blockers without silently excluding owners. |
| H12 UI data delivery | Read-only publication/chart/results adapters, Rust backtesting observation/controller boundary | Carry complete normal publication data; remove synthetic status substitutes and preserve append/chart history. Reuse common widgets without backtest-specific decision formatting. |
| H13 Signal audit | New read-only correlation verifier | `signal-workflow-audit.json` covering every observed/admitted signal and all produced workflows; validate roles, terminal reasons and exact receipt linkage. |
| H14 Acceptance/originals | Existing collectors and lifecycle runners | Drive cases from assertions, remove named-case execution branching, verify parity/UI plus financial lifecycle, preserve original evidence before resetting. |
| H15 Efficiency and operation | Existing history reuse, attempt selection, launch/stop/controller | Reuse verified immutable preparation, measure phase timings, preserve failed attempts, join workers and support interrupted test-suite continuation through new fresh attempts. Do not resume an interrupted trading state under a fresh-run claim. |

All shared development source files are read-only implementation dependencies for H01-H15. A finding that requires editing one changes the work classification to an explicit shared-code proposal, not an automatic expansion of this plan.

## 14. Parity blockers and decision rule

| Blocker | Current evidence / investigation | Required resolution before the affected qualification |
| --- | --- | --- |
| BLOCK-01 Environment-dependent composition | Assignment enforcement and startup registrations are guarded by Development environment checks. | Prove an existing supported composition seam can reproduce behavior in isolation. Otherwise specify the smallest shared composition change, its development impact and regression checks for separate approval. |
| BLOCK-02 Startup/admission readiness | Analysis workflows can start while the required prepared parameter generation is absent; replay suppresses its preparation service. | First restore complete harness inputs and ordinary services. If the normal lifecycle still admits incorrectly, identify the shared readiness defect and propose a development fix separately. |
| BLOCK-03 Shared UI semantics | Risk Management's generic completion fallback does not definitively identify verified submission; analysis/trading roles may need clearer presentation. | Keep execution unchanged. Propose a shared presentation-only correction with actual receipt/role evidence and regression checks; adopt a new reference UI after approval. |
| BLOCK-04 Required data/API coverage | Current adapters are ES-focused; the VX companion is display coverage only. Exact additional requirements depend on the baseline. | Supply complete source-backed adapter/data coverage. If a normal consumer cannot accept supported data through its existing interface, document that interface limitation separately. |
| BLOCK-05 Business-clock/service capability | The narrow scope does not certify all enabled development services under replay time. | Inventory and verify each required owner. Unsupported direct wall-clock/provider behavior is a shared compatibility issue, not grounds to skip that feature. |

Each blocker record contains: exact call path, reference behavior, missing input/capability, attempted harness-only solution, why it is insufficient, affected cases/features, proposed ownership, and acceptance evidence. “Raise an issue” initially means this documented review record; creating an external tracker issue or modifying shared code is a separate action. Do not claim an unresolved blocker is fixed or that complete parity is feasible without further shared changes.

## 15. Implementation and qualification sequence

| Phase | Deliverable | Exit gate |
| --- | --- | --- |
| P0 Preserve and classify | Keep current failed/partial evidence; identify the accepted development baseline; classify existing uncommitted changes. | Missing-configuration masking is excluded; no accidental adoption of unrelated development changes. Current runtime tests remain stopped until implementation is authorized. |
| P1 Inventory and blockers | H01/H03 parity and dependency reports, BLOCK-01..05 dispositions, exact input roster. | Every enabled feature has a supported input/preparation path or an explicit unresolved blocker. No reduced workload is called full parity. |
| P2 Data package and adapters | H02/H05/H07/H09 plus source validation and normal publication/import. | Fresh initialization from data works; missing-source/version/hash/coverage cases fail clearly. No strategy decisions are injected. |
| P3 Full reference startup | H04/H06/H08/H10/H11; reuse compatible history. | Same enabled services and policies; required readiness satisfied; no missing-parameter workflow failures; no source beyond the causal cut. |
| P4 UI/verifier integration readiness | H12/H13 implementation and contract/fixture proof; resolve BLOCK-03 as needed. | Supported presentation, publication and assertion contracts are ready for the first live integration run. Actual trading/native acceptance closes during P5, not before it. |
| P5 Morning Bull profit | One complete fresh-state case through the existing pipeline/single actor on the frozen final candidate. | Normal open/close, positive net result, valid workflow/No Trade rules, exact submission/durability evidence and actual UI parity close first-case live acceptance, including P4 obligations. |
| P6 Eight-case matrix | Morning Bull loss, Morning Bear profit/loss, Afternoon Bull Fade profit/loss, Afternoon Bear Extension profit/loss, plus the retained Morning Bull profit case on the final baseline. | All eight pass on the same final accepted binaries, with reused immutable history and fresh trading state. Changes after a case invalidate affected qualification. |
| P7 Reuse and regression | Repeat the first case; independently audit originals and reference hashes/configuration. | Repeated feature content is reused, mutable identities remain disjoint, financial behavior agrees, and reference development artifacts are unchanged. |

Implement incrementally: add one missing data/preparation capability, inspect startup/UI, and recheck the affected boundaries. Do not optimize by removing reference features. Reuse existing isolation, causal replay, original collectors and financial verifiers rather than replacing working foundations.

## 16. Acceptance evidence and definition of done

Each case must retain immutable input/baseline manifests, coverage/parity reports, per-participant readiness, history reuse/fresh-state receipts, original source identities, signal/workflow audit, actual submission/grant/broker/fill evidence, financial/subscription/projection reconciliation, UI publication evidence, native UI observations, worker join, and physical phase timings. Keep capabilities/credentials outside collected evidence.

Required acceptance includes:

- No undeclared difference in enabled business services, published policies, workflow code or trading behavior from the accepted reference.
- No required missing configuration, cold indicator, unsupported API, unknown financial outcome, unexpected red workflow row, or error reclassified as a happy No Trade.
- Every processed workflow has a traceable trigger/role/assignment and valid stage progression; every legitimate No Trade identifies its decisive rule and evidence.
- A green terminal trading workflow is backed by verified submission acceptance. Full lifecycle cases also prove exactly the expected opening and closing fills, fees, exposure release, flatness and reconciled cash/P&L.
- Each of the eight cases uses a new account/book/run/database/authority/operation identity set as appropriate, verified prepared history reuse, and the published financial settings selected in its immutable package. The approved $50,000-per-contract funding rule and any risk-limit differences remain explicit versioned inputs.
- The native UI shows normal development captions/layout/formatting and real updated Outlook, ES/VX charts and appended console entries. A screenshot alone does not prove underlying completeness; source/publication assertions and visual inspection are both required.
- A repeated Morning Bull profit case reuses compatible preparation with zero unnecessary historical recalculations and fresh trading state. Report preparation/replay/observer/collection timings separately; do not invent a performance threshold without a measured baseline.
- Negative coverage/readiness checks fail before trading where applicable. Financial recovery, execution history bounds and interrupted-suite preservation retain their separately required regression evidence.

Definition of done: the data package is sufficient to run the selected reference application features; the harness contains no strategy-outcome shortcuts; all affected blockers are resolved or explicitly limit the claim; all eight final-build lifecycles and their signal/UI/durability checks pass; a repeat proves reuse and fresh state; and a review shows development strategy/financial binaries and behavior were not changed to obtain those results.

Writing this design does not complete these gates, restart testing, revert existing work, commit changes, or push a branch.

## 17. Dependency registry and completeness contract (review gap 1)

H03 uses a versioned **harness-owned capability registry**, not an assumption that dependencies can be inferred completely from reflection or configuration text. Each entry identifies the reference component/type and assembly hash, activation predicate, input/output contracts, configuration selectors, required APIs, producers, subscriptions, timers, preparation owner and readiness predicate. Inputs identify instrument role, horizon/timeframe, schema/calculation version, interval/warm-up rules, freshness, and required versus optional behavior taken from the reference policy. Conditional dependencies include the condition and resulting branches.

Registry entries are maintained alongside harness adapters. Existing application parameter/producer registries are authoritative sources where available; the harness records provenance for additional entries. Reflection and service-graph inspection cross-check registered components but do not constitute proof of semantic completeness. Updating the registry never edits strategy calculations.

Resolution is a fixed-point dependency walk rooted in **every enabled reference component**, including background services and UI publication owners, not merely the strategy named in the case. Every active component and reached API must have a matching entry or a documented infrastructure-only disposition. Unknown components, unclassified optionality, unsupported required APIs, unresolved cycles, and stale registry fingerprints fail preflight with the complete dependency chain.

Dynamic contract selection uses a conservative declared universe, such as eligible expiries and rollover candidates for the run interval. The registry declares how the normal consumer selects from that universe. If the universe cannot be bounded from point-in-time data, report a coverage blocker rather than selecting a convenient instrument. A readiness cycle is resolved only through normal application lifecycle semantics and explicit preparation phases; it is not broken by fabricated readiness.

Retain `dependency-registry.json`, `required-inputs.json`, `coverage-report.json`, and `runtime-capability-audit.json`. The last report records actual component/API/source access and compares it to the resolved plan. An undeclared runtime access fails qualification and preserves its trace. A conditional branch not exercised by a case remains explicitly unexercised; one successful trace does not certify the entire registry. Acceptance includes deliberate removal of a dependency and addition of an unregistered enabled component, both rejected before trading.

## 18. Preparation time advancement and admission protocol (review gap 2)

Separate **provider preparation**, **application preparation**, and **trading admission**. Readiness is evaluated at a named business-time cut and is not permission to wait indefinitely with the clock frozen.

| Phase | Data/time behavior | Trading behavior |
| --- | --- | --- |
| Source validation and initial import | Validate physical files and import eligible reference/history through existing preparation APIs. All content is bounded by its known-at cut. | Normal business activation remains closed. No strategy orders. |
| Application preparation/pre-roll | Deliver required historical/initialization records and run normal preparation services and due logical timers. Advance to the next source/timer needed for readiness, joining the current causal cut first. | Use the reference application's normal initialization/admission controls. No harness-generated approvals, orders or alternate rejection logic. |
| Ready at admission cut | Re-evaluate the full readiness vector, published parameter generation, assignments, warm/valid indicators, subscriptions, composition and financial authority at that cut. Persist evidence. | Open normal trading admission only when the reference contract permits it. |
| Trading replay | Deliver events and timers in the declared order; continuously apply normal freshness, session and readiness rules. | Unchanged workflow decides whether each eligible signal proceeds or ends with a legitimate reason. |

The planner resolves pre-roll start and minimum source coverage from normal producer requirements, including the completed bars needed at the case's first intended trade. It does not shift an entry window or delay an old ITI signal until it becomes convenient. A five-minute indicator that cannot be ready at the requested admission cut requires more causal pre-roll or a valid reference initialization source. If neither is available, fail preparation with the exact missing producer/bar interval.

If the reference application intentionally warms a feature during trading, preserve that behavior and its normal admission rules. A happy case must supply data that satisfies its declared assertions at the intended cut. Required missing-input/configuration errors remain errors. An invalid reference Ready/admission transition is BLOCK-02 and cannot be repaired with a harness-only strategy gate.

At each step, either consume the next permitted source/timer, observe a changed dependency/readiness revision, or terminate with a diagnosed failure. Exhausted input, a dependency cycle, and physical no-progress timeout are distinct reasons. Readiness evidence records the cut, each predicate and producing revision, the next awaited input, and any normal initialization signals and their admission disposition. Warm-up must not create broker orders or financial trade postings.

## 19. Control lifecycle, terminal outcomes and retention (review gap 3)

The controller maintains independent fields:

- `Phase`: the phases in section 8, plus `Stopping` and `RetainingFailure`.
- `Outcome`: `Pending`, `Passed`, `Failed`, or `Stopped`. A timeout/crash is a Failed outcome with a typed reason, not success after cleanup.
- `Reconciliation`: `NotStarted`, `InProgress`, `Reconciled`, `Unreconciled`, or `Incomplete`.
- `WorkerDisposition`: `NotCreated`, `Running`, `Joining`, `Joined`, or `Unjoined`.
- `EvidenceDisposition`: `Pending`, `Complete`, or `Partial`, with immutable artifact descriptors and missing-artifact reasons.

| Trigger | Required transition and behavior |
| --- | --- |
| Validation/coverage failure | Retain failed validation diagnostics, no trading. An accepted attempt becomes Failed with NotCreated worker if applicable; pre-acceptance rejection does not invent an accepted trading attempt. |
| Stop during import/preparation/replay | Stopping; cease new source admission, drain already-admitted causal work within physical bounds, preserve the partial cut, join the worker, then Stopped. Stop is idempotent. |
| Preparation/calculation/data/consistency failure | RetainingFailure; stop new admission, retain original diagnostics and attempt reconciliation of committed financial work, then join. Outcome remains Failed. |
| Physical deadline or no-progress timeout | Failed with its phase, watermark and timeout reason; reserve remaining cleanup time. Never extend trading freshness or inject an exit to finish. |
| Worker/controller crash | Fence the generation and preserve available evidence. Restarting the controller may discover/join the existing attempt and recover control operations; it may not silently restart trading or mark incomplete evidence Passed. |
| Normal EOF | Drain the final admitted causal cut and normal application work due within the declared half-open replay interval. Mark remaining positions with qualified evidence; do not advance beyond the interval to obtain a close or force liquidation. Then verify, retain and join. |
| Happy lifecycle reaches EOF with an unexpected open position | Failed assertion, even if mark-to-market results and accounting reconcile. The expected strategy exit was not demonstrated. |
| Reconciliation or collection failure | Failed qualification, retain partial artifacts and original stores; no reset that would destroy unpreserved financial evidence. |
| Join fails | Failed qualification with Unjoined disposition; block the next Start until ownership is resolved and the old worker cannot mutate state. |

Passed requires all selected assertions, required reconciliation/evidence, and Joined disposition. Stopped never counts as one of the eight completed happy cases. A general non-lifecycle case may pass with explicitly expected open positions and qualified marks; that does not relax the eight full-lifecycle cases.

Duplicate delivery of one Start operation returns the same accepted attempt and never resets twice. A new deliberate Start gets new run identities and fresh mutable state. Live UI endpoints expose only the current generation. Terminal output remains visible until the next accepted Start; preserved exported originals remain outside initialization and are never used as a trading-state snapshot. Interrupted **suite** continuation revalidates already completed originals and starts remaining/retried cases fresh; interrupted **trading-state** resume is outside this design.

## 20. Case schema, override precedence and financial units (review gap 4)

`ApplicationBacktestCase.v1` is a strict UTF-8 JSON document. Its schema and all referenced schemas are versioned/content-addressed. The implementation must deliver their machine-readable definitions and a complete executable Morning Bull example before trading qualification.

| Field | Type and mandatory validation |
| --- | --- |
| `schemaVersion`, `caseId`, `casePurpose` | Exact version 1; stable nonempty ID unique in a matrix; purpose HappyLifecycle, Functional or Regression. IDs select data/assertions only. |
| `reference`, `capabilityRegistry`, `configurationBaseline`, `sources`, `startingState`, `executionProfile`, `assertions`, `resourceProfile` | Required immutable descriptors: logical role, schema ID/version, content ID or package-relative location, positive byte count and lowercase SHA-256. Lists have declared finite bounds. No unresolved latest reference or executable script. |
| `evidenceKind`, `provenance` | Recorded or SyntheticControlled. Source-level classification and transformations are mandatory; any synthetic/approximated input prevents a wholly Recorded claim. |
| `featuresUnderTest` | Explicit component/feature IDs within the reference's enabled set; selection changes assertions, not service activation. |
| `time` | Required calendar/version, IANA timezone, inclusive exchange date range, UTC preparation start/admission/business-end cuts, and interval boundary semantics. Source events use half-open intervals unless an existing contract explicitly differs. |
| `overrides` | Optional finite list of typed operations, each with target identity, old hash/value, new payload/value, units where relevant and reason. Only permitted categories below are accepted. |
| `reusablePreparation` | Optional immutable seed/history descriptors with causal cutoff, producer/version dependencies and equivalence/import proof requirements. |

Resolution order is reference baseline -> explicitly pinned configuration package -> explicit validated overrides -> generated isolated runtime bindings. There is no recursive implicit merging of JSON objects or arrays: replacement targets are identified exactly, lists replace as a whole, and conflicting/duplicate operations fail. The result is one `resolved-case.json` with a field-level origin/difference report. Generated paths, credentials and IDs cannot alter strategy settings. Runtime environment variables cannot override the resolved case.

Permitted overrides cover source datasets, requested dates/intervals, fresh financial starting values, existing versioned emulator models/costs/latency, resource limits, assertions, and explicitly authored parameter/assignment publications through normal validation. Configuration policy differences create a named reference-derived configuration variant; they are not described as identical-policy parity. Component enablement, evaluator choice outside the selected reference configuration, bypassed gates, freshness relaxation and outcome injection cannot be smuggled into generic overrides. Unspecified values come only from a pinned profile and remain visible in resolved output.

Money is exact decimal text with currency and role; prices identify instrument/tick units; quantities are typed whole-contract counts where the product requires them; durations are integer units; ratios declare fraction versus percentage. For the approved one-contract futures cases, distinguish configured test/emulator `marginPerContractUsd = 25000`, `fundingMultiplier = 2`, and required allocated funding of `50000` per contract. The configured amount is not an assertion of an independently sourced exchange margin requirement; section 29 defines that distinction. Funding is neither order notional nor maximum tolerated loss. Risk limits remain separately pinned policy data; the Morning Bull and later approved Bear/afternoon variants must not inherit one another's percentages accidentally. Expected quantity and starting capital are explicit assertions/inputs, not proof that risk accepted the order.

Provide one complete package directory containing the case, baseline/registry, published configuration, reference/calendar data, source manifests, starting-state recipe, execution/resource profiles and assertions. It must resolve and validate offline without inherited profile files or application source edits. The documentation example is not a runnable fixture until every descriptor/hash and source is supplied.

## 21. Independent assertion model and coverage matrix (review gap 5)

The assertion document contains stable assertion IDs, schema/version, case/role/scope selector, expected relation/value/count, source roles, interval, numeric comparator, and failure explanation. It uses a bounded typed declarative vocabulary (`Equals`, `Count`, `ExactlyOnce`, `NoUnexpected`, `LinkedTo`, `BeforeOrAt`, `WithinTolerance`, `Reconciles`, `EventuallyByCut`); it cannot execute code or call trading APIs. Assertion evaluation is read-only and isolated from the application process.

| Assertion family | Authoritative witnesses and required checks |
| --- | --- |
| Input/feature coverage | Resolved registry, verified originals, actual registration/access and readiness receipts; every enabled dependency is accounted for, every requested feature is either exercised or explicitly unexercised. |
| ITI/workflow coverage | Source-produced ITI identity plus ordinary admission/workflow events/projections. Enumerate each event kind under test, analysis/execution role, expected stage progression and allowed terminal rule codes. A nonempty reason string alone cannot establish legitimate No Trade. |
| Submission | Original actor reservation/outcome and broker accepted-order evidence, linked to the same workflow/candidate/hash/owner/grant. Verify source revision and original receipt; risk approval or an application's Passed flag is insufficient. |
| Orders/fills/exits | Expected policy, side, contract, quantity, opening/closing order and fill counts, executed prices/time witnesses and allowed normal exit code. Reject extra orders from any enabled strategy in the account/run, duplicate execution, EOF-forced closes and unexpected partial/unknown outcomes. |
| Financial result | Original emulator/broker fills/fees and normal committed financial sources/read models; exact expected cash/realization/fees and reconciliation by policy, zero unexpected remaining exposure/holds, correct grant retirement. Profit/loss sign supplements these checks; it never replaces them. |
| UI | Normal publication payloads/revisions plus native observation, compared against authoritative workflow/market/financial facts. Check text/state/role semantics, chart/cell coverage, console append and generation isolation. |

Each of the eight case records pins its configuration variant, source path, intended signal/event kinds and eligible time, target policy, expected quantity/side, exact two-order round trip where applicable, normal exit reason, expected financial amounts/comparators, allowed rule-level No Trade outcomes, and absence of additional trades. Expected amounts are authored independently from fixture economics and execution rules; do not copy the observed result into an expectation automatically. Every changed expectation is a reviewed input change.

Create `case-feature-coverage.json` mapping all eight cases and the repeated Morning Bull proof to requirements, signal kinds, stages, indicators/horizons, UI features and durability checks. All reference services stay enabled. A required feature not exercised by these paths needs a separate labelled integration scenario; it cannot be called tested because it started healthy. Initial happy-test acceptance does not certify rejection/partial-fill/recovery/error scenarios; those keep separate regression requirements and coverage status.

## 22. Ordering policy and normalized repeatability (review gap 6)

Pin `ReplayOrdering.v1` in the execution profile. Preserve each source's declared sequence and causal dependencies. Merge independent roots using the total key in section 26, including its mandatory phase ordinal before declared source priority. Source priority is explicit finite data validated against the source contract; unavailable/ambiguous sequencing is a preflight blocker, not an OS scheduling decision.

The single independent-root ordering key and causal-child precedence are defined in section 26. Join a record's transitive due-now causal work before the next independent record. A child requiring a future cut registers/yields normally; it cannot hold the barrier until its own future timer fires. New due-now work drains before advancing beyond T, with finite no-progress bounds. This ordering models environmental delivery only; all existing comparisons, including expiry at equality, remain unchanged. If a required reference component depends on incompatible incidental delivery ordering, record a compatibility blocker rather than alter its decision code.

Record a replay event/order audit with source sequence, available cut, causal parent and completion watermark. Test equality boundaries for bar close/ITI, entry windows, quote expiry, authority expiry and broker responses. UI scheduling and physical I/O completion cannot select ordering.

`BusinessEquivalence.v1` compares normalized outputs from repeated fresh runs. Normalize run IDs, generated workflow/order/grant/operation IDs and source event IDs by their audited causal roles, preserving one-to-one relationships, multiplicity and order. Never normalize away policy, instrument, side/quantity, business/source timestamps, rule/outcome codes, prices, fees, cash, exposure, source offsets or financial transaction relationships. Exclude only listed physical logs/durations/process IDs and environmental bindings.

Money, quantity, tick-aligned execution prices and discrete states compare exactly. Derived floating indicators use a declared per-metric absolute/relative tolerance and producer version in the assertion profile; unspecified tolerance means exact comparison, not a permissive default. No money tolerance or rounding rule may mask a financial discrepancy. Retain raw originals, the normalized result and a field-level difference report.

## 23. Hermetic environment and enabled-feature side effects (review gap 7)

Extend reference capture to all effective configuration inputs: command line, permitted environment variables, application/profile files, operational plan files, user/machine setting lookups, provider endpoints, mutable directories and scheduled jobs. Record nonsecret values or content hashes and precedence. Secrets use named runtime bindings with no credential material in case/evidence files. An undisclosed behavior-changing lookup, including a chart-disable environment flag, fails parity.

For every enabled service/job classify effects as source read, run-owned mutation, publication, external-provider interaction, or physical diagnostic. Bind source reads to validated packages and all mutations/publications to the isolated generation. Backups/capture/output jobs, calendars, option discovery, telemetry and account refresh require explicit supported isolated destinations or environmental adapters with equivalent contracts. Keep the service enabled; unsupported required effects are blockers. No network/live data fallback, live or IBKR Paper order destination, or operational Development resource is permitted.

Validate resolved paths/endpoints/owners before launch and audit actual accesses where supported. An unknown destination is rejected and retained as a failure. If the existing interface/composition cannot enforce the mapping without changing application code, BLOCK-01/04 applies. Local deterministic runtime behavior cannot depend on the current user's previous-run files or current machine date. Stop/join owns the whole process tree and generation resources; stale workers and late messages remain fenced.

## 24. UI delivery, catch-up and display-state contract (review gap 8)

Use the development publication contracts/producers and native presentation as the primary application UI route, bound to isolated transport/endpoints. Read-only HTTP remains suitable for controller/results/evidence and may bridge a normal publication only with a verified contract-equivalence adapter. It cannot substitute a sampled latest snapshot for a lossless append event stream. If existing UI transport configuration cannot select isolated endpoints, raise a presentation/transport compatibility blocker.

The delivery contract classifies each publication as latest-state replacement, keyed revision update, or append event. Each carries generation, source identity and revision/sequence. Reconnect follows the publication-specific snapshot/revision/append contracts in section 32 without issuing Start or any trading command. Preserve append order, deduplicate redelivery by original identity, reject older revisions/generations and clear current-run market/workflow data on a new accepted run. Console lines append within normal UI retention limits; required audit originals persist independently.

A cursor older than retained history returns an explicit gap and resynchronization response. The UI may rebuild latest-state panels and display the normal bounded console, but cannot silently claim complete event history. Acceptance verifies retained console events exactly once/in order and checks full source coverage in the archive. The UI's delivery acknowledgement is not a replay causal-completion acknowledgement.

Charts use bounded cursor pages and point identity, preserve ordered/deduplicated series, Eastern display coordinates and original UTC facts, and retain normal date selection. Page boundaries, reconnect, final rescan and worker retirement cannot drop the visible last-good series. Disconnection/observer failure is visible; it cannot blank a required panel silently or be treated as source market failure.

| Display phase | Allowed state | Qualification consequence |
| --- | --- | --- |
| Preparing | Normal loading/warming/awaiting-current-session text with the actual dependency; incomplete chart/cells permitted | No UI-ready claim yet. Failure to progress within the case budget is diagnosed. |
| Ready/trading | Current-session normal values, captions/colors and chart series for all required sources; optional unavailable fields use the reference explanation | Missing required fields, wrong session/time, unexpected red workflow or substituted captions fail. Legitimate bearish/negative market colors and a losing P&L are not workflow errors. |
| Workflow terminal | Role-aware valid No Trade or verified trading submission, with definitive stage details from real evidence | Missing-parameter No Trade and green approval without submission fail. BLOCK-03 remains open if the common UI cannot express this. |
| Stopped/failed/retired | Retained last-good output explicitly marked partial/historical, with outcome and missing evidence | Never presented as live or as a completed happy lifecycle. |
| Reconnect/new run | Cursor recovery for the same generation; cleared run-specific state for a new generation | No mixed-run rows, stale Outlook or cross-generation chart/console association. Any retained cross-run console lines identify their originating run. |

UI regression evidence includes deterministic publication-contract fixtures, normal rendering/formatting checks, reconnect and pagination tests, and actual native inspection. Any shared formatter/UI defect is proposed separately; no harness-only tooltip rewrite may manufacture parity.

## 25. Requirement authority, budgets and review closure (review gap 9)

Authority order is current user direction -> this design revision and its derived specification -> applicable retained earlier requirements. Historical completion/status statements and runtime/build versions in older documents are evidence for their original scope only, not current execution settings. Resolve a contradiction before implementation; do not choose the easier requirement silently.

| Earlier requirement family | Revision 1.1 disposition | Derived specification / acceptance |
| --- | --- | --- |
| ENV-01..06; RESET-02..07 | Retain isolated stack/resources, exclusive ownership, generation fencing, fresh trading state, current-run UI and preserved immutable originals. Exact build/debug configuration comes from the new reference manifest. | PAR/ENV/DAT; AT-01, AT-04, AT-09 |
| UI-01..09; OUT-01..05 | Retain normal shell placement/input visibility/locking/reconnect/results conventions; add full publication and definitive state requirements. UI layout redesign remains outside scope. | UI/CTL/AST; AT-07, AT-08 |
| DATA-01..06; MD-01..04 | Retain causal source quality, full required API coverage and no live fallback. Pure synthetic happy fixtures are expressly labelled SyntheticControlled; they do not claim recorded historical returns. | DAT/DEP/ENV; AT-02, AT-03 |
| TIME-01..04; MSG-01..07; ORDER-01..04 | Retain shared clock/origin/compatibility/fencing semantics; add explicit preparation progression and pinned ordering/normalization. Shared migrations are not authorized by this harness task. | TIM/RDY/PAR; AT-03, AT-05, AT-10 |
| TRADE-01..06; lifecycle/Stop | Retain normal emulator/order/financial paths, partial results, qualified EOF marks and no forced liquidation. Eight lifecycle cases additionally require their expected normal close. | FIN/CTL/AST; AT-06, AT-08, AT-11 |
| Fresh import and history reuse | Fresh mutable stores/identities/import receipts remain mandatory. Later approved immutable prepared-history reuse supersedes repeated identical recalculation; trading-state reuse remains prohibited. | DAT/CTL; AT-04, AT-09 |
| Earlier full-day work orders | Their elapsed-time ceiling remains; a full-day replay is not substituted for the currently requested eight short happy lifecycles. Research, runtime migration and broad performance work are not added here. | RES/AST; AT-06, AT-12 |

`resourceProfile` supplies finite positive limits for preparation/replay/verification, source and observer I/O, no-progress, cleanup/join, queues/in-flight work, process memory, database pool use, disk/original evidence, pages/response sizes and console retention. Missing/unbounded limits fail resolution. Each stage is constrained by the single physical attempt budget and remaining cleanup reserve; restarting a phase never resets the budget. Maximum total Application validation is **86,400 seconds**, including per-attempt preparation, startup, replay, reconciliation, mandatory retention/verification and coordinated shutdown. Smaller case budgets are required in resolved profiles; cleanup reserve is positive and strictly below the total. Reusable fixture creation is a separately identified operation with its own budget/timing and is never hidden from overall reporting.

Reuse current observer guardrails as the initial diagnostic profile: one chart read at a time, at most two chart database connections, at most 2,048 chart points per response page, and at most one periodic chart read per physical second with missed polls skipped. Current native diagnostic chart retention is at most 16 charts, 64 series, 16,384 points per series, 65,536 points total, 2 MiB plot data and 256 KiB metadata. These are bounded display limits, not permission to discard source or financial evidence. Required views that exceed them need an explicit validated resource profile and supported existing presentation, or a blocker. Preserve common development display retention behavior; do not change shared UI limits as part of harness work.

Queue limits specify both item and byte bounds; required source/financial work is backpressured or the attempt fails visibly, never silently dropped for speed. Current normal intent freshness/supersession rules still apply. Observer work stays read-only and cannot borrow an unbounded writer pool or accumulate polling tasks. Disk preflight accounts for source staging, mutable stores, retained originals, temporary collection/compression/index space and a declared free-space reserve. A low-space/runtime-cap breach stops admission, preserves committed evidence within reserve, and reports the incomplete artifact set. No automatic deletion of original evidence or Docker volumes is authorized.

Report phase wall/CPU/allocation/I/O counters, queue high-water marks, observer impact, disk estimates/actuals and cache hits/misses. Capture the first full-parity measurement as a baseline; no speedup or arbitrary small-runtime target is an acceptance claim. Controlled later comparisons use the same cases/build/settings/observer mode and declared measurement tolerances. They cannot disable reference services to claim improvement.

| Review gap | Resolution in revision 1.1 | Runtime status |
| --- | --- | --- |
| 1 Dependency discovery | Section 17 registry, fixed-point coverage and runtime audit | Proposed; completeness not yet qualified |
| 2 Startup advancement | Section 18 preparation/admission protocol | Proposed; BLOCK-02 investigation remains |
| 3 Failure/Stop lifecycle | Section 19 independent state fields and transitions | Proposed; existing behavior requires comparison |
| 4 Case/override schema | Section 20 strict package and financial units | Proposed; executable schema/example to implement |
| 5 Independent assertions | Section 21 witness model and case-feature matrix | Proposed; all eight must be requalified |
| 6 Determinism | Section 22 explicit ordering and normalization | Proposed; compatibility proof required |
| 7 Hermetic environment | Section 23 complete input/effect mapping | Proposed; BLOCK-01/04/05 remain applicable |
| 8 UI delivery | Section 24 transport/cursor/display contract | Proposed; BLOCK-03 remains applicable |
| 9 Inherited requirements/limits | Section 25 authority, traceability and bounded budgets | Documented; no new runtime or performance result |

Closing the design gaps does not close implementation blockers. Testing remains stopped until separately instructed; this documentation update authorizes no application code changes, deployment, commit or push.

## 26. One total ordering contract (specification-review gap 1)

`ReplayOrdering.v1` orders independent eligible roots by `(availableAtUtc, phaseOrdinal, declaredSourcePriority, sourceSequence, sourceId, recordOrdinal)`. Phase ordinals are fixed: 0 reference/configuration/calendar facts, 1 market records, 2 scheduled broker responses, 3 ordinary scheduled application work/timeouts. Source priority applies only within a phase and cannot override that phase. Source IDs/record ordinals provide stable final tie-breakers. Reject a declaration that contradicts source order or an established causal dependency; do not reorder a source to obtain a favorable price.

Causal children are not independent roots. Execute the parent's normal due-now causal descendants before selecting the next independent root, with their existing message/actor ordering and an audited causal parent. This can include an immediate zero-latency response generated by the current root; it does not move already scheduled independent responses ahead of market roots. A child needing an unadmitted input or later cut registers a tracked deferred dependency and yields rather than blocking the advancement needed to satisfy it. The scheduler preserves that obligation and may not declare it completed merely to advance. Unsupported dependency/ordering contracts remain blockers.

Acceptance supplies the same timestamp to all four phases, intentionally gives a market source a numerically higher priority than a reference source, varies physical delivery order, and checks one identical root order and causal trace. It also covers zero-latency descendants, deferred replies and expiry-at-equality. Existing normal deadline comparisons are unchanged.

## 27. Stop/EOF with outstanding financial operations (specification-review gap 2)

Stop closes admission and captures a final business/source cut; EOF uses the last cut inside the half-open case interval. Drain normal work already due at or before that cut and flush already-established durable effects. Physical cleanup time does not grant later simulated market time. Do not admit later quotes or advance the clock to manufacture a broker acknowledgement, fill, cancellation or strategy close.

| Outstanding state at the final cut | Required disposition |
| --- | --- |
| Broker/financial fact already established at/before the cut but not yet committed/projected | Recover/flush through existing normal durability paths within the physical cleanup budget, retaining original times/identities. |
| Accepted operation has a simulated response due after the cut | Preserve the command, broker identity, scheduled response and last known state as pending. Reconciliation is Incomplete unless the normal owning evidence actually proves a terminal state. No fabricated terminal event. |
| Normal application Stop protocol requests cancellation | Permit only that existing protocol, record its command and actual due-now result at the fixed cut. A later simulated cancellation acknowledgement remains pending. No harness-invented cancellation policy. |
| Unknown acceptance, outstanding exposure or incomplete durable evidence | Retain originals and exact missing obligations; no Passed happy lifecycle. A failure remains Failed; user Stop remains Stopped with explicit incomplete reconciliation/evidence. |

Worker join is independent of financial completion. A joined worker with pending simulated effects does not prove flatness or reconciliation. Subsequent cleanup requires preserved material evidence and resolved worker ownership; pending state cannot be copied into a new fresh case. A separate supported recovery regression may examine the retained attempt, but it cannot be presented as a resumed happy run. If existing APIs cannot expose/preserve these obligations, raise a capability blocker.

## 28. Control requests, concurrency and recovery ownership (specification-review gap 3)

Preserve the existing controller's request-fingerprint conflict protection. Start uses a durable operation ID and canonical resolved request fingerprint: identical redelivery returns the same receipt, while the same ID with different inputs returns Conflict before reset/preparation. Competing Starts are serialized by one controller owner; at most one active attempt is accepted. Mutations identify run/generation and expected revision. Stale/foreign commands fail without affecting the current run. Resolve an identical duplicate operation before revision checks; a new mutation requires the current expected revision. Stop is idempotent; correctly revisioned terminal requests or identical already-stopping redelivery return the applicable existing receipt.

Control operations require the existing scoped capability on the dedicated controller route. Unauthorized calls do not allocate/reset/stop resources or reveal private capabilities. Specify protocol error families for unauthorized, invalid input, unknown operation/run, conflict/stale revision, and unavailable control owner, preserving existing compatible endpoint behavior.

Distinguish stable `(RunId, Generation)`, a recoverable `ControllerOwnershipEpoch`, and the trading admission fence. Controller ownership changes do not silently create a new trading generation. Recovery first acquires exclusive ownership, authenticates process identity/start time and resource markers, closes or verifies admission is closed, then reconciles the same attempt's control journal and actual worker disposition. It may join/recover control; it cannot issue another trading Start. A prior owner cannot retain mutation rights. If no existing seam proves fencing after owner loss, fail recovery and retain evidence as a blocker.

Define races by the durable serialized control transition: Stop accepted before terminal completion produces Stopped; a Stop after terminal completion returns the terminal receipt without rewriting it. A detected mandatory failure before terminal commitment produces Failed and is not masked by a later Stop. Already terminal outcomes are immutable; later discovered contradictory evidence is an appended invalidation of qualification, not rewritten original history. New Start remains blocked by an unjoined old owner or unsafe evidence cleanup.

## 29. Configured funding versus externally sourced margin (specification-review gap 4)

The approved $25,000 is the test/emulator's configured per-contract margin baseline. A factor of two yields $50,000 allocated funding per contract. These values do not assert an exchange's current margin requirement. Use explicit roles for configured margin policy, funding multiplier, allocated funding, available cash, risk/loss limit and notional.

If a reference component requires an independently sourced broker/exchange margin input, provide a separate versioned observation with provider, contract/account scope, currency, effective and known-at times and provenance. Its effect follows the existing policy; the harness neither replaces it with $25,000 nor invents a combination rule. A conflict or insufficient funding is exposed through normal admission. Sources remain offline and point-in-time. Case overrides never silently change approved risk percentages to secure admission.

## 30. Backtesting result views retained from the earlier specification (specification-review gap 5)

Backtesting Output must retain the following read-only views in the existing workspace, in addition to normal development side panels. These are analytical projections of original facts, never a second authoritative ledger or trading input.

| View | Required fields/behavior |
| --- | --- |
| Progress/health | Run/generation, phase/outcome, reset/import/preparation progress, UTC/Eastern time, exchange value date, range progress, actual readiness/errors and worker/evidence status. |
| Summary | Daily, monthly and whole-run periods split Long/Short: trade/win/loss counts, win rate, points, gross gains/losses, gross/net realized P&L, fees/commissions, average win/loss, drawdown, unrealized P&L, open quantity/exposure. |
| Trades/fills | Strategy/contract/legs, side/quantity, entry/exit/fill times/prices, original/revised limits, partials/state, points, commissions/P&L and source-linked drill-down. |
| Decisions | ITI/workflow counts by horizon and role, stage evidence/results, selected/No Trade rules, rejection/error reasons and actual submission linkage. |
| Data/performance | Source/config/coverage/warm-up/gap/freshness status, counts/throughput, business/physical durations, queue/barrier/stage/storage/observer metrics and cache use. |
| Settlement/details | Initial/effective capital, fund allocations, cash/reservations, realized/unrealized totals and commissions, open/unsettled exposure and reconciliations; resolved inputs, code/source/calendar/schema/execution/ordering hashes. |

Pin a versioned result-metrics definition before implementing assertions: trade grouping follows the existing strategy position/financial model, not each leg as a trade; a trade's Long/Short classification follows its opening strategy exposure rather than its closing order side; zero net-realized-result trades after attributed fees are break-even, separately counted. Win rate is wins divided by closed trades including break-even; empty denominators and unavailable marks are N/A. Aggregate exact money under normal rounding, maintain points with instrument/multiplier/quantity units, and never sum unrelated instrument points into a misleading total.

Show realized and marked equity/drawdown as separate, labelled series using qualified known-at marks; specify high-watermark and fee conventions in the pinned metrics profile and reconcile totals to authoritative financial sources. Missing marks yield unavailable affected unrealized/equity/drawdown fields, never zero. Keep gross realized amounts, positive gains, negative losses and fees separate so net is checked exactly under the reference cash policy. Advanced research attribution/statistical claims remain deferred; these basic views are retained requirements, not optional future work.

## 31. Declarative regression orchestration (specification-review gap 6)

Ordinary happy cases have no fault orchestration. Regression cases may reference an optional immutable `orchestrationProfile` descriptor, resolved as data alongside the case but executed by a separate trusted harness orchestrator. It contains purpose, bounded action records, action IDs, owned target roles, allowed trigger, parameters, expected attempt outcome and independent assertion references. It cannot contain commands/scripts, arbitrary code, external targets or changes to strategy calculations/outputs.

Supported primitives are fixed implementations: RequestStop, observer Disconnect/Reconnect, controlled delivery Delay/Duplicate/Drop on a named isolated adapter, TerminateOwnedWorker/Controller, a declared adapter I/O fault, declared run-owned quota exhaustion, and corruption of a disposable validation copy before acceptance. Triggers use a phase transition, source ordinal, business cut or declared adapter boundary; physical elapsed triggers are limited to supervision/outage tests and cannot choose trading eligibility or market values. No trigger reads expected/observed P&L to steer a trade.

Each primitive requires a declared capability, validated owned process/resource identity, finite duration/bounds and a durable one-shot action record. Unknown or unsupported triggers/actions fail before the test; a missing injection seam is a blocker, not permission to edit the development implementation. Lost financial delivery affects an acknowledgement/transport attempt only, not committed financial facts or original evidence. Quota tests use isolated declared quotas/fault adapters, not filling the host disk or exhausting unrelated processes. Preserve canonical sources.

Keep **attempt Outcome** distinct from **scenario Verdict**. A regression that expects a Failed/Stopped attempt passes only when the actual outcome, side effects, recovery/preservation and all assertions match; the attempt retains its Failed/Stopped outcome. A pre-acceptance validation regression may explicitly expect request rejection with no accepted trading attempt: verify the error, absence of trading effects and retained diagnostics instead of manufacturing an attempt record. A happy lifecycle requires a Passed attempt and Passed scenario, with no fault waiver. Include action-trigger/capability tests separately from application lifecycle evidence.

## 32. Publication-specific reconnect and snapshot/follow (specification-review gap 7)

| Publication kind | Reconnect/follow behavior |
| --- | --- |
| Latest-state replacement | Acquire the current owner-epoch snapshot/revision, replace that panel, then accept newer revisions; intermediate replaced values need not be replayed. No append cursor is required. |
| Keyed revision update | Acquire a complete key/revision snapshot at an owner cut and then follow deltas beyond that cut, including normal tombstone/removal semantics or a full replacement if supported by the reference. Missing keys cannot remain stale. |
| Append event | Resume after the last retained owner-epoch sequence, apply original identities exactly once in order and acknowledge delivery independently of replay. Expired cursors explicitly report the gap and supported resynchronization. |

Snapshot-and-follow must close the subscribe/read race per owner: either an existing atomic snapshot/cursor boundary or subscribe-and-buffer before snapshot acquisition with a retained cut, then discard deltas already represented and apply those beyond it. If a normal contract cannot supply an equivalent boundary, record a transport compatibility blocker. Merely reading a snapshot and then subscribing is insufficient. Buffers are bounded; overflow forces explicit resynchronization and prevents a completeness claim.

Use owner-specific epoch/stream/cut/revision tokens, not an invented global atomic cut across PostgreSQL/NATS/hot caches. Fence generation changes and ensure paged snapshots share the same cut/token; an expired/invalid token causes restart/resynchronization, not mixed revisions. Append retention gaps are visible and full originals remain audited independently; a gap in a mandatory happy-test assertion interval fails its completeness assertion. Fault scenarios may explicitly expect the gap without rewriting the attempt's facts.

Acceptance publishes updates during snapshot acquisition, page boundaries, reconnect and owner/generation replacement and proves no unreported missing or duplicate retained update. The common UI presentation remains unchanged; adapter support must be proven or raised as a blocker.

## 33. Staged implementation and qualification identity (implementation-plan review)

The [implementation plan revision 1.1](Application-Backtesting-Data-Driven-Development-Parity-Implementation-Plan-v1.md) owns the detailed dependency graph. The following contracts remove the six identified planning gaps without claiming that application compatibility is solved.

| Concern | Required design decision |
| --- | --- |
| Case/adapters bootstrap | Schema/provisional data resolution precedes adapter implementation. Supported offline coverage validation follows implemented source/API/clock capabilities. Provisional manifests identify Pending capabilities and never permit a full-coverage execution claim. |
| Integration versus acceptance | A verifier, result projection or UI adapter can be IntegrationReady from supported contracts and labelled fixtures. Actual first-case submission, financial/result reconciliation and native UI observations close during Morning Bull profit. A successful lifecycle cannot be its own prerequisite. |
| First full startup protection | Enforcing owners for time, I/O, queue/memory/disk and cleanup/fencing limits must be verified before any full application startup probe. Full fault-orchestration acceptance can follow when its dependencies exist; a populated resource profile alone is insufficient protection. |
| Package ownership | One harness packaging owner delivers compatible controller/launcher/worker/native/runtime/schema identities, actual discovery paths and accepted shared application hashes. A labelled bootstrap package precedes startup; a complete frozen candidate precedes the first happy lifecycle. Earlier bootstrap proof is not relabelled as final-build evidence. |
| Persisted control | Inventory legacy formats/fingerprints/operation IDs and explicitly choose compatible versioned readers/upgrade or isolated versioned storage with legacy operation handling. Preserve original records and test upgrade interruption, pending/unjoined attempts and identical retries without sources. An old operation cannot become a new trading Start after upgrade. Shared-contract changes remain a separate blocker. |
| Matrix demands and invalidation | Inspect all eight cases' dependency/source/configuration/assertion demands before final freeze without executing the other strategies early. A later capability gap returns to its owning package and invalidates affected qualification as specified below. |

Record readiness stage and acceptance status separately with the actual candidate identity. Before startup, require an accepted reference, supported source coverage, control-state compatibility, enforcing supervision and exact bootstrap package. Before the first happy run, additionally require ready verifier/results/UI/orchestration implementations, the eight-case demand review and final candidate identity with no blocker affecting the claim. Required later runtime/regression acceptance must close before final release acceptance.

The packaging manifest binds managed/native dependencies, controller/launcher/worker discovery paths, runtime/API/schema/codec versions, scripts/evaluators, registry/ordering/metrics definitions and accepted application/UI hashes. Mixed/unknown combinations fail closed. Packaging/promotion/rollback use isolated harness locations and never modify financial state or overwrite accepted application artifacts. If ordinary build project references rebuild the shared dirty tree, that build route is not acceptable until reference isolation is proven.

Legacy control upgrade is a control-plane operation, not trading-state recovery. Preserve terminal facts, operation lookup/fingerprint semantics and ownership markers across supported versions. A separate control namespace must either resolve historical operations correctly or reject unsupported legacy requests explicitly; it cannot forget them and execute again. Inability to provide this through existing supported interfaces is a compatibility blocker.

Freeze and retain the dependency graph of case inputs, common packages and execution identities. A runtime artifact/evaluator/runner/schema/registry/ordering/metrics implementation change creates a new final candidate, requires compatibility/contract checks and fresh startup/Morning Bull, then restarts the final eight-case matrix plus repeat on that candidate. Old runs remain original evidence of the old identity. A case-data/assertion-only change requires a new content identity and revalidation/rerun of that case and every dependent case/comparison; unaffected proofs survive only after independent identity checks. Shared input changes propagate to every dependent case. Execution-irrelevant documentation edits do not change candidate identity.

The acceptance ledger is append-only for invalidation/replacement decisions: it distinguishes implementation Ready/Blocked from actual Passed/Failed/Unexercised evidence. It cannot infer Passed from readiness, broad requirement-family mapping or successful packaging. All gates described here are future implementation/verification obligations. Testing remains stopped and no application source change is authorized by this documentation revision.
