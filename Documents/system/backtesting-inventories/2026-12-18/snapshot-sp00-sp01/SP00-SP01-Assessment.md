# SP00 / SP01 — snapshot redesign inventory and compatibility assessment

**Revision:** 1.0. **Scope:** [snapshot implementation plan revision 1.1](../../../ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md), [specification revision 1.1](../../../ES-Daily-Strategy-Data-Snapshot-Specification-v1.md), design revision 1.2.  
**Status:** SP00 preservation/change inventory recorded; SP01 static compatibility assessment recorded with named blockers. No new candidate/reference or runtime qualification is accepted. SP02 and application implementation have not started.  
**Execution boundary:** Three subagents performed parallel read-only DR1, harness and strategy-seam reviews. No application source/configuration/schema changes, builds, tests, lifecycle replay, database queries/writes, deployment, commit or push occurred. Documentation/evidence files were created. At the user's instruction, the already-running Development manager received its existing graceful shutdown command; subsequent ownership/process checks found no IFM Development or Backtesting application processes. Docker and databases were left alone. See [observed evidence](observed-evidence.json).

Machine-readable outputs: [checkpoint/status and final unchanged-source checks](status.json), [ten-blocker register](compatibility-blockers.json). Final rehash verified all 62 inventoried main and 1,168 candidate pending non-documentation files remained unchanged throughout this assessment; no pending application-file paths were added or removed. The controlling specification/design hashes also remain unchanged.

## 1. Preserved roots and identities

| Root | Observed identity | Meaning |
|---|---|---|
| Main `C:/repos/IFM` | HEAD `5f41cce587fab9de6b7c5f20750502bebcf20ccf`; dirty | Current Development fixes and earlier harness/UI changes; not an attributable new snapshot runtime reference |
| Frozen `C:/Users/basil/.codex/worktrees/ifm-dr1/ifm` | `codex/dr1-baseline`, commit `9d002d5b56ec58fd5af4730391cb492cd82e1107`; reference `DR1-faa42a0360e0`, DR1.1 source supplement | Preserved historical source/package/configuration evidence; its original runtime qualification was NotExecuted |
| Existing candidate `C:/Users/basil/.codex/worktrees/ifm-dr1-blockers/ifm` | `codex/dr1-blocker-resolution`, same base commit `9d002d5b...`; dirty | Substantive W02/W03/W04/W05/W10a/W13 work, including source overlays and private SDK; HEAD alone does not describe its working implementation |

The inspected root directory entries and `C:/repos` were ordinary directories, with no LinkType/Target reported. No worktree was moved, reset, cleaned, rebased or adopted. The current main, frozen DR1 and dirty candidate remain separate. Existing package/control/case resources are excluded from cleanup during this assessment. Original paths/manifests remain their rollback/evidence locations; no deployment pointer was changed.

### Fresh preservation checks

| Check | Result |
|---|---|
| DR1 materialized source manifest | **18,293 / 18,293** files freshly rehashed; zero mismatches, missing files or read errors |
| DR1 development package manifest | **1,161 / 1,161** files across eleven roles freshly rehashed; zero missing/mismatches |
| DR1 package manifest bytes | SHA-256 `bcfee99230fbde89feaf52d59e4dcf6a6b239b766c04195e56044ace39943741` still matches |
| Original pending-source receipt | **43 / 43** original main files still match captured hashes |
| DR1 tracked Git state | Clean under `git status --porcelain=v1 -uno`; the complete materialized-source hash check is the stronger byte-preservation evidence |

Authoritative originals remain in [DR1 materialization evidence](../../2026-12-16/dr1-materialization/DR1-Baseline-Receipt.md), `materialized-source-files.json`, `development-package-manifest.json` and `original-source-before.json`. The initial interrupted full-source attempt was incomplete; a later completed 12-worker streaming rehash verified all entries in 65.1 seconds and supersedes that limitation. Hash checks are fresh read-only verification, not rerun build/component/lifecycle tests and not runtime acceptance.

## 2. Existing change inventory and proposed disposition

| Checkout | Non-documentation pending files | Tracked modified | Untracked | Evidence |
|---|---:|---:|---:|---|
| Main | 62 | 35 | 27 | [full byte inventory](main-source-inventory.json), [Git status](main-git-status.txt) |
| Existing candidate | 1,168 | 91 | 1,077 | [full byte inventory](candidate-source-inventory.json), [Git status](candidate-git-status.txt) |

