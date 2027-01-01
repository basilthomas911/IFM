# SP01 closure against SB1 — compatibility and data/adapter handoff

**Revision:** 1.0. **Reference:** `SB1-a91d0deec37c`.  
**Status:** SP01 static inventory complete with named implementation/qualification dependencies. Ready for SP02 contract authoring when authorized; runtime compatibility is not qualified. SP02 remains NotStarted.  
**Controlling documents:** [specification revision 1.1](../../../ES-Daily-Strategy-Data-Snapshot-Specification-v1.md), [design revision 1.2](../../../ES-Daily-Strategy-Data-Snapshot-Draft-Design-v0.1.md), [implementation plan revision 1.1](../../../ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md).  
**Boundary:** Three subagents inspected actual SB1 workflow, data producers and harness/financial adapters. This assessment changes documentation only. No source/configuration/schema changes, builds, tests, database access, application start, history preparation or SP02 implementation occurred. Development and lifecycle tests remain stopped. DR1 is preserved.

## 1. Exact assessed baseline and what is now closed

Source root is `C:/Users/basil/.codex/worktrees/ifm-snapshot-sb1/ifm`. All source references in this report refer to that checkout unless explicitly labeled historical. Its detached base commit `9d002d5b56ec58fd5af4730391cb492cd82e1107` is not by itself the identity of its selected working sources.

| Evidence | Identity/scope |
|---|---|
| [SB1 baseline receipt](../sb1-materialization/SB1-Baseline-Receipt.md) | Materialized source, compiled packages and provider-level configuration |
| Layered source manifest | SHA-256 `d288d48a6a358dc5245e4c7f26d3b2e445f0f54c085c054c1ba046df8deb1eda`; 19,378 files |
| Complete package manifest | SHA-256 `55358b13cc7df9724cca853eb2b050b5383a76b13703543101685d1230609afb`; fourteen roles / 1,965 file entries |
| Economic implementations | Normal Core and selected infrastructure Core are distinguished; both use the same rebuilt Portfolio. Twenty selected owner copies and four key DLL/PDB bindings were checked in baseline packaging. |
| Effective normal configuration | Nine managed roles and seventeen UI keys captured through actual provider/reader code, with sensitive values redacted. No runtime case/controller epoch/namespace/profile installed. |
| [Fresh preservation verification](preservation-verification.json) | SB1 source19,378/package1,965, DR1 source18,293/package1,161, main62 and old candidate1,168 all hash/size-match; zero errors |

Source selection and static binary attribution are resolved. The readiness-to-NoTrade masking correction is already present in SB1. Neither is still an unresolved source-baseline choice. History-producer admission, new snapshot execution, actual catalog/protection compatibility and runtime qualification remain separate obligations. Earlier candidate component passes are reusable only under their exact source/owner/scope identities.

## 2. Actual call chain and remaining gates

The current receiver establishes `OriginalTriggerId=completed.CommandId`, but still checks `WorkflowStartPolicy.Enabled` and required assignment before dispatch. `EsDailyWorkflowEntry` then requires an Accepted session decision, and workflow startup resolves broker/emulator/account before the five-stage evaluation. That path cannot serve unconditional reporting without adaptation.

The resident session calculator currently advances both native clocks and also decides candidate eligibility/pressure/capacity and marks consumption. Its accepted `EsDailyEntryEvidence` is a committed decision receipt, not an all-input immutable snapshot. The live `EsDailySessionDefinition` contains mutable native/wave/pressure/head/decision/capacity state. Do not pass this object by reference to operators or relabel its accepted result as the new capture contract.

