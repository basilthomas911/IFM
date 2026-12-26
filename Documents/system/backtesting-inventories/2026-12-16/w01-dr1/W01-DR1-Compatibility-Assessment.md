# W01 against isolated DR1.1 â€” compatibility contract assessment

Reference: `9d002d5b56ec58fd5af4730391cb492cd82e1107` at `C:\Users\basil\.codex\worktrees\ifm-dr1\ifm`. Package manifest: `bcfee99230fbde89feaf52d59e4dcf6a6b239b766c04195e56044ace39943741`. This report uses DR1 source and the captured configuration/catalog cut, not the pending main-worktree UI changes. Testing remains stopped. No builds, host/service construction, database access, application code edits or W02 implementation occurred in this assessment.

## Outcome

The W01 source/contract inventory is complete with named blocked paths. **Harness compatibility is not certified.** The source/package identity blocker is closed for the static baseline; six harness blockers and one shared-presentation blocker remain open (BLOCK-01..07). Every inventoried registration/API/effect has an explicit blocker disposition; the actual conditional runtime graph is not instantiated or assumed complete. W02 remains NotStarted.

W01's exit permits a declared dependency path **or a named blocker**; it does not permit unknown capabilities to become Supported. This delivery supplies contracts and blockers for future W02a authoring, not coverage/readiness or live compatibility acceptance. Dynamic/factory ownership remains BLOCK-06 and must be closed before admitting its affected path.

## Corrected baseline findings

DR1 excludes the rejected configuration-readiness-to-NoTrade masking; FailRegimeDiscovery retains failure semantics. The deferred main-tree ReadRecentNotices/console wiring/VX companion/UI gate changes are not part of this baseline. The active replay host still selects ApplicationAnalyticsScope.ForEsDailyReplay, RequiredFuturesContractSet.ReplayEsDaily and the ES-only market adapter, and disables/replaces features through in-memory overrides. The built development reference uses ordinary preparation and normal ES+VX requirements.

The normal code has two legitimate regime routes: an ES/Daily trading workflow with frozen ES entry evidence, and ordinary analysis/profile-based workflows. In DR1 these share application code. The reduced harness supplies the first route but excludes preparation needed by the latter; the earlier term legacy referred to that profile-based route and did not identify a different historical strategy implementation. Both enabled routes must receive their own required data.

## Remaining blockers and dispositions

| ID | Finding | Disposition | Evidence |
| --- | --- | --- | --- |
| BASE-01 | Source/package identity | ClosedForStaticReference | DR1.1 commit and eleven package roles are attributable; rejected readiness masking is absent. Runtime behavior remains untested. |
| BLOCK-01 | Development-gated assignment and authority | Open_HarnessComposition | RequiresAssignment and ExecuteDevelopmentOpenings are gated by IsDevelopment; normal assignment refresher and paper-owner startup differ under Backtesting. |
| BLOCK-02 | Generation and ordinary input preparation | Open_DataAndPreparation | Replay ApplicationAnalyticsScope explicitly excludes WorkflowInputPreparationService, daily bars/VX and normal regime bundle while PublishAnalysisUpdates remains true in DR1. |
| BLOCK-03 | Definitive submission semantics and native UI delivery | Open_SharedPresentationProposal | DR1 common Risk formatter has no single-actor receipt-specific branch and can say accepted evidence. Backtesting marks Completed as Approved, overwrites sidebar publications and omits normal Outlook publication. |
| BLOCK-04 | ES-only facade and producer coverage | Open_AdaptersAndCoverage | Replay contract validation permits ES economics only; RequiredFuturesContractSet.ReplayEsDaily excludes the two VX contracts. Generated defaults and partial concrete owners leave required operations uncovered. |
| BLOCK-05 | Full-workload scheduling and external effects | Open_ClockAndEffects | Reduced scope omits ordinary timers/jobs. Development startup default provisioning uses DateTime.UtcNow, independent of run clock. |
| BLOCK-06 | Conditional registry and effect completeness | Open_DynamicClosure | ActorRegistry is obtained from SimpleInjector current registrations; repositories and actors depend on loaded assemblies and factories. Source project/owner candidates are inventoried, not instantiated. |
| BLOCK-07 | Case-name behavior and funding/expected-result branches | Open_HarnessDataDrivenContract | ReplaySingleActorQualification selects policy/outcome/pressure semantics by case name and hardcodes margin 25000, two-times funding, one contract, 5 percent risk and 2500 loss budget for selected cases. |

The common tooltip issue is the one confirmed separate shared-presentation proposal, SP-01. W01 does not authorize changing it. In the normal completion path, route.Verify authenticates the receipt before marking a result accepted; the common reason formatter does not express that receipt-specific distinction. No harness-only label or green-state rewrite can repair common UI parity. Environment/clock shared changes are conditional proposals, not assumed necessities: explicit public composition and authored data should be evaluated first.

## Exact data contracts before schemas

The machine-readable roster records required fields, normal consumers, source hashes and readiness conditions. It defines input requirements without implementing W02 schemas or choosing a case's effective policy.