These counts describe pending non-documentation files, not lines changed or a count of independently designed features. Inventory stores exact working-file lengths/hashes without adopting/reverting contents. Ignored binaries/private source snapshots are outside Git status; selected SDK and DR1 manifests were verified separately. This is not yet a full transitive new-runtime source/package closure.

Among files pending in both checkouts, 17 paths overlap: seven have identical bytes and ten differ. See [overlap hashes](main-candidate-overlap.json). A path absent from that intersection may still exist unchanged/committed in the other checkout; it is not proof of absence. Do not merge either whole working tree blindly.

| Existing change family | Proposed disposition, not a source change |
|---|---|
| Financial recovery, bounded execution history, original/attempt preservation | Preserve. Reuse only after exact-source/component compatibility review; keep financial recovery distinct from prohibited strategy evaluation replay. Earlier tests remain historical evidence. |
| Main startup/indicator/rollover/current-contract route fixes | Preserve separately and reconcile into the intended Development source set. Do not replace the historical November Morning Bull case with today's contract/account state. Their changes can affect Core/history/package identity. |
| Existing candidate ownership, contracts, resource isolation, clock/order and supervision | Reuse infrastructure with explicit new-profile/schema/binding qualification. This is the implementation already in progress, not a separate system to discard. |
| Main `FailRegimeDiscovery.cs` readiness-to-NoTrade branch and corresponding expectations/text | Preserve original bytes/evidence, but **reject that masking behavior for the new candidate**. Missing active-path configuration must remain unavailable. The existing candidate has already removed this branch; preserve that correction rather than reintroducing main's version. Mixed-file edits require hunk-level review later. |
| Main/candidate UI and chart changes | Preserve and reconcile by exact source/package identity. Requalify stage explanations, DateTime, append behavior and independent chart/Outlook coverage. Prior financial passes do not certify UI. |
| Candidate source overlays and SDK selection | Preserve exact revisions/hashes and authority/access hooks. Do not select arbitrary output DLLs or replace the normal NuGet cache/Development SDK with the private fork. New shared candidate source/package closure remains pending. |

**Source-selection boundary:** The existing `ifm-dr1-blockers` worktree is the attributable implementation inventory for harness continuation; main is the source of later Development deltas to review, and DR1 is frozen comparison evidence. No combined source set is yet accepted. SP02 must consume explicit field/type/source decisions; dependent implementation/package acceptance additionally requires the new selected-source/overlay manifest. This report does not authorize broad adoption or code changes.

## 3. Crosswalk of the backtesting work already in progress

Candidate paths below are relative to `C:/Users/basil/.codex/worktrees/ifm-dr1-blockers/ifm`. Recorded prior test counts are retained evidence, not tests run today.

| Existing work | Located evidence/source | Snapshot-plan disposition |
|---|---|---|
| W00/W01 baseline and earlier seven blockers | Main December 16 materialization/W01 receipts; candidate later qualification docs | Preserve dated scope. The main checkpoint is older than the candidate and cannot establish current closure or erase later work. |
| W02 cases/schema/oracle/coverage | `Documents/system/backtesting-inventories/2026-12-17/w01-w02/`; `CaseContracts`, `CaseCoverage.NormalBridge` | Reuse machinery and independent Morning Bull oracle; adapt to exact new snapshot/status/encoding/effect contracts under SP02/SP10. Legacy coverage is not new snapshot acceptance. |
| W02c/W03 controller/worker/legacy handling | `.../w02c-w03/W02c-W03-Implementation-and-Handoff.md`; `CaseControl.*`, `WorkerProtocol.V2` | Reuse ownership/protocol/persistence/receipt logic; requalify profile compatibility and no-strategy-resume semantics under SP09/SP11. |
| Authentic legacy-run inventory | `Documents/system/Application-Backtesting-W03-Actual-Legacy-Inventory-Qualification-v1.md` | Retained inventory records 144 runs, 729 source events, 650 command rows and a pointer; 59 Completed/73 Failed/12 Stopped. It is not fresh database verification or proof that legacy application trading may resume. |
| W04 provisioning/access/retirement/reference/history | `.../2026-12-17/w04/`; `CaseAccess`, `CaseBindings`, `CasePreparation`, `CaseResources`, overlays | Reuse actual infrastructure and owner hooks; requalify new selected owner, case, access-effect and history identities. Normal-feed startup prerequisites belong to FeedIntegration, not all supplied-snapshot cases. |
| W05 scheduling/equivalence | `CaseScheduling`, `CaseEquivalence`; candidate `Application-Backtesting-W05-W10a-Candidate-Qualification-v1.md` | Reuse ordered roots/causal drain and retained raw/normalized evidence. Rebind supplied snapshots, actual clocks and source-priority rules; do not infer internal Rust clock readback from advance acknowledgements. |
| W10a bounds and SDK fork | `CaseSupervision`; `.artifacts/w10a/evidence/nats-sdk-final-source-evidence-closure-v1.json` | Fresh manifest verification supports source/component reuse; aggregate enforcing-owner/runtime SupervisionReady remains unqualified. |
| W13 package/owner selection | `RunHostV2`, `WorkerProtocol.V2`, source/access-reference qualifiers | Reuse packaging/selection infrastructure; produce new SP11a/b/c manifests rather than relabel old outputs accepted. |
| Earlier eight-case happy results/UI attempts | Retained original lifecycle and UI evidence | Historical scopes only. New shared snapshot C# workflow still needs eight fresh actual lifecycles, SP13r and independent UI qualification. |
| Harness Case Editor | Existing TODO-HCE-01 and SP17 TODO | Retain as future versioned case-authoring UI; no implementation in SP00/SP01. |