| Surface | Concrete SB1 anchor | Required boundary |
|---|---|---|
| Received completion | `TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Event/FuturesItiSignalGeneratedComplete.cs:156,167,193` | Technical reporting scope/four targets independent of enabled business assignment; retain original identities and times |
| Accepted executable entry | `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyWorkflowEntry.cs:14`; `Command/ExecuteIntrinsicTimeStrategyWorkflow.cs:117–128` | Shared unconditional snapshot entry; financial route absence becomes downstream context/disposition |
| Native/session calculation | `.../EsDaily/Session/EsDailySessionCalculation.cs:82–110,176–226` | Keep detector/measurement mechanics; economic decisions and one-shot group consumption belong to operators |
| Preparation coordinator | `TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailySessionCoordinator.cs:26,31,66` | Prepare independently of active portfolio/guard acceptance; capture preparation absence without suppressing reports |
| Regime input capture | `.../RegimeDiscovery/Realtime/StartRegimeDiscoveryPipeline.cs:73–108` | Consume original typed snapshot, no new provider call/accepted frozen shortcut |
| Market inputs | `.../MarketCondition/Realtime/StartMarketConditionPipeline.cs:34–48`; `Model/MarketConditionAssessmentSnapshotProvider.DailyFutures.cs:24–88` | Original trigger-cut views; current-contract/latest quote/ATR retries followed by Seal are insufficient |
| Selection catalog/commit prerequisite | `.../TradeSelection/StartTradeSelectionPipeline.cs:30–38`; `Model/TradeSelectionEvaluator.cs:201–209` | Use resolved configuration/target facts and explicit group/consumption inputs, not committed Accepted opportunity |

Here `...` denotes `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/`. Paths remain explicit in [data requirements](data-requirements.json) and the [blocker register](compatibility-blockers.json).

## 3. Producer facts that must be available or explicitly absent

Every business field remains value/status/receipt evidence. The table describes data needed by a decision path, never a capture-time completeness/freshness/eligibility validator. `NotObserved` needs a known-through watermark; unavailable context must not become false/zero/NotObserved. Each received technical trigger still attempts four captures and normal five-stage reporting, including outside-window/disabled/missing-data targets.

| Data block | Existing source and exact required additions |
|---|---|
| D01 trigger/cut | Completion preserves UUID/DateTime metadata. Bind original event ns, source epoch, record ordinal and provider sequence separately to `EsDailySourceFrame`; preserve original persisted/receive/availability/capture times and conflicts. Do not substitute handler time. |
| D02 instrument/session | Exact resolved contract, rollover receipt, Daily/session/value date, America/New_York/calendar, target windows, flatten, tick/multiplier/currency and their versions. Historical case contract is data, not a new hardcoded live contract. |
| D03 native event facts | Bull/Bear checkpoint and wave/DC identity/direction, ordinal/ns/price/T/RTH; replacement; **each first .15/.25/half crossing and first extension with observed status, ordinal, ns and actual price**, plus known-through watermark. |
| D04 indicators | Original float EMA20/50/200/ATR14, event/log IDs, cohort/bar-end/published/available times, actual warm/valid/source status and clock/completion proof. Distinguish DC EMA from current ATR. |
| D05 Morning Bull features | Same-clock preceding down-DC, locked T, DC ATR ratio/reversal efficiency/VWAPdistance/RTHreturn, first15 downside, source/formula receipts; explicit mathematical/source absence. |
| D06 monthly guard | Forecast month, prior-six-complete-month roster/fence/lineage, five quantiles, per-feature/downside counts, max source time, algorithm/hash/publication/effectivity/status. |
| D07 H2/pressure | Separate Bull/up and Bear/down prior-session contexts; five expected eligible dates including zero-wave sessions; resolved/failed/severity/receipts; completed recent/baseline bounds, coverage/gaps/activity/efficiency and exact fallback qualification/reason. |
| D08 market evidence | Trigger-cut bid/ask/sizes/spread/trade and record kind, feed generation/continuity, event-calendar coverage, required current ATR, exact configured age/skew/cohort limits. |
| D09 resolved policy/catalog | Target enabled/effective status, policy/bundle hashes, exact deployment/variant/product/capability, regime-to-trade mapping, price/cost/rounding/protection, permissions and target funding/loss/quantity settings. |
| D10 financial observation | Captured cash/funding/exposure/positions/pending state, policy and observed revision/time; authority references only where actually known. Not permanent spending authority. |
| D11 explicit result/group/use | Immutable prior operator results, peer assessments/exclusions, technical group, wave-use context and actual short live compare-and-mark receipt; none mutates opening inputs. |
| D12 later lifecycle observations | Actual opening order/fill/fees/position/protection, later original market/native-extension/clock facts, execution quotes and actual close/accounting receipts. Separate from opening snapshot. |
| D13 evidence/results | Same snapshot identity/content in initial/operator events, exact legal stage decisions/checks/reasons, final group evidence, stream/checkpoint and actual financial links; normal query/UI publication. |
| D14 invocation/clock/effects | Explicit supported profile/version, immutable case/group/context hashes, source/scenario/physical time, deterministic ordering/barriers, allowed effects, fresh-state/preparation recipe and bounded completion/cleanup criteria. |