| Input | Required data | Adapter | Admission requirement |
| --- | --- | --- | --- |
| IN-01 | Published configuration | AD-01 | Prepared generations match authored references at logical cut; missing/ambiguous/disabled assignment fails closed |
| IN-02 | Session and contract universe | AD-03 | Normal ESAndVx requirement and exact discovery/refresh semantics; no current-date lookup |
| IN-03 | Executable recorded market events | AD-04 | Causal frame consumes ordered originals; missing data cannot fall back live or masquerade as prices from OHLCV |
| IN-04 | Seed and multi-frame history | AD-05 | EMA200 needs sufficient completed observations per required frame; 133 sessions or six-month duration is not proof. No seed archive is executable tick data. |
| IN-05 | Regime and indicator evidence | AD-06 | EmaStack: Daily->5m, Weekly->4h, Monthly->Daily EMA20/50/200; composite requirements remain separately mandatory, including daily baseline and VXfront. |
| IN-06 | Calendar and event-risk data | AD-07 | Calendar warmed before workflow; no absence-to-no-events conversion and no future revision leakage |
| IN-07 | Strategy selection/composition and conditional options | AD-08 | EsDailyOnly skips workflow composition preparation but does not prove every global chain consumer is disabled; enabled startup/global consumers require closure. |
| IN-08 | ITI and workflow intent | AD-06 | Every processed event has its ordinary outcome; configuration/coverage failures remain failures, not happy NoTrade. |
| IN-09 | Fresh financial authority | AD-09 | Authoritative reservation/receipt/journal records retained; fresh state cannot import restored quarantine or old financial facts. $25000 margin x2 backing is $50000/contract in existing recipe; do not conflate the two fields. |
| IN-10 | Execution and close path | AD-09 | Submitted, accepted, filled, closed, reconciled and retired are separate facts. Verify cash/PnL/margin/fees from original financial sources. |
| IN-11 | Normal UI publications | AD-10 | No polling-line overwrite or status captions replacing graph captions; expose missing coverage; no invented order-submitted state |
| IN-12 | Timers, subscriptions, persistence and effects | AD-11 | Same logical clock for business work; no live provider fallback, production destination or unowned timer. Backups/raw capture cannot simply disappear if enabled. |

### Exact captured development demand

The captured API configuration explicitly selects **EmaStack.v1** (provider origin retained in `normal-development-demand.json`), with analysis updates enabled, ES/Daily-only trading enabled, local decision runtime disabled, and assessment profile `ES.Standard`. The current regime default therefore needs completed EMA20/50/200 on FiveMinutes for Daily, FourHours for Weekly, and Daily for Monthly. The composite classifier is an alternative contract, not an automatic requirement for this default.

That narrower regime request does **not** narrow the whole application's readiness. Normal health audits six intraday frames—15 seconds, 1 minute, 5 minutes, 15 minutes, 1 hour, 4 hours—plus Daily. Its consumers include ADX14/DI, ATR14/baseline, MACD9/12/26, RSI13/14, supported TDI, Bollinger20/baseline and EMA centerline, plus daily EMA and VX term-structure/band evidence. Stored warmup includes Daily as well as the four frames selected by reduced replay, and invokes separate short-frame and VX-band paths. Exact producer/frame conditions and source references are in [normal-development-demand.json](normal-development-demand.json). These normal producers remain required even when a regime calculation asks only for EMA values.

### Concrete captured policy alternatives

The catalog snapshot includes six Published profile-based regime versions. These are candidates, not six simultaneously selected policies:

- `8f216a16-b0f5-27c1-cfe6-1cdcd3b83118` v1 / Daily: FifteenMinutes 2700s required, OneHour 10800s required, FiveMinutes 900s optional, FourHours 43200s optional
- `7db393c3-23b5-3dfc-a7b0-04b813a2cfce` v1 / Weekly: OneHour 10800s required, FourHours 43200s required, FifteenMinutes 2700s optional, Daily 345600s optional
- `39e7782a-edb6-abe9-39f4-7a8076ba6d24` v1 / Monthly: FourHours 43200s required, Daily 345600s required, OneHour 10800s optional
- `01a112f0-78ba-754b-a61d-4631ea7e0542` v2 / Daily: FifteenMinutes 2700s required, OneHour 10800s required, FiveMinutes 900s optional, FourHours 43200s optional
- `01a112ef-e077-7845-9172-fac1c21c10f0` v2 / Weekly: OneHour 10800s required, FourHours 43200s required, FifteenMinutes 2700s optional, Daily 345600s optional
- `01a112ef-e097-766b-9a2f-2764c85ba961` v2 / Monthly: FourHours 43200s required, Daily 345600s required, OneHour 10800s optional

All six captured profiles specify five seconds future-clock skew, three snapshot capture attempts and calculation version `1`; the first three accept signal schema 1, while the v2 alternatives accept schemas 1 and 2. Normal StartRegimeDiscoveryPipeline can reduce capture attempts to one when prepared configuration is installed. The selected calculation policy still matters: EmaStack.v1 requests only the three completed-bar EMAs at 5m/4h/Daily for Daily/Weekly/Monthly respectively; the composite factory enforces its full daily baseline, target evidence and VX front requirements. Its ratio requirement becomes optional only for the explicit Future assignment context. A profile's presence is not a prepared generation or an effective assignment.