### SDK and current-case evidence

Fresh read-only SDK closure verification found **4 owner binaries, 365 immutable source files and 12 evidence files** matching their recorded size/hash. Closure manifest SHA-256: `0fac30e29b87cc9e01dbfd45dfdc52f460bd740a1c4c58ea04093bde131bf7d4`. The fork is SDK 3.0.1, upstream `8405853a0b30c16d487755d47d12782ea5379dd8`. Scope is `SourceAndFocusedComponentsQualified`, not runtime qualification.

The saved final SDK fixture records 100,000 escaping deliveries and 100,000 responses in 15.81 seconds; its earlier failed attempt remains preserved. Saved worker and controller component receipts each record 29 passing checks, but explicitly report no normal application start, no full lifecycle and `BootstrapPackageReady=false`. Normal Development uses the original SDK. See [observed receipt fields](observed-evidence.json); no fixture was rerun.

Current candidate case `.artifacts/w05/evidence/profiled-case-schema-v1/schema-ready-receipt.json` reports `CoverageValidated=false`. The handoff `.artifacts/w10a/evidence/w02b-next-gates-v1.md` identifies 121 schema-resolved artifacts and ten Pending components. This is an older data-driven replay case, not a qualified new snapshot-profile case.

## 4. SP01 concrete compatibility blockers

These are blockers against the newly specified architecture, not a claim that all earlier detour fixes failed. `SBC-*` identifiers are local to this assessment and do not renumber the historical BLOCK-01–07 ledger. No runtime graph, current published catalog or live database was queried to fill an evidence gap.