The machine inventory includes exact fields, consumers, source references and compatibility notes for all fourteen blocks. It is an inventory, **not a new wire schema or SP02 implementation**.

### Missing first-event retention

`Application.Contracts.Trade/.../EsDaily/EsDailySessionContracts.cs:60–76` currently retains DC context, `FirstExtensionObserved`, `MorningConsumed` and `First15DownsideT`, but no exact first-crossing or first-extension tuple. `EsDailyEntryDecision` has signal identity only after candidate construction. Those values cannot establish unconditional facts for every trigger or distinguish a current first event from an earlier missed event.

The producer adapter must preserve exact event facts through the generating ordinal before mutable head advances. A missing historical view is captured unavailable, never reconstructed from the latest head. Genuine publication coverage for both clocks/early crossings remains unqualified. If general ITI completion does not cover a required event, raise the explicit source-contract issue; do not invent a live publication, interpolate or catch up later. Authored supplied-snapshot cases may be explicitly SyntheticControlled; they cannot prove genuine-feed coverage.

### Numeric/status and clock compatibility

`EsDailyFrozenRegime.cs:69–93` is an accepted-entry helper: it validates prerequisites, converts double EMAs to decimal and emits hard-coded warm/valid/available status. It cannot become the unconditional capture path unchanged. Preserve original typed values/bits and actual producer receipts/statuses; generic display projections cannot silently replace decision inputs.

`EsDailyIndicatorReceiptReader.cs:88` rejects published-before-bar-end evidence. Preserve both original clocks and qualify the explicit producer completion/skew contract; do not repeat a naked physical-time gate in capture or delete causality checks to make a case pass. Regime owns DC cohort usability at DC; Market owns current market/current ATR usability at the trigger cut. Morning Bear Selection alone applies ATR>=10.

GuardInput is presently created under strong-EMA/RTH/morning/preceding-wave gates. Exposing measured facts without admission must not change the retained monthly training-sample inclusion rules or native detector semantics. Calibration/filter policy remains an explicit versioned recipe; no new fitting or recalibration per signal.

## 4. Operator ownership and conditional minimums

| Operator | Reads/decides | Excluded work |
|---|---|---|
| Regime | Original time/calendar/target applicability; relevant RTH DC and original DC EMA ordering/status | No accepted-session prerequisite, current EMA replacement or broker/account admission |
| Market | Captured market/feed/event coverage and required current ATR under resolved policy | No guard/H2/strategy ATR cutoff or latest-query retry |
| Selection | Original exact event, target guard/ATR/H2 rules, group resolution, final one-shot use | No accepted-opportunity lookup, future facts or provisional Selected |
| Composition | Selected side/exact contract, pricing/rounding/costs and supported protection instructions | No current-contract substitution, re-selection or fabricated actual fill |
| Risk | Actual pinned target loss/funding/quantity math over captured financial observation; prepare request | No financial entry commit/reservation/authorization before dispatch permission |

Morning Bull requires its measured guard features/five quantiles and Bull/up H2 only on applicable selection paths. Morning Bear requires Bear half-crossing and original signal ATR>=10, with **no guard/H2 veto**. Bull Fade needs Bull/up first extension/H2, explicit Up-wave/Short capability and logical midpoint plus downward executable tick translation. Bear Extension needs Bear/down first extension/H2, original window end, trail15 and actual-fill-minus7.5 target rule. Common current ATR readiness remains only where selected by the real Market profile; do not introduce a new strategy cutoff.