The catalog also contains 120 assessment-profile rows and 22 catalog versions (18 Published/four Draft), plus five enabled catalog assignments. Version, scope, temporal validity and the normal resolver must determine selection at the case cut. W01 deliberately does not choose the newest version, manufacture a ParameterRuntime RunId, or treat startup active flags as a globally selected generation. [Captured candidate identities and requirements](published-input-candidates.json).

## Adapter contracts and useful existing seams

| Adapter | Responsibility | Existing seam / required work |
| --- | --- | --- |
| AD-01 | Configuration and generation | Existing typed APIs; harness composition/import implementation required |
| AD-02 | Application startup/composition | Existing public options/services are candidate seams; complete guard equivalence remains blocked |
| AD-03 | Calendar/reference universe | Requires ES/VX-capable historical reference implementation |
| AD-04 | Native input and hot market API | Existing ES native replay is partial; extend data/domain coverage without replacing normal strategy |
| AD-05 | History/seed/Host APIs | Existing seed/session/subscription owners partial; all invoked overload semantics required |
| AD-06 | Normal producers/preparation | Ordinary actors and input preparation; no stage-result injection |
| AD-07 | FMP/calendar imports | File-backed import/calendar seams exist; complete published-time coverage required |
| AD-08 | Selection/composition/options | Conditional demand closure incl global option consumers |
| AD-09 | Financial/broker execution | Normal single-actor owner and durable receipt path retained; fresh explicit inputs |
| AD-10 | UI/status/snapshot-follow | Harness observation can reuse normal publications; shared semantics proposal SP-01 blocks definitive common text |
| AD-11 | Scheduler/effect supervision | Per-owner clock and effect classification required; source candidates are not support proof |

WorkflowInputPreparationService already supports the replay scheduler: zero initial due time, one-second period and independent Daily/Weekly/Monthly preparation. It reads normal profile/catalog/deployment/calendar inputs and publishes normal prepared caches. This is a source-confirmed composition seam, not a need to rewrite workflow calculations. The financial recovery/history fixes remain frozen in DR1 and must serve the same single actor in development and harness.

The API inventory preserves every generated declaration including overload text and the full three partial IMarketDataApi sources. Concrete overrides are locators only. The current replay constructor rejects non-ES economics; setting a VX plot source or returning false for a required VX lookup does not implement normal reference/discovery or term-structure behavior. Optional option methods require proof of consumer absence; EsDailyOnly alone is insufficient to exclude independent global/startup consumers.

## Registry scope, clocks and effects

The eleven package roles reference **72 runtime projects**. The source inventory covers 8851 tracked C# files in mapped development project directories plus six explicit existing-harness source scopes, with 973 registration candidates, 355 owner declarations, 919 clock sites, 8124 possible effect sites and 1156 configuration/environment conditions. Counts are lexical observations, not enabled component counts. The native-host assembly-name alias is resolved to the Rust Host project by the existing DR1 build receipt and PDB source paths, rather than the older same-name prototype. Loaded-factory enablement still remains BLOCK-06. A separate [native boundary inventory](native-boundary-inventory.json) covers first-party Rust/replay/UI boundary and clock sites; the C# counts do not prove native or ABI capability.

Normal IActorRegistry comes from SimpleInjector.GetCurrentRegistrations; open generic actors/repositories depend on loaded assemblies and factories. The registry explicitly binds this unresolved closure to BLOCK-06, including every source candidate. Per-owner effect contracts must cover NATS, storage/projectors/leases, FMP/HTTP, raw capture/recovery, Scheduler tasks/backups and external workers. Redirecting their destinations is an environment binding; deleting an enabled job to make replay pass is not parity. Business due times use one logical clock; physical watchdogs and stop budgets remain physical.

DevelopmentApplicationStartup calls default provisioners with DateTime.UtcNow. Historical cases should carry causally effective publications through supported APIs rather than call that wall-clock provisioner under a false Development identity. If an enabled owner has no equivalent seam, its path remains blocked and requires a separately reviewed shared-clock/composition change.

## Handoff and gate boundaries

W02a may later author provisional schemas from IN-01..12 and AD-01..11, recording Planned/Blocked capabilities honestly. W04 implements historical/API adapters; W05 closes timer/frame ownership; W02b validates actual offline coverage; W06 supplies startup/generation/readiness proof; W09/W11 supply actual common/native UI and lifecycle proof. SP-01 requires a separately reviewed shared-reference decision before definitive common tooltip acceptance. W02c must inspect the union of all eight strategy-case demands before final freeze. None of these stages was started by this review.

Deliverables: [dependency registry](dependency-registry.json), [required inputs](required-inputs.json), [adapter requirements](adapter-requirements.json), [API matrix](api-capability-matrix.json), [source/owner/clock/effect inventory](source-owner-candidates.json), [compatibility proofs](compatibility-proofs.json), [blocker ledger](blocker-ledger.json), [shared-change proposals](shared-change-proposals.json).