| ID | Confirmed incompatibility / qualification gap | Concrete evidence | Required disposition and plan owner |
|---|---|---|---|
| SBC-01 | No accepted combined source/overlay/reference set; prepared cache has strict older producer binding | Main/candidate hashes differ at ten common pending paths. Candidate handoff pins cache `596b610b...`, producer `85ee96db...`, 133 sessions/58,426,824 rows; current CoreInfraV3 differs. | SP00/01 source disposition, SP04/SP11 history/package identity. Preserve cache. After producer freeze prove exact fingerprint compatibility; otherwise prepare one distinct qualified cache and reuse it. Never rewrite old headers or rebuild per test. |
| SBC-02 | Upstream filters prevent unconditional per-trigger reporting | Main completion receiver `FuturesItiSignalGeneratedComplete.cs:156,190–192` checks Enabled/assignment. Main and candidate `EsDailyWorkflowEntry.cs:14` require accepted decision; workflow entry also resolves broker early. | SP03 shared unconditional command/reporting route; SP04 independent preparation; SP07 late effect boundary. Missing business context becomes captured absence and operator disposition. |
| SBC-03 | Exact both-clock early-crossing/native-source context is not proven by completion schema | Generated-to-complete conversion preserves IDs/time/payload, and trigger is CommandId. Generic completion schema alone does not establish Bull/Bear checkpoints, exact source ordinal or first-event publication coverage. | SP01 source-to-field contract and SP03 adapter; SP16 genuine Q02.source proof. Raise a source-contract change if necessary; no invented trigger/backdate/catch-up. |
| SBC-04 | Operators still fetch configuration/source state instead of a complete immutable input | Regime `StartRegimeDiscoveryPipeline.cs:73–108`, Market `StartMarketConditionPipeline.cs:39`, Selection `StartTradeSelectionPipeline.cs:38`; these inspected files are identical in main/candidate. Selection evaluator `:201–209` still requires committed accepted evidence. | SP02 schemas/numeric/status mappings; SP05 shared rules, explicit result/context and denied fallback reads; SP06 group/one-shot ownership. No legacy accepted-decision shortcut. |
| SBC-05 | Risk path has financial effects before a qualified decision-only boundary | Main Risk `ExecuteRiskManagement.cs:57–63,92–101`; `ExecuteRiskFinancialHandoff.cs` calls ReserveAsync (candidate line36). Existing reserve/fund/authorization phases are financial work. | SP07 shared calculation/handoff seam and nonexecuting collector before reservation/admission; real isolated owner for lifecycle. Do not inject approvals or disable real financial recovery. |
| SBC-06 | Current four-policy effective catalog/protection compatibility not established | Source recognizes policies, but no current payload/builder qualification proves Up-wave/Short Bull Fade, exact midpoint translation, native exits, cash drawdown and actual-fill target support. | SP01 payload/capability inventory; SP05/SP07 actual builder/policy compatibility; SP12/13 real authority/protection proof. Captured financial facts are not spending permission. |
| SBC-07 | New event/result/group/SQL/UI contracts are not qualified implementations | Existing UI/harness results are older shapes; main readiness mask remains, candidate correction exists. New immutable snapshots, five-result/group evidence and explicit PostgreSQL models require versioned implementation. | SP02/WIRE contract artifacts, SP06/08 persistence/projection, SP10 decision truth and SP17 UI. Preserve the candidate mask correction; do not turn unavailability into NoTrade. |
| SBC-08 | New case/owner/access closure and transport composition remain pending | Current 121-artifact case is schema-ready only; ten components Pending. Existing W04 proofs bind earlier owner/reference/case hashes. | SP02/09 new snapshot profile and bindings; SP11a actual selected owner/source/configuration/case/access-effect proof. Broader source requirements stay in FeedIntegration scope instead of blocking supplied snapshots. |
| SBC-09 | SDK components are qualified, but final runtime supervision is not | Saved worker/controller receipts say BootstrapPackageReady=false. Aggregate process/disk/native/DB/queue enforcement and final SDK-binding coverage need exact new runtime evidence. | SP09a enforcing-owner matrix and scoped SDK disposition, SP09b controls/clocks, SP11a package before SP10; do not replace physical deadlines or claim sampler equals OS hard cap. |
| SBC-10 | No frozen new shared/lifecycle package or new integrated acceptance | Old source/component packages differ from selected future Core/SDK; no current snapshot decision/feed/UI/eight-lifecycle pass is claimed. | SP11a/b/c staged packages; SP12b readiness; SP13.1 then SP13r then remaining cases, with exact invalidation/repeat rules. SP16 source and SP17 UI remain independent claims. |

### Source anchors inspected

Paths are relative to main root unless otherwise noted; their exact corresponding candidate bytes were compared where indicated above.