An out-of-window or known-waiting result does not demand unused guard/pressure/account fields. Each normal operator still records its own disposition. Group noncontender proof is sufficient without full unrelated data; unknown potential contenders remain unknown and bounded by the existing live deadline. No sixth economic actor, durable strategy barrier or replay is required.

## 5. Exact adapter handoff and side-effect boundary

Thirteen scoped adapters are inventoried in [adapter-requirements.json](adapter-requirements.json), mapped to the data blocks and implementing packages:

| Adapter | Plan owner | Required compatibility work |
|---|---|---|
| A01 technical ingress | SP03 | Unconditional four-target route and stable technical identities |
| A02 ordered fact/checkpoint | SP03/04 | Exact ordinal-bound source views and first-event retention independent of Accepted/consumed flags |
| A03 typed numeric/status/cohort | SP02/05 | Lossless original types and actual completion/readiness evidence; no ready-flag or cutoff conversion shortcut |
| A04 policy/preparation publication | SP04 | Independent authorized manifests, correct roster/month, cached scalar views; no session activation dependency |
| A05 five snapshot-read ports | SP05 | Actual shared C# stages, one immutable input identity, owned contextual checks, denied fallback reads |
| A06 group/use receipt | SP06 | Assessment → peer resolution → short claim → terminal immutable Selection |
| A07 pre-financial dispatch | SP07 | Shared genuine risk result/request; collector versus real owner before every financial effect |
| A08 actual-fill monitoring | SP12 | New opening evidence/instructions joined to actual fills/fees and later observations without fake legacy Accepted state |
| A09 events/projections/query/UI | SP08/17 | New five-result/group events and three explicit PostgreSQL read models; rebuild has no executable effects |
| A10 versioned snapshot worker | SP02/09 | Real profile mode, payload/context/time/effect pins; no protocol-only or NormalApplication masquerade |
| A11 access/clocks/enforcement | SP09a/b/11 | Required-owner/effect matrix by profile, exact clock map and installed runtime bounds/cleanup |
| A12 source/display integration | SP16/17 | Genuine builder/producer proof separately; declared chart/Outlook observations for UI scope |
| A13 oracle/comparison inputs | SP02/15 | Independent opening facts, later scenario and assertions; layered source/opportunity matching |

**Financial seam:** `RiskManager/Realtime/ExecuteRiskManagement.cs:57–63`, `PreparedPortfolioRisk.cs:46–60` and `ExecuteRiskFinancialHandoff.cs:36,56` expose both prepared `CommitOnceAsync` and reserve/authorize paths. A collector after broker send is too late. Decision-only execution must intercept before **entry commit, reservation and authorization**, collect only the exact prepared request/hash and NotDispatchedByProfile, and create no fake financial receipt or recoverable financial operation.

Preserve actual already-durable financial operations and existing reconciliation under their original owners. `WorkflowPublicationDelivery.cs` financial recovery cannot be disabled wholesale. Rebuilding strategy evidence must not call it to initiate a new entry. This assessment does not add a new broker retry or guaranteed-exit protocol.

**Monitoring seam:** Core `EsDailyPaperOwner.Monitor.cs:153–192` loads legacy proposal/accepted stop evidence before shared monitoring. The new lifecycle adapter needs the immutable opening snapshot and final instructions plus actual fill/fees/position state. Do not manufacture an Accepted old session decision to satisfy this interface. Preserve actual-fill anchoring, native exit semantics and current monitoring mathematics; future financial failure resilience remains separately deferred.

**Audit/query seam:** The specified projections are `trade.es_daily_strategy_signal_state`, `trade.es_daily_strategy_operator_decision` and `trade.es_daily_strategy_selection_group`. Their inputs are the original immutable snapshot-bearing strategy events and actual stage/group results, with separately linked financial receipts. No corresponding new implementation was found in the inspected source; the database itself was not inspected. A projection rebuild may reconstruct committed rows but cannot evaluate a strategy, synthesize missing stages or submit an order. UI completion/green state must retain stage meaning and separate actual submission evidence.