- `TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Event/FuturesItiSignalGeneratedComplete.cs:152–192`: trigger dispatch and current filters.
- `TomasAI.IFM.Application.Contracts.MarketData.Analytics/Events/FuturesItiSignalGeneratedEvent.cs:128–147`: original-to-complete event mapping.
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyWorkflowEntry.cs:14`: accepted-entry requirement.
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/ExecuteIntrinsicTimeStrategyWorkflow.cs:117–131`: accepted evidence and early financial route.
- `TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailySessionCoordinator.cs:26,31,66`: assignment/guard preparation coupling.
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/RegimeDiscovery/Realtime/StartRegimeDiscoveryPipeline.cs:73–108`: stage input/preparation reads.
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/MarketCondition/Realtime/StartMarketConditionPipeline.cs:39` and `TradeSelection/StartTradeSelectionPipeline.cs:38`: live policy/catalog reads (latter relative to the same IntrinsicTime directory).
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/TradeSelection/Model/TradeSelectionEvaluator.cs:201–209`: committed accepted-opportunity dependency.
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/RiskManager/Realtime/ExecuteRiskFinancialHandoff.cs`: real reservation effect, unchanged between roots.
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Realtime/WorkflowPublicationDelivery.cs:26–29,58–99` and `Command/AdvanceRiskFinancialHandoff.cs:104–172`: existing financial recovery phases to preserve (latter under the same IntrinsicTime directory).
- Main `.../Command/FailRegimeDiscovery.cs:72–88` versus candidate `:74–75`: readiness masking differs; candidate correction is already present.

## 5. Exact next contract/data/adapter requirements

| Contract/data | Required origin and adapter work | Decision ownership |
|---|---|---|
| Technical identity and source cut | Preserve original CommandId/event IDs and ns/time evidence; attach exact epoch/ordinal/checkpoint or explicit absence. Four target projections share the technical trigger/group. | Capture copies; Regime establishes contextual applicability |
| Instrument/calendar/rollover/configuration | Resolved exact contract, tick/multiplier, session/window/flatten, effectivity and authorized target bundle/capabilities with receipts. No runtime per-stage download/catalog lookup. | Regime applicability; Composition exact contract; Risk captured policy |
| Morning Bull wave/guard | Bull DC/T and original EMA cohort, preceding down-DC features, first .15/.25/downside/extension facts, five monthly cutoffs and preceding-six-month manifest; Bull/upward H2. | Selection economic comparisons, no capture validation |
| Morning Bear wave | Fixed15 Bear DC/EMA, first half-crossing/extension, original signal ATR/current cohort and $2,000 actual-fill drawdown rule. No incidental H2/quantile dependency. | Market cohort usability; Selection >=10; Composition drawdown instructions |
| Afternoon facts | First actual Bull/upward or Bear/downward extension, correct same-clock H2 and pressure, original window, raw/executable midpoint or actual-fill target rule. | Selection entry/H2, Composition exact supported geometry |
| Market/source readiness | Captured quotes/trade/feed/event-calendar/current ATR evidence and exact pinned ages/cohort/skew policy; producer statuses preserved. | Market checks only its active-path requirements |
| Prior/group/consumption context | Explicit immutable upstream results, peer assessments/exclusions and original wave-use receipts; live short compare-and-mark outside the immutable opening object. | Trade Selection; no provisional terminal Selected |
| Financial observation and effect boundary | Capture revision/time/funding/positions/policies without granting authority; shared post-risk collector or actual isolated handoff, depending on fixed profile. | Risk calculation; current financial owner remains authority |
| Persisted outcomes/read models | Exact WIRE/NUM/status and legal-result schemas, original snapshot-bearing events, immutable group evidence, three PostgreSQL projections, query/UI dimensions and source checkpoints. | Normal append/projection; no strategy execution during rebuild |
| Case/clock/resource package | New snapshot case, independent assertions, declared input/physical clocks, effect permissions and owned worker/controller/SDK paths. Reuse immutable preparation with fresh mutable state. | Controller infrastructure, not economic eligibility |

These are schema/adapter implementation requirements for SP02 onward, not business prerequisites for constructing a snapshot. Unsupported/missing facts still get a snapshot and an explained operator result when the system is operational. Capture/transport failure remains best effort; no replay fills gaps.

## 6. Closure and next work

SP00 preservation/change inventory and SP01 static seam/blocker inventory are complete for this read-only scope. Source adoption, exact new contract artifacts and runtime compatibility remain unaccepted; no gate is marked passed merely from this report. Existing component evidence can be reused only under the specification's identity/scope rules.

Next is SP02 contract/source-field fixture work, using this explicit root/source disposition and blocker ledger. In parallel when authorized, close the source-selection/hunk decisions before accepting dependent evaluator/package changes; start no integrated application until SP09a/b and SP11a prerequisites are actually met. Existing candidate work is continued/adapted, not thrown away. History preparation, Development restart, lifecycle testing, new financial resilience and source changes are not actions performed or authorized by this assessment.

Development is stopped. Full lifecycle tests remain stopped. DR1 remains unchanged. Best-effort realtime evaluation, immutable snapshots and no operational strategy replay are retained.