**Worker/access seam:** `WorkerProtocol.V2/WorkerProtocolContracts.cs:8` offers only NormalApplication/ProtocolQualificationOnly. `RunHostV2/Program.cs:21–40` either bypasses application or requires normal preset/sources/history. `CaseAccessComposition.cs:58–68` requires full normal coverage. Add named snapshot modes and profile-specific required-owner/effect inventories; preserve ownership/fencing and normal FeedIntegration qualification. Unsupported modes must fail structurally, never fall back to starting the normal application. A snapshot case does not require implementing every unrelated market API overload.

## 6. Clock, effect and evidence-owner inventory

| Owner/domain | Existing boundary / required qualification |
|---|---|
| Source/native accumulator | Source frame ordinal/EventNs and both native checkpoints; exact immutable view required; actual publication coverage pending |
| Regime/Market applicability/freshness | Original signal/DC/cohort/knowledge cut and pinned calendar/skew policy; no current wall-clock rewrite or latest reads |
| Pipeline/group deadline | Shared declared scenario semantics in isolated tests; actual live expiry retained; source precision and physical processing timing separate |
| Financial authority/grants | Existing actual financial identity/state/expiry; owner-specific mapping required for historical execution, no silent extension or bypass |
| Broker/fill/position monitor | Actual fill receipt precedes fill-bound protection; release the later quote needed to fill before waiting for position establishment; do not introduce a circular barrier |
| Controller/supervisor | Original monotonic physical deadline, cancellation, queue/SDK bytes, DB pools, memory/disk/cleanup/join enforced by actual selected owner |
| Projection/UI | Ordered committed source checkpoints and separate financial-stream positions; no event replay into strategy/broker; query lag/incomplete shown honestly |

Existing ordering/supervision/resource contracts are reusable. Their static presence and matching DLLs do not show runtime installation. SB1's captured harness boundary explicitly has no case/controller epoch/namespace/capability, RuntimeSdkProfileInstalled=false and EffectiveRuntimeCaseConfiguration=NotAllocated_NotQualified. Current database-published assignment/catalog selection is unobserved. Actual current payload/builder support remains Q08.contract work, not inferred from source enum branches.

## 7. Independent Morning Bull profit oracle reuse

The historical independent oracle is retained under the old candidate's `Documents/system/backtesting-inventories/2026-12-17/w01-w02/morning-bull-input-oracle-v3.json`. It is SyntheticControlled/InputDerived_NormalReferenceBound, with ObservedFinancialOutputsRead=false, TradingAuthorized=false and FullLifecycleQualified=false. [Fresh reuse evidence](morning-bull-oracle-reuse.json) confirms all **ten normal-rule source fingerprints match SB1**. This supports independent economic assertions, not runtime/package or new workflow acceptance. Market declared/actual codec is DBN.Mbp10.v3 and descriptor correction is false.

| Scenario component | Retained original fact/assertion |
|---|---|
| Instrument/date | ES20261218, November4 2026; one ES contract, $50/point |
| Opening trigger facts | 14:33:00Z, original record ordinal1407, trade6002.5, bid6002.25/ask6002.5, availability +1µs |
| Later opening executable quote | 14:33:00.020Z, ordinal1408, bid6002/ask6002.25; must not be copied into opening snapshot |
| Exit observation | 14:34:00Z, ordinal1469, price6010.25; expected native-extension condition |
| Later closing quote | 14:34:00.040Z, ordinal1471, bid6010.25/ask6010.5 |
| Independent expected effects | Buy1@6002.25, close−1@6010.25; gross$400, fees$2, net$398; cash50000→50398, final positions0; PLAN.ES_DAILY.NATIVE_EXTENSION |
| Guard derivation | May1–November1 exclusive, 131 sessions/127 eligible/133 observations and retained five exact cutoffs; distinguish this from the old cache's separate133-session accounting |

Preserve original record ordinal and provider sequence separately: quote and trade records can share provider sequence. The oracle admits both .15/.25 branches at the same original event; do not replace explicit guard/crossing facts with that expected acceptance. No current-contract data or today's restored account can replace this fixture's history.

SP02 must distinguish opening snapshot/group inputs, independent chronological execution/monitoring observations, and expected assertions. Do not import expected fill/exit/P&L into input decisions or financial rows. Old preset flags (including full startup/warmup and localDecisionRuntimeEnabled=false) are historical configuration, not a newly qualified snapshot/Development binding. Recheck economic/source compatibility after the shared refactor; the old ten-file match is not a permanent waiver. Raw market/history data was not re-decoded or requalified in this review.

## 8. Stable blocker IDs and qualification ownership

The [ten-ID blocker register](compatibility-blockers.json) retains the earlier SBC identifiers so baseline progress does not erase unresolved work.

These are snapshot-redesign dependencies, not a reopening or renumbering of the historical BLOCK-01–07 detour ledger.

| ID | SB1 disposition | Next owner / qualification |
|---|---|---|
| SBC-01 | Source/static package identity closed; strict prepared-history producer binding open | SP04/SP11; Q08.prepare, relevant research/lifecycle coverage |
| SBC-02 | Publication/assignment/accepted-entry/preparation gates remain | SP03/04/05/07; Q01/Q02.delivery/Q03.core/Q10.strategy |
| SBC-03 | First-event retention/source cuts/publication coverage missing or unqualified | SP03/04/16; Q01/Q02.source/Q04–06/Q13 |
| SBC-04 | Live stage reads, numeric coercion and status shortcut incompatible | SP02/05; Q01/Q03.core/Q11 |
| SBC-05 | Pre-commit/reserve/authorize effect seam required | SP07/12; Q11/Q10.financial/Q14 |
| SBC-06 | Effective four-policy catalog/protection capabilities unqualified | SP05/07/12; Q08.contract/Q14 |
| SBC-07 | Masking correction preserved; new event/group/SQL/UI contracts unimplemented | SP02/06/08/17; Q03.core/UI/Q09 |
| SBC-08 | New profile invocation and profile-scoped access missing | SP02/09/11; Q02.delivery/Q11/Q13/Q15.isolation |
| SBC-09 | SDK/supervision build evidence exists; installed runtime bounds/cleanup pending | SP09a/b/11a; Q10/Q11/Q13/Q15/Q16 |
| SBC-10 | Static package closure complete; new monitoring/lifecycle/feed/UI scope still pending | SP11c/12/13/16/17; Q13/Q14/Q15 and declared UI coverage |

The strict prepared-history loader fingerprints actual Core/calculator/EMA/calendar/contracts assemblies and exact content/accounting. Old numerical feature equality cannot admit a changed producer automatically. Preserve the old cache; after the relevant producer freeze, either prove exact loader compatibility or prepare one separately qualified cache and reuse it. No header rewriting, temporary old-Core substitution or repeated per-test six-month rebuild is authorized.

## 9. SP01 exit and SP02 boundary

SP01's required source-to-field/call-effect maps, owner/clock inventory, exact baseline/configuration references, named blockers, required adapters and qualification fixtures are now recorded. The findings are implementation dependencies of the agreed design, not a new requirement to recover missed strategy entries or add financial resilience. Missing publication coverage/capabilities remain explicit blockers for their affected claims.

SP02 may now author/review exact schemas, source mappings, canonical/typed vectors and independent cases against this handoff when instructed. No schema, snapshot command, worker mode, database table, producer checkpoint or application code was created here. No unresolved field is silently defaulted or claimed available. Supplied-snapshot contract work need not wait for full feed/history startup; genuine source and financial claims still require their independent gates.

Development and lifecycle tests remain stopped. DR1, SB1 and the original checkouts are unchanged. Best-effort realtime evaluation, immutable snapshots and no operational strategy replay remain controlling. **SP02 has not started.**
