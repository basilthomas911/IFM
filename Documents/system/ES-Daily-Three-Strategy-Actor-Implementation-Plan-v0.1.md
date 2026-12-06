# Daily ES three-strategy actor implementation plan

Version 0.3 · 2026-12-05 · P0–P9 implemented and locally qualified; final evidence in section 10.8

## 1. Target and source of truth

Implement the latest three strategy families tested on December 2022–November 2026 today, including the current rolling morning entry guard and H2 failure-conditioned pressure filter. Use C# actor commands, event-sourced business state, committed event projection and the existing trade workflow. Restrict the new parameter-set components and runtime assignments to **ES outright futures with the Daily holding horizon**. Daily does not mean daily indicator bars: EMA20/50/200 and Wilder ATR14 use completed five-minute observations.

The target is the **Original** threshold configuration in `.test-results/iti-atr-scaled-transfer-v1/`, not any ATR-only replacement. Preserve the original asymmetric native ITI detector. No HMM, logistic inference, new strategy optimization, paid data, production Rust changes or live orders are part of this implementation.

Today's backtests combined an archived native C# detector with Python strategy, guard, filter, execution and portfolio calculations. They verify the research rules, including their application to the earlier two bar years. They do not prove that the actor-based C# trading workflow already implements these rules or automatically opens and closes their trades.

The existing `EsMorningPolicy`, `EsMorningAdmission` and `EsMorningRiskModel` implement components of an earlier morning proposal: bullish fixed 25% entry with a logistic path/VWAP model, and bearish morning 50% entry. That older logistic model is **not** used in today's latest portfolio. Preserve those historical policy identities; do not invoke them as a fallback for this plan. This document defines the new implementation target and supersedes the older plan only for this new scope; it does not change the older plan's recorded implementation status.

Primary research references:

- `.test-results/iti-atr-scaled-transfer-v1/protocol.json`, `extract.py`, `replay.py`, `trades.json`, `annual.json`, `monthly.json` and `verification.json`.
- `.test-results/iti-recovery-portfolio-v1/hypotheses/rules.json` and `eligibility.py`; frozen rules SHA256 `eba21b70579bfb1ae94993edcf9925f97359c21140f55d3df82a790eb919be92`.
- `.test-results/iti-recovery-portfolio-v1/replay/` and `features/` for raw-source, candidate and filter evidence.
- `.test-results/iti-recovery-bars-2022-24-v1/` for the earlier-year guard and filter verification.

Archive and hash these inputs before implementation. Research files remain independent numerical references; the implementation must not call Python or load mutable scratch scripts to decide runtime trades.

### Three-strategy scope and legacy reconciliation

The three families are morning bullish continuation, early-afternoon bullish-wave short reversal, and afternoon bearish-extension short continuation. The bearish continuation has early and late windows, not two independent capacity owners.

The saved full reference portfolio additionally retains a legacy late-afternoon bearish-wave **long rebound** branch. It contributed two raw trades and $1,441.02 across the latest two years. It is **not** one of the three requested strategies and must not be silently activated under one of their identities.

P0 must publish two distinct references: (a) unchanged archived full-portfolio parity, including its legacy exceptions; (b) the requested three-strategy-only reference, omitting legacy candidates **before** global arbitration. Recompute all capacity decisions rather than merely deleting executed trades. The saved raw branch contributions imply $6,461.50 in December 2024–November 2025 and $17,130.18 in December 2025–November 2026, totaling $23,591.68 for the three families, subject to that independent replay proof. Do not claim the full portfolio's $25,032.70 as the exact three-family result. Recompute earlier-year and drawdown baselines for the same explicit scope.

## 2. Frozen strategy contract

Times below are America/New_York, with start inclusive and end exclusive. Tick size is 0.25 ES points and multiplier is $50 per point. Lock the effective detector threshold, DC identity and EMA state at the genuine DC. Initialization/bootstrap observations are not qualifying DCs. Later EMA changes cannot add or remove the wave from its original cohort.

| Rule | Morning bullish continuation | Early-afternoon bullish-wave reversal | Afternoon bearish-extension continuation |
|---|---|---|---|
| Proposed policy ID | `ES.Daily.MorningBull.GuardedEntry.v1` | `ES.Daily.AfternoonBull.ExtensionFade.v1` | `ES.Daily.AfternoonBear.ExtensionShort.v1` |
| Detector | Original asymmetric, bullish threshold stream | Same bullish stream | Independent original asymmetric fixed-15 stream |
| Threshold T at DC | `max(completed 5m ATR14, 10)` | Same | 15 points |
| DC qualification | Up DC, EMA20 > EMA50 > EMA200, 09:30 <= DC < 11:00 | Up DC, same strongly bullish stack, RTH DC before 15:45/cutoff | Down DC, EMA20 < EMA50 < EMA200, RTH DC before 15:45/cutoff |
| Entry signal | First selected 15%/25% crossing after DC, before originating first upward extension, next DC and 11:00 | First upward extension of that DC wave, if it occurs 13:30–15:00 | First downward extension of that DC wave, if it occurs 13:30–15:00 or 15:00–15:45 |
| Trade direction | Buy/long | Sell/short despite bullish EMA state | Sell/short |
| Target | Native upward extension event according to the saved exit evaluator | Midpoint of DC price and first extension signal price; freeze at signal | Actual entry fill minus 0.5T, so 7.5 points below fill |
| Post-fill trail | Full T, rounded up to an ES tick | Full T, rounded up to an ES tick | Full T = 15 points |
| Exit | First qualifying extension, trailing stop or session cutoff | Midpoint price touch, trailing stop or session cutoff | Half-T price target, trailing stop or session cutoff |

For all trades, initialize the favorable extreme from the actual fill, not a pre-entry extreme. Long stops are maximum post-fill price minus distance; short stops are minimum post-fill price plus distance. Stops never loosen. Stops are touched inclusively. There is no half-threshold tightening or retuning of trail distance after entry. An opposite DC does not itself close an already filled trade or rewrite its policy.

For historical replay preserve the actual native first-extension geometry, including its original up/down asymmetry. Do not replace extension events with a generic DC±T price target. In particular, a downward extension need not occur at DC−T. For morning exits, reproduce the exact aligned native-extension lookup in the saved evaluator, including the case of a next-record fill on an extension frame; label and test any behavior after intervening native DCs rather than silently strengthening the originating-wave restriction.

For equal-frame exit conditions the reference priority is stop, extension/price target, then cutoff. Normal reference cutoff is 15:55; pinned shortened sessions use 12:45. Runtime uses the qualified exchange session calendar and the configured pre-close offset. Report any calendar difference from a pinned research fixture explicitly.

Each wave has one opportunity for each applicable strategy. The first extension is consumed even when it occurs outside the afternoon entry window; never wait for a later extension to become eligible. A new DC before a pending afternoon fill invalidates that opening. Entry or signal outside the window, invalid reward at fill, filter rejection, capacity rejection and simultaneous-candidate rejection must have explicit terminal reasons. Do not retry a consumed opportunity at a more convenient later price.

### 2.0 Versioned original-asymmetric detector implementation

The current `FuturesItiSignalCompute.TryComputeCandidate` delegates to the current symmetric calculation. Selecting `AtrFloor10` or `Fixed15` changes its threshold, not its up/down structural semantics. It cannot be reused unchanged to implement this research target.

Add a separately versioned pure C# calculation identified as **`ES.ITI.OriginalAsymmetric.v1`**, reproducing the archived `ResearchDetector` used by today's runner. This is a named compatibility policy, not a switch that changes the global detector. Leave current symmetric streams and historical contracts unchanged. P0 must pin the archived reference assembly/dependency hashes and event fixtures; production must contain reviewable calculation code and cannot load an assembly from `.test-results`.

Include calculation version, threshold policy/version, contract and session in each detector stream/checkpoint identity. Portfolio parameter publication, activation, observation admission, restart and position monitoring must reject a mismatched detector generation. Never resume an asymmetric checkpoint using the symmetric calculation or mix their failure-history populations.

Qualify both thresholds and both native directions against the saved events, including initialization exclusion, DC anchors, pre-overshoot downward structural updates, new extrema/reversal triggers, first and subsequent extensions, and target projection. Require a fixture where the original and symmetric downward paths diverge, so calling the symmetric helper cannot accidentally pass. Compare every original-clock DC/extension event across the four bar years and two raw years, not only annual P&L. Test checkpoint+suffix replay and assert unrelated symmetric streams are unchanged.

Morning admission also freezes the reference projected reward boundary used for fill validation: the first ES tick strictly above `DC price + T`, matching the extractor's price-grid/tolerance convention. This projected price validates positive remaining reward; the normal profit exit remains the native extension event. For the afternoon reversal the unrounded midpoint is a logical price-touch trigger, potentially between ES ticks, not an invalid off-tick limit-order price. Close through normal execution when an observed price crosses that level. Pin these distinctions with golden boundary fixtures.

### 2.1 Latest morning guard: no logistic model

Use exactly `Q40_S80_E15_GDownsideT60`, with the six **previous completed calendar months** as history for each forecast month. This is deterministic feature-quantile calibration, not a learned logistic/HMM probability model. No training-period P&L is added to forward P&L.

At each qualifying bullish DC calculate:

| Feature | Definition |
|---|---|
| ATRRatio | Actual completed-five-minute ATR14 divided by locked T |
| ReversalEfficiency | Find the minimum on `[preceding downward DC row, current DC row)`; divide current DC price minus that low by absolute price variation from that low through the current DC inclusive; zero when variation is zero |
| DCVWAPDistanceT | `(DC price − current same-contract RTH VWAP) / T` |
| DCRTHReturnT | `(DC price − first eligible RTH observation price) / T` |
| Signal15.DownsideT | `max(0, DC price − minimum price from DC through first 15% crossing) / T` |

Require the preceding opposite DC/path prefix exactly as the research extractor does. Raw replay uses actual trade prices/sizes for RTH VWAP and path; bar replay uses its saved completed-second close/volume convention. Keep those modes separate.

Calculate historical Q40 of ATRRatio and ReversalEfficiency; Q80 of DCVWAPDistanceT and DCRTHReturnT; and Q60 of Signal15.DownsideT for history waves with an observed first-15% signal. Use the reference linear quantile definition, including ties and zero variation. Source completed evidence must precede the forecast month; no current-month or future observations enter that month's cutoffs.

1. If **both** DC VWAP distance and RTH return are strictly greater than their Q80 cutoffs, skip the wave.
2. Otherwise choose 15% if ATRRatio and ReversalEfficiency are each >= their Q40 cutoffs; choose 25% otherwise.
3. At the first 15% crossing, if DownsideT is strictly greater than its Q60 cutoff, fall back to the first 25% crossing. The same frame can reach both levels; preserve frame ordering and reference behavior.
4. Apply H2 at the final selected signal. An H2 rejection at a selected 15% signal does not itself authorize another attempt at 25%.

Missing required guard calibration or an unverifiable DC/path/VWAP prefix blocks this morning policy with a reason. Never substitute the older logistic score, an HMM, default quantiles or future data. Monthly calibration is built through explicit actor commands after infrastructure/application service readiness and before strategy-session activation, using the publication sequence in section 3.1. Application service readiness does not depend on a successful new-strategy activation. Constructors and actor initialization must not fit, calibrate, trade or dispatch business messages.

### 2.2 H2 failure-conditioned pressure filter

Evaluate once at each candidate's signal, after the morning guard when applicable and **before** global capacity arbitration. It is an eligibility filter, not an exit rule or trade-direction predictor.

| Input/rule | Exact policy |
|---|---|
| Recent failure context | Last five prior eligible sessions, same detector identity and native wave direction; all RTH DCs in that stream/direction, without EMA or strategy-entry selection |
| Wave success | An aligned native first extension before the next DC/session cutoff |
| Confirmed failure | Next DC observed before cutoff, with no aligned extension before it |
| Unresolved wave | No extension and no next DC before cutoff; exclude from resolved denominator |
| Failure severity | Confirmed failures / resolved waves; full five prior eligible sessions and nonzero denominator required |
| Current pressure window | Completed one-second closes/volume with end timestamps in `(signal−30s, signal]`; never include a raw signal's unfinished second |
| Activity baseline | Prior 1,800 seconds excluding the tested 30 seconds; reference coverage >=900 elapsed seconds, finite positive baseline rate |
| Volume activity | Current-window volume / 30 seconds divided by the preceding baseline volume rate |
| Directional efficiency | Native wave sign × (last completed close − close preceding the tested window) / sum of absolute close changes in the tested window; zero for zero variation |
| PV qualification | Reference gap-associated volume share <=0.05; volume on the first source bar or after a source interval >60s counts as gap-associated. Require finite inputs and all source end times <= signal; preserve exact reference gap/coverage calculations, no additional minimum observation-count rule |
| Active failure state | Failure severity >=0.50 |
| Active pressure | Volume activity >=1 |
| Reject continuation | In active failure/pressure state, trade direction equals wave direction and efficiency <=0.10 |
| Reject reversal/fade | In active failure/pressure state, trade direction opposes wave direction and efficiency >=0.50 |

Outside the active state retain baseline eligibility. Insufficient five-session history, no resolved denominator, or unqualified filter features retains baseline eligibility **with its recorded fallback reason**, matching research. That fallback must not override separate feed, ordering, parameter, risk or application-readiness failures. Broken source continuity or an unhealthy required feed blocks new openings independently. Missing expected history after a recovery error must remain visible; do not relabel operational failure as legitimate cold-start fallback.

Sessions with no waves still count in the five-session window. Update a session's failure context only after its authoritative resolution/close evidence is committed; never include the current session. Source mode, detector/threshold generation, contract identity and roll policy are part of context provenance. Keep all direction/clock histories separate and reconstruct the research session aggregation across valid roll boundaries without carrying an unfinished wave into a new contract.

## 3. Typed parameter sets and ES/Daily enforcement

Use the existing Reference parameter catalog: create draft, validate, publish immutable version, assign exact version, project accepted assignment and apply through application startup/activation. No production strategy settings may be read from `.test-results`, ad hoc JSON files, mutable appsettings fields, UI rules or the old file-based session owner.

Proposed typed components below are design names, not existing implementations:

| Component | Contents |
|---|---|
| `EsDailyPortfolioParameterSet` | ES/Daily scope, fund/portfolio/account binding, Emulator-only route, single global contract cap, three exact strategy-version references, shared filter reference, detector compatibility and session/roll/execution policies |
| `EsDailyStrategyParameterSet` | Closed strategy-kind discriminator; each of the three published instances carries its policy ID, detector reference, EMA qualification, admission window(s), threshold, entry/target/trail mode and cutoff policy |
| `EsDailyFailureFilterParameterSet` | H2 policy/calculation version; five sessions, failure 0.50, activity 1, efficiency 0.10/0.50, 30s/1800s windows, coverage/gap qualification and reference fallback behavior |
| `EsDailyMorningGuardParameterSet` | Guard algorithm identity, six-month window, quantiles and entry fractions; immutable monthly calibration references with cutoffs, validity interval, source mode, evidence identities and hashes |

Extend `ParameterSetValue` with new typed union members, `ParameterSchemaRegistry`, `ParameterComponentModelRegistry`, canonical value codecs/hashes, validation, draft/query/API contracts and serialization fixtures. Preserve existing union numbers and MessagePack keys. Register complete component metadata and typed values, not a generic string/dictionary configuration tunnel. If generic Rust parameter authoring needs a new type binding, add only parameter presentation/codec support; strategy calculation remains backend-owned.

Validation and execution must both enforce:

- Family Future; exact root **ES**, verified against authoritative instrument definitions, holding horizon **Daily**, USD, outright futures, tick 0.25 and multiplier 50. Reject MES, NQ, GC, CL, options, Weekly, Monthly, unqualified or inconsistent contracts. Do not use a permissive contract-string prefix check.
- Approved active ES contract and correct value date/session, including roll mapping. Ongoing positions retain their original contract and frozen policy through closure. Contract roll never transfers a wave, reservation or position to the next expiry.
- Fund/portfolio/account ownership consistent with the existing financial authority; one contract globally for the new strategy group. Keep allocation/margin controls separate from the absolute one-contract cap. No hardcoded development fund ID.
- Exact published compatible versions, canonical scope/hash and effective intervals. Scope mismatch is rejected at publication/assignment when detectable and again at runtime admission/dispatch.
- Explicit activation disabled by default. Only an isolated Emulator route is admissible in this implementation; a mutable parameter value cannot unlock live IBKR routing.

The current workflow options index assignments only by timeframe. Replace or extend that limitation with a versioned Daily ES portfolio assignment containing the three child policy references. Do not register three conflicting timeframe dictionary entries or silently overwrite one strategy with another.

Freeze the resolved bundle and assignment revision at session activation; freeze the relevant policy, detector, guard-month and filter references again at DC/decision/opening. Parameter edits publish a new version; no in-place mutation. Defer intraday policy replacement to the next qualified session, while already open positions continue under their frozen evidence. A missing or expired guard-month artifact blocks morning entries; other required readiness/activation policies remain explicit. Do not silently produce a new model/calibration during a decision.

### 3.1 Monthly publication and activation protocol

Separate **service readiness**, **history/calibration preparation**, and **new-entry activation**. Readiness of actors, feeds, indicators and existing-position recovery must not depend on publishing a new month's strategy calibration. Failure to activate new entries is visible without disabling recovered-position exits or creating a circular StartApplication dependency.

After infrastructure bootstrap, the explicit StartApplication flow qualifies required services, ingestion and seeds and commits service readiness. Only then may its business coordinator send these commands, in order:

1. Ask the history command owner in section 4.4 for a committed source fence covering the six previous completed months and the prior-session H2 roster. This is feature/history evidence, not historical financial outcomes. No current-month wave may enter calibration.
2. Request the month's guard calculation through that actor. Its pure calculation produces the five cutoffs and provenance. Commit `GuardCalibrationCalculated` with forecast month, source mode, complete history fence, eligible wave/15%-signal counts, algorithm identity and content hash. Existing valid committed calibration can be reused idempotently.
3. Through the existing ParameterSet command actor, publish an immutable `EsDailyMorningGuardParameterSet` version for exactly that month, with the calculated values and evidence reference. Publication preparation verifies the committed calculation receipt; it must not trust uncommitted/projected values alone. Historical compatibility uses its explicitly pinned source-mode/seed lineage; runtime cannot silently substitute a different history mode.
4. Publish a new immutable portfolio bundle referencing that exact guard version and the exact three strategy/filter/detector versions. Assign this bundle through the existing ParameterAssignment command actor using expected revision and canonical ES/Daily/account/fund scope.
5. Once all publication and assignment receipts are committed, request session activation with those exact references, current qualified source/indicator evidence and the history fence. The session actor validates the complete bundle and commits one `SessionActivated` fact. All three policy admissions remain disabled until this activation succeeds; after activation a policy-specific data failure blocks the affected new entries with a reason.

This is an event-sourced coordinator/saga across existing actors, **not** a claimed multi-actor atomic transaction. Give each step a stable operation ID, expected revision and request hash; persist step receipts and dispatch the next step only after the prior commit. A crash after guard publication but before portfolio publication/assignment/activation resumes from receipts without republishing duplicates, activating a partial bundle or falling back to a previous month's guard. Stale assignment revisions require explicit re-preparation against the committed current state.

Prepare a new month after the last required prior-session history is complete and before that month's first strategy session. Sessions already activated retain their frozen bundle. A retry during a running session cannot hot-swap it; activation is permitted only before that session's first eligible strategy source frame. If preparation misses that point, block new entries for that session and preserve existing monitoring. A month with no complete usable guard history is visibly unactivated; it never uses default cutoffs. A future policy allowing partial-family activation would require a separate published policy, not an implicit fallback.

Required tests: cold start with no current guard has healthy services but no entries; successful calculation/publication/assignment/activation; month transition from the last trading day; holidays; empty/invalid history; missing exact references; retired/incompatible versions at activation; stale assignment revision; duplicate commands; crash after every receipt; pre-open recovery; late activation refusal; and unchanged exits under the previous bundle. At least one full-host test must create the calibration and bundle through these actors rather than injecting a final ready artifact.

## 4. Actor ownership and event-sourcing conventions

### 4.1 Authoritative owners

| Owner | Responsibility |
|---|---|
| Existing market-data analytics command/ordered runtime | Durable ordered ES source frames and two explicitly identified native detector streams; completed indicator publication evidence |
| Proposed `EsDailyStrategySessionCommandActor` | One serialized session aggregate for the three policies: frozen activation, wave arms, path/PV accumulators, filter context references, opportunity consumption, grouped signal decisions and shared capacity intent |
| Proposed `EsDailyStrategyHistoryCommandActor` | Stable cross-session history authority: accepted completed-session summaries, five-session context, six-month guard feature population, source fences and guard calculation receipts; not an order or parameter-publication owner |
| Explicit application business coordinator | Durable publication/assignment/activation saga after service readiness; uses actor commands/committed receipts and never changes aggregate state directly |
| Existing ParameterSet and ParameterAssignment command actors | Publication, retirement and exact-version assignment of the typed parameter bundle |
| Existing IntrinsicTimeStrategyWorkflow command actor | Prepared strategy evidence, Trade Selection, RiskManager, financial/composition handoff and opening workflow lifecycle |
| Existing portfolio/financial/capacity actors | Authoritative funded reservation and exposure limits across actual orders/positions; the session actor's intent is not a substitute for these owners |
| Existing order/execution/broker actors and Emulator | Submit/cancel, broker acceptance, actual execution evidence, retry/reconciliation and full closure |
| Existing position command/monitoring owner | Frozen entry/exit policy, ordered post-fill observations, trail extrema, first exit intent and position settlement |
| Query actors and event projectors | Backend decision/status/readiness/financial views, rebuilt from committed facts; never initiate trades by mutating read models |

Use the established `BaseEventSourceCommandActor`, typed context, actor entity IDs, parse/validate/receive mappings, pure command computation and committed state-update events. Follow the current workflow state/repository/projector and parameter publication/assignment patterns. Existing calculation classes may be adapted as pure functions; the old `EsMorningSessionOwner` file/lock/checkpoint implementation is not the business persistence authority for these strategies.

Proposed command/event families to implement and register explicitly:

| Command intent | Persisted facts |
|---|---|
| Activate daily session / accept exact parameter bundle | SessionActivated, policy and assignment provenance |
| Admit ordered market frame batch | SourceRangeAccepted, native wave armed/expired, bounded calculation checkpoint and source watermark |
| Accept completed-session history / calculate monthly guard | HistorySessionAccepted, HistoryFenceCommitted, GuardCalibrationCalculated; ParameterSet publication and ParameterAssignment facts remain owned by their existing actors |
| Decide all candidates for one source frame | OpportunityConsumed, EntryDecisionRecorded with accepted/rejected reason and input evidence |
| Begin/advance workflow handoff | OpeningRequested, OpeningHandoffAcknowledged, opening identity and financial reservation correlation |
| Settle opening outcome | FillConfirmed, ZeroFillTerminalConfirmed or OpeningOutcomeUnknown; resulting capacity ownership |
| Request/settle closure | ExitIntentRecorded, CloseOutcomeAcknowledged, CapacityReleased after authoritative flat-state evidence |

These names are proposed. Implement commands/events in the appropriate existing contract assemblies, including command inventories, validation maps, persistence registration and compatibility fixtures. Avoid adding a second independent order state machine where an existing actor already owns that transition.

Every business decision changes actor state by applying committed source events. Pure decision functions receive immutable state and prepared evidence; they perform no DB writes, broker calls, system-clock reads or hidden service resolution. Inject `TimeProvider` at command boundaries. Queries and projectors are not decision authorities. Cross-actor requests and external effects flow from the established committed dispatch/outbox machinery, with correlation, causation and stable operation IDs.

Use durable source identities/ordinals, including nanoseconds and sequence for equal-time trades. An exact duplicate returns the committed result; the same identity with different content is an explicit conflict. Stale aggregate revisions reject/retry without double effects. Do not re-evaluate a consumed opportunity against newly published parameters after restart.

High-rate source ticks may remain in the existing ordered durable market-data log. Persist references, contiguous applied ranges and sufficient bounded calculation state through actor-owned events/checkpoints; do not require a separate business event per unchanged tick. A batch must be acknowledged only when recovery can reconstruct every relevant frame. Coalescing to a latest price must not erase a crossing, favorable extreme, stop touch, extension or same-frame conflict.

### 4.2 Ordering, capacity and effect boundaries

For each complete source frame: select available committed indicators; advance both detectors and source accumulators; apply exits to existing exposure; expire/arm wave opportunities; collect all newly eligible strategy signals; apply strategy guard and H2; arbitrate together; commit decisions and dispatch authorized workflow requests. Both early/late bearish windows feed the same strategy owner.

Research capacity permits a signal on an exit row, rejects signals before the busy exit row and rejects **all** otherwise eligible simultaneous signals. Preserve this in replay. A streaming actor must receive an explicit complete-frame fence or derive all detector outputs locally from the same ordered frame; never admit one message before discovering a conflicting candidate on that same frame.

Runtime cannot release financial capacity merely because a simulated exit condition occurred. Reserve until actual close fills and financial settlement prove the account flat. A same-frame new opening must wait for or be rejected by authoritative capacity; it cannot cross with an unresolved close. Report real dispatch/settlement differences from historical next-record arbitration separately. Unknown broker outcomes retain ownership until reconciliation.

The new group's immutable composition candidate has an absolute one-unit ceiling even when displayed liquidity and the published Risk profile allow larger sizing. Its shared strategy fund must also have an enabled financial `GrossContracts` limit of exactly one. Existing financial reservation/settlement owners enforce this across held, working and filled exposure, sessions and contract rolls. Preparation and resizing reject a missing, disabled or larger limit; strategy activation must not silently overwrite financial limits.

In research, fill is the next original source record, which may share a timestamp but has a distinct ordinal. Runtime submits after the committed decision and uses actual confirmed emulator execution. Revalidate deadline, route, contract, quote freshness, remaining reward and funded capacity before dispatch. Never use future NoFill status or eventual trade P&L as an admission input.

An afternoon fill at/after a superseding DC, an opening fill outside its allowed window, or a morning fill after its entry opportunity has ended requires an explicit protective resolution of actual exposure. Cancel any remainder, retain capacity and automatically flatten the actual filled quantity with a recorded protection reason. A midpoint target must remain below a short entry; never invert the trade or fabricate a favorable fill.

### 4.3 Preparation and persistence

Prepared workflow evidence must carry root/horizon, parameter versions/hashes, stream/contract/session/DC identity, signal ordinal, complete indicator/path/guard/filter evidence, filter context cutoff, intended direction, frozen target/trail policy and capacity operation identity. Persist it through the resident-runtime preparation contract before subscription handoff. Compare the persisted preparation to the accepted request hash; do not rely on a transient calculation cache to recover it.

Register all new contracts, actor services, producers/listeners, projectors and query readers. Add actor commands/queries rather than direct mutation of workflow or trade projections. Append compatible state/evidence fields or use explicitly versioned new records. Restore historical events without reinterpretation; no event or journal rewriting, multiplier repair or historical workflow migration is implicitly authorized by this plan.

### 4.4 Cross-session history authority and read fences

The proposed `EsDailyStrategyHistoryCommandActor` has a stable entity key comprising strategy deployment/scope, root ES, horizon Daily, source-resolution/seed lineage, asymmetric detector version, threshold-policy generation and session/roll eligibility policy version. **Date and contract expiry are not aggregate partition keys**: one history stream spans sessions and valid ES rolls. Record date and actual contract on every constituent summary; never reset five-session history merely because the front contract rolls. Account/fund-specific trading capacity remains with its existing owners and is not inferred from this market-history aggregate.

The session/source owner emits a committed completion receipt after all ordered observations required through its session cutoff have been accepted and unresolved waves classified. An accepted summary carries session eligibility including zero-wave sessions, both detector streams/directions, every resolved/censored wave outcome, qualifying morning DC feature rows and first-15% signal evidence, source ordinal range, detector/seed versions and content hash. The guard population includes all qualifying research DC waves, even those skipped by the guard, H2 or capacity; it is not restricted to executed trades. Store sufficient numerical evidence to reproduce quantiles without retaining every raw tick in business events.

History observation/import and session completion may run through explicit business commands after service readiness even when new trading entries are unactivated; they do not require an active guard bundle to collect the history needed to build it. The raw research guard's initial six-month bar calibration followed by replacement with prior raw months is an explicitly versioned **hybrid guard lineage**. Preserve that recipe for reference parity. It does not authorize bar substitution in raw H2 failure context: that context requires its own prior raw-native sessions, with the specified genuine-short-history fallback. Store guard-history and H2-context fences separately when their provenance differs.

The history actor admits that receipt with a stable operation ID and expected stream revision. Same identity/hash is idempotent; conflicting content is rejected. It records an immutable `HistorySessionAccepted` fact plus a contiguous expected-session completion fence. An ineligible session must have an explicit committed exclusion reason; an eligible zero-wave session must not disappear. Missing/delayed/corrupt expected sessions are an operational history gap, not legitimate short history. Queries/projectors can display this state but cannot advance its authoritative fence.

Before a new session activates, pin one committed `HistoryFenceCommitted` reference covering the required prior eligible-session roster through the preceding session, along with resolved-wave counts and hashes by clock/direction. H2 reads exactly that prior-session snapshot all day; current-session outcomes never enter it. When fewer than five prior eligible sessions genuinely exist, or the complete five-session roster has no resolved denominator, record the specified research baseline fallback. When an expected completion receipt is merely delayed, block activation/new entries until repaired instead of shrinking the roster or invoking cold-start fallback. The six-month calibration similarly requires a complete expected history range and the correct source lineage.

Historical fixture imports use an explicit validated command with pinned source manifests, eligible-session policy, numerical evidence and hashes. They create history facts only, not trades, cash or P&L journals. Restoring a checkpoint and replaying history events rebuilds the same roster, context and quantiles without downloading data or rewriting history. A corrected summary is an explicit new revision with provenance, effective only for not-yet-frozen decisions/calibrations; previous decisions retain their original fences and are not retroactively recalculated.

Required tests: session N completion followed by N+1 activation; duplicate and conflicting receipts; eligible zero-wave and explicitly excluded sessions; unresolved waves; delayed/out-of-order receipts; source gap versus genuine cold start; five-session eviction; six-month boundary; raw/bar isolation; roll across contracts; restart of both session and history owners; event-store checkpoint+suffix replay and read-model rebuild; and unchanged past decisions after a later correction. Include at least one multi-session full-host case producing history through normal actors and verifying that H2 changes state only on the next qualified session.

### 4.5 Explicit integration with legacy workflow and exit rules

Add a versioned, typed accepted-strategy evidence branch to normal workflow preparation and Trade Selection for **only** the three new policy IDs. It must validate the committed session decision, root/horizon, exact assigned versions, original-asymmetric detector, source/guard/history fences and reserved opportunity identity. A bare boolean or UI-provided direction cannot bypass the normal pipeline. Unsupported or incomplete new-policy evidence is rejected; it never falls through to a legacy handler.

| Existing behavior | Required new-policy behavior and test |
|---|---|
| `TradeSelectionEvaluator` G23 calls `DailyFuturesEntryRules.Rejection`, whose distance is strictly >25% in the supplied regime direction | Dispatch new IDs to their committed decision validator. Accept inclusive 15%/25% morning crossings and each afternoon's first-extension signal. Do not apply the old distance, continuation or morning-model rules to new evidence. Test equality, 15% acceptance, fallback and both afternoon windows through the real selector. |
| Candidate C03/C04 map current regime Up/Down to candidate Bullish/Bearish bias/direction | Keep **frozen DC EMA state**, native wave direction and **intended order direction** as distinct evidence. Permit the configured bullish-wave short reversal under frozen bullish DC evidence; it remains a short order. Do not falsify the EMA result to Down or relax direction permission for unrelated strategies. Explicitly bind the allowed policy/side in catalog/selection parameters. Test a changed EMA stack after DC still uses frozen membership. |
| Existing `EsMorningRiskModel` scores the older logistic model | New morning admission uses only the documented rolling quantile guard plus H2. Verify the legacy scorer is never called and unavailable legacy models cannot block or alter these policies. |
| `FuturesTrailingStopModel` can tighten legacy Daily positions to 0.5T; `EsMorningMonitoring` recognizes the older morning policy identities and window | Add dedicated new-policy monitoring dispatch validated against frozen evidence, with full-T trails for all three, native morning exit, midpoint reversal target and fill-minus-7.5 short target. New evidence must never enter either legacy exit fallback. Test favorable movement beyond 0.5T and prove the trail stays full T, including after restart. |
| Existing financial authorization, funded RiskManager, portfolio capacity, composition and broker handoff | Retain these authorities, order-side validation and account/fund/contract checks. New strategy evidence changes market admission/direction/exit policy, not permission to bypass funding or create orders directly. |

Trace policy ID, DC EMA snapshot, selected trade direction and order side through prepared evidence, Trade Selection, approved composition, opening order, actual position and closing order. The bullish-wave reversal must prove an actual sell-to-open and buy-to-close under bullish DC EMA state. Morning must prove buy-to-open/sell-to-close; bearish continuation must prove sell-to-open/buy-to-close. In all cases current unrelated regime results cannot overwrite frozen DC qualification.

The DC snapshot's historical age is part of the valid wave, not an expired live regime assessment. Bind it as frozen strategy evidence with its original source availability checks; do not apply a live-regime maximum-age veto to it hours later. Fresh current feed/quote/calendar and financial evidence remain required independently. Full-host tests must cover an afternoon entry from an earlier RTH DC after EMA changes and after the legacy regime lifetime would have expired.

Add regression tests showing existing daily policies and old serialized positions still use their original rules, including legacy tightening where historically applicable. Do not globally disable C03/C04/G23 or change the old scorer/trail to make new-policy tests pass. Missing, forged or mismatched committed strategy evidence must fail closed before reservation/order dispatch.

## 5. Source readiness, replay and recovery

Bootstrap initializes actors, persistence, producers/listeners and transport readiness without doing strategy business work. Through the existing `StartApplication` activity flow, resolve definitions, hydrate existing state, start required ingestion, warm and qualify indicators and existing-position recovery, then commit service readiness. Its explicit business coordinator subsequently completes history/calibration publication, bundle assignment and new-entry session activation under section 3.1. Market ingestion needed for warmup may run before trading readiness; no strategy calibration, opportunity evaluation, workflow opening or business dispatch runs from constructors or actor startup hooks. A missing new-entry calibration cannot prevent service readiness or the recovered-position monitoring needed to close existing exposure.

Required entry readiness includes the Daily ES bundle, account/fund mapping, contract/calendar, completed coherent five-minute EMA/ATR observations, relevant raw market stream and committed ordered prefix, valid morning guard for morning activation, and recoverable existing financial/position state. Short fixed-15 detection must not fabricate an ATR observation. Qualified data-health gates remain separate from H2's legitimate missing-history fallback. New-entry failure must not disable required monitoring/closure of an already open position once the application has qualified recovery.

Historical compatibility selects the latest available completed five-minute observation using the saved bar-end-plus-one-second publication convention. Runtime requires actual committed publication as well as scheduled availability. If the required observation is unavailable, expose a readiness reason and repair/replay; do not trade using a forming bar. Test just-before/at/after publication, including the first second after 09:30 and holiday/weekend seed boundaries. Today's raw/bar manifests have different saved session-eligibility conventions: preserve them for parity and explain differences rather than silently changing the evaluation roster.

Recover current waves and accumulators from committed checkpoints plus their complete durable market source suffix. Pin the failure-history and guard-calibration provenance, not just computed scalar values. Rebuild the last five sessions from already committed history when possible; no provider download is required for tests. If history is genuinely insufficient, use the specified visible H2 fallback. If continuity is broken, block new entries until repaired.

Opening/monitoring handoff must retain all ordered market frames from the actual first fill until the position owner acknowledges a captured watermark. Reconstruct extrema and evaluate stops/targets/extensions in that interval, including equal-time frames. Apply catch-up and live frames once, without an unprotected gap. Freeze the first exit intent; duplicate delivery and restart must not generate extra closing quantity.

The pre-close action is a durable scheduled command tied to the exchange calendar, injected clock and originating session. It must fire even when no subsequent trade tick arrives. On restart after the deadline, unresolved exposure is immediately routed through normal close reconciliation after readiness. Never report fully closed when a quote is missing, a close is partially filled, the broker outcome is unknown, a reserve remains or a settlement projection is stale.

## 6. Implementation phases and completion gates

Implementation has started; section 10 records delivered work and incomplete gates. Phase completion is not a blocker and does not imply overall completion. Record a concrete external/input/regression blocker with evidence if one prevents progress; never substitute passing calculator tests for the missing emulator lifecycle.

| Phase | Deliverable | Required tests and gate |
|---|---|---|
| P0 — Reference contract | Hash frozen research inputs, archived detector/dependencies and exact policy identities; full-archive and three-family references | Independent signals/guards/H2/trades; asymmetric-versus-symmetric divergence fixture; four bar/two raw years separate; explicit legacy exclusions; source/seed/history lineage and causal fixture manifests |
| P1 — Parameters | Four typed components, three strategy instances, immutable guard-month values, typed asymmetric detector reference, catalog/schema/codec/assignment support and activation saga | Exact-reference round trips; ES/Daily/emulator scope enforcement; invalid compatibility rejection; MessagePack compatibility; stale revisions/duplicates; month transition and crash at each publication/assignment/activation step |
| P2 — Actor state | Session and stable history aggregates, activation coordinator, typed contexts, commands/events, reducers, projectors, queries and committed dispatch | Independent aggregate replay; contiguous history fences; duplicate/conflicting receipts; no hidden file authority; optimistic concurrency; checkpoint+suffix recovery; zero external side effects during event replay |
| P3 — Signals and context | Versioned original-asymmetric calculation in two threshold streams, indicators, raw path/VWAP/PV, monthly guard and five-session context | Every original-clock DC/extension matches reference; symmetric streams unchanged; feature/quantile/filter boundaries; no future leakage; cross-session/roll context, late receipts, zero waves, hybrid guard versus raw H2 provenance and exact fallbacks |
| P4 — Workflow opening | New-policy evidence validation and explicit G23/C03/C04 routing; prepared workflow, financial RiskManager, composition and opening handoff | Inclusive 15%/25%; frozen DC EMA after state/age change; actual bullish-wave sell order; reject forged evidence; complete-frame conflicts/filter-before-capacity; unchanged legacy and financial controls; one correlated actual opening order/reservation |
| P5 — Monitoring and closure | Dedicated new-policy exit dispatch, frozen full-T trails/targets, watermark handoff, native/stop/calendar exits and settled capacity release | Favorable movement beyond 0.5T never tightens new trails; no legacy monitoring fallback; fill-frame/catch-up exits; stale quote/cancel/restart handling; no-tick cutoff; quantities and financial settlement correct |
| P6 — Full-host emulator lifecycle | New three-strategy end-to-end suite with real local event store, NATS transport, actors/projectors and isolated emulator account | Nine normal templates with at least twelve lifecycle executions, plus entry variations and full-host history/publication workflows; actual opening/closing orders/fills and ledger/emulator/backend-query reconciliation; no direct order/position setup or manual close shortcut |
| P7 — Recovery and isolation | Restart/fault scenarios, rebuildable projections, coordinated bootstrap/service readiness/strategy activation | Crash at each history/publication/assignment/activation/dispatch/handoff/settlement boundary; no circular calibration dependency; missing history blocks activation rather than shrinking roster; effect-once execution and no quarantine; unrelated monitoring remains healthy |
| P8 — Historical parity | C# actor calculations and replay executable over all saved years, using exact reference economics in explicit compatibility mode | Three-family candidate/feature/decision/trade/month/annual parity; raw/bar results separate; original full archive checked separately; actual emulator economics reported separately from replay-model costs; every mismatch explained and fixed or recorded as a blocker |
| P9 — Qualification and diagnostics | Backend query evidence, parameter/status UI where required, on-demand local runner and final evidence report | All relevant regressions and required lifecycle scenarios pass; query data shows parameter/DC/filter/entry/exit provenance; active development remains unchanged until separately requested; no automatic CI triggers or paid/live actions |

Earlier recorded trade-domain regression failures in `.test-results/es-morning-implementation/qualification-status.json` are historical findings, not assumed current failures. Establish a fresh baseline before changes, run required suites and fix relevant failures. If a prerequisite still blocks full-host opening/closure, report its current reproducer and leave that gate incomplete. Reuse passing existing components without claiming their older qualification covers these new strategies.

## 7. End-to-end emulator proof

Add a proposed `EsDailyThreeStrategyEndToEndTests` suite to `TomasAI.IFM.LivePipeline.IntegrationTests`. Use an isolated full API/actor host, real disposable PostgreSQL event/projection stores, isolated NATS subjects/storage, separate emulator account and controlled `TimeProvider`. Existing in-memory `EmulatorActorWorkflowIntegrationTests` and frozen order tests are component references; they do not alone satisfy this full-host requirement.

Tests may initialize lawful reference definitions, published parameter versions, assigned fund/account capital, initial calibration/history and completed seed observations. They then inject recorded ES trades plus explicitly isolated execution-quote fixtures at the market boundary. They must **not** create a ready trade/order/position, call private calculation APIs as the substitute for market delivery, invoke the closing command directly, edit a projection or manufacture a fill to complete the lifecycle.

No historical quote purchase is required. Where local quotes are available replay them; otherwise publish explicitly labelled test-only, causally generated bid/ask observations through the isolated fixture feed. They must be fresh relative to the controlled clock and traceable to already released frames. Do not impersonate a live provider or insert synthetic quotes into shared development data. Such fixtures prove automation and accounting, not historical spread/slippage accuracy.

| Case | Strategy-generated entry | Required automatic normal exit |
|---|---|---|
| M1 | Guarded morning long with selected first crossing | Native upward extension |
| M2 | Same morning admission | Full-T post-fill trailing stop |
| M3 | Same morning admission | Durable scheduled session cutoff with no later market tick |
| B1 | First upward extension 13:30–15:00 under bullish DC EMA state, short reversal | Frozen midpoint target |
| B2 | Same bullish-wave short reversal | Full-T trailing stop |
| B3 | Same bullish-wave short reversal | Durable scheduled session cutoff |
| S1 | First downward extension in an eligible bearish afternoon window, short continuation | Actual-fill-minus-7.5-point target |
| S2 | Same bearish extension short | 15-point trailing stop |
| S3 | Same bearish extension short | Durable scheduled session cutoff |

Run S1–S3 for both early and late windows. Exercise morning 15% acceptance, 25% selection and downside fallback in full-host cases. Use fixtures whose guard/history conditions are predetermined from prior evidence; do not edit cutoffs or outcomes after seeing a failing run.

These are nine scenario templates and **at least twelve normal lifecycle executions** when the three bearish exits are run in both windows; add morning entry-choice variations rather than counting them as already proven by one fixture. For each family include an active, qualified H2 state that **allows** an order, as well as its active-state rejection tests. Do not satisfy all positive tests using only inactive H2 or missing-history fallback.

Add two explicit full-host workflows alongside the normal lifecycle matrix: (a) release prior-session market history through its normal actor, commit the completion fence, restart, activate the next session and verify its H2 decision; (b) calculate a month from prior history, publish the typed guard/portfolio versions, assign them and activate through the saga, then automatically open/close under that exact bundle. Fault-inject before and after each receipt. These prove real ownership and activation rather than merely accepting seeded final values.

Assertions must identify the executed detector calculation/version and prove that a symmetric substitute fails the divergence fixture. Trace actual trade direction through normal selection and execution, including a bullish-wave short with an aged/changed live EMA state. Move price beyond half a threshold and verify each new policy's trail stays full T through checkpoint/restart. Do not directly invoke pure strategy methods as a substitute for these full-host assertions.

Every normal case must prove this correlated, persisted chain:

1. Assigned ES/Daily parameter versions and completed indicators become ready after coordinated bootstrap; no opening command was dispatched earlier.
2. Source observations cause the appropriate DC arm/first extension/crossing, committed H2 decision and accepted opportunity. Its evidence matches the reference and freezes parameter/DC/filter identities.
3. Normal Trade Selection and funded RiskManager admit the opening, preparation persists and subscription handoff completes without quarantine.
4. The strategy creates its opening workflow/order through ordinary actors, the isolated broker acknowledges it, and fresh executable test quotes produce actual opening fills. A filled nonzero position appears in the backend projection and emulator.
5. Subsequent source frames or the controlled-clock deadline cause the strategy's own exit intent and normal closing workflow. The broker receives the correct opposite-side order, fully fills it and settles it.
6. Open and close quantities match exactly; trade and workflows are terminal; position quantity, working orders, pending order intents and reserves are zero. A terminal UI label alone is insufficient.
7. Ledger, emulator and backend queries agree on cash, realized P&L, fees, multiplier, position and reserves. Gross P&L is `direction × (exit−entry) × 50 × quantity`, using actual fills. Cash/journal assertions follow the existing futures settlement convention and prove no duplicated realized-P&L posting. Preserve every original event and journal.
8. Replaying all accepted messages and rebuilding projections produces the same terminal state without extra orders, executions, settlements, capital reservations or released-reserve duplication.

For exact-replay economics retain the reference $29.50 round trip before July 2026 and $29.48 thereafter, including its $25 slippage allowance. Full-host financial assertions use actual execution prices and emulator fees; never charge that synthetic slippage allowance again as commission or double-count it after adverse fills. Publish both accounting modes distinctly.

Additional full-host negative/recovery matrix:

- H2 rejects both continuation types in active failure/poor-progress conditions and rejects the reversal type under strong aligned pressure; verify no order/reserve is created. Test equality at 0.50, 1, 0.10 and 0.50, inactive context and every specified fallback reason.
- No wrong-horizon/root/contract/environment assignment, stale seed, forming bar, source gap, expired guard, invalid target, outside-window extension or initialization observation can open a trade.
- A first extension outside a window is consumed; a second extension inside the window cannot open that wave. Boundary 15:00 routes once, not once per bearish subwindow.
- One contract across all three policies, including simultaneous candidates and another existing account exposure; reject all eligible same-frame conflicts. Filtered candidates cannot create artificial conflicts.
- Before first event commit, after commit/before outbox delivery, after broker acceptance/before acknowledgement, after first fill/before monitoring handoff, after exit intent/before close dispatch and after close fill/before settlement acknowledgement: restart, reconcile and finish once.
- Pending/partial fills, rejected close, missing fresh quote and unknown broker outcome stay visibly unresolved until repaired; repair triggers automatic completion rather than a test manually closing exposure.
- One ES is an integer contract: normal one-contract lifecycle tests cannot invent fractional partial fills. Cover zero-fill/pending/late/duplicate execution messages and partial workflow acknowledgements in the full-host one-ES cases. Any valid multi-contract partial-fill recovery tests belong to the existing execution-component suite with separate test configuration, not a violation of the new one-contract strategy cap.
- Parameter publish/retire/disable and contract roll do not reinterpret existing positions; old policy bytes/journals remain readable. Disabling new entries leaves existing exit ownership intact.
- Futures monitoring health and unrelated options/background subscriptions remain healthy; no shared development/emulator data contamination or external provider calls.

## 8. Code areas and review checklist

Implementation should extend the existing areas rather than create a parallel trading engine:

| Area | Planned work |
|---|---|
| `TomasAI.IFM.Application.Contracts.Reference/ParameterSets` and `TomasAI.IFM.Domain.Reference/ParameterSets` | New typed catalog values, schemas, validation, canonical scope, published/assigned versions and startup support |
| `TomasAI.IFM.Application.Contracts.MarketData.Analytics` and `TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal` | Versioned stream/source/indicator evidence and qualified native detector compatibility |
| `TomasAI.IFM.Application.Contracts.Trade` | New versioned ES/Daily strategy commands/events/queries and frozen decision/position evidence; preserve legacy wire identities |
| `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime` | Session command/state/repository/projectors; prepared workflow and Trade Selection integration; exact guard/H2 pure calculations; shared arbitration |
| Existing portfolio, financial, execution and broker actors | Funded reservation and reconciliation through existing owners, not direct projection writes |
| `TomasAI.IFM.Domain.Trade/Futures/Position` | Policy-specific fixed post-fill trails, targets, native exits, reliable handoff and durable pre-close scheduling |
| API startup/DI and actor inventory | Register all contracts/consumers/producers/projectors and put business activation behind qualified StartApplication |
| Existing unit/storage/integrated/live-pipeline test assemblies | Numerical parity, event replay/compatibility, lifecycle, recovery and full-host financial proof |

Every implementation review must explicitly check: one authoritative owner per mutable aggregate; command validation; pure decision versus effect separation; event-store and outbox commit boundary; replay idempotency; backend query ownership; immutable parameter/evidence versions; no constructor/startup business work; no historical mutation; exact ES/Daily enforcement; and all automatic opening/closing gates.

## 9. Definition of done and present status

- [x] P0 frozen references distinguish requested three strategies from legacy exceptions and older logistic candidates.
- [x] Exact current strategies, morning guard and H2 filter are implemented in C# without Python runtime dependencies.
- [x] Explicit original-asymmetric detector version passes golden divergence/event parity and leaves existing symmetric streams unchanged.
- [x] Typed ES/Daily parameter versions are published, assigned, queried and enforced through actors.
- [x] Monthly guard publication, bundle assignment and activation complete through committed saga receipts without a readiness dependency cycle.
- [x] All business state and decisions are event-sourced, replayable and projected through existing conventions.
- [x] Stable cross-session history ownership, complete source fences, six-month guard population and prior-five-session H2 context are verified across restart/roll.
- [x] New policy-specific selection/exit dispatch accepts the intended direction and inclusive crossings, retains full-T trails and cannot fall into legacy rules.
- [x] Nine normal lifecycle templates execute at least twelve full-host cases including both bearish windows, plus morning choice variations, with actual emulator opening and closing fills.
- [x] Full-host history-to-next-session and calibration-to-activation workflows pass, including active H2 acceptance/rejection and crash recovery.
- [x] Restart, handoff, duplicate, failure, readiness and financial reconciliation scenarios pass.
- [x] Four-year bar and two-year raw reference parity is verified separately; full-archive and three-family scope are never conflated.
- [x] Relevant regressions pass, exact test totals and artifact hashes are saved, and no lifecycle gate is silently skipped.
- [x] No live orders, paid data, shared-data fixture pollution or shared-development strategy activation occurred.

**Present status: P0–P9 implemented and qualified in the isolated emulator. All three strategies automatically open and fully close trades. No shared-development assignment or live trading was activated. See section 10.8 and the verification report for exact evidence and test boundaries.**

### 9.1 Review-gap closure — version 0.2

| Reviewed gap | Resolved requirement | Qualification |
|---|---|---|
| Current candidate helper is symmetric, research target asymmetric | Section 2.0: separate versioned calculation and stream/checkpoint/parameter identity; no global detector change | P0/P3/P8 golden divergence and all saved original-clock events; full-host calculation identity |
| Legacy selection/direction/tightening can reject or alter new policies | Section 4.5: typed validated policy dispatch, distinct frozen DC EMA/trade side, inclusive crossings, new full-T monitoring | P4/P5 and M/B/S full-host cases; forged-evidence rejection and unchanged legacy behavior |
| Guard publication, assignment and readiness have ambiguous order | Section 3.1: service readiness followed by committed history/calibration/publication/assignment/activation saga | P1/P7 plus full-host month workflow; every crash boundary, late activation and missing guard |
| Five-session/six-month history lacks cross-session authority | Section 4.4: stable history command aggregate, immutable session receipts, explicit roster and committed read fences | P2/P3/P7 and multi-session full-host history/restart/roll/gap tests |

The revised requirements preserve the frozen strategy/filter comparisons, ES/Daily typed scope and historical reference separation. This is document-level consistency verification; numerical C# parity, actual actor registration and emulator lifecycle success must still be demonstrated by the implementation phases.

## 10. Implementation status — 2026-12-05

Overall status: **P0–P9 implemented and locally qualified; StartApplication/shutdown, all three automatic emulator lifecycles, recovery and historical parity pass**. Current evidence lives under `.test-results/es-daily-three-strategy-implementation/`. No paid data was requested, no live order was sent, no new assignment was activated and the running development API was not restarted.

| Phase | Delivered and verified | Status |
|---|---|---|
| P0 | Frozen research hashes, independent guard/filter references and explicit three-family exclusion before arbitration | Complete |
| P1 | Typed ES/Daily parameters; immutable monthly guard; publication/assignment/activation saga, month rollover and lost-reply/resume cases | Complete |
| P2 | Session/history actors, commands/events, reducers, repositories, committed source readers, fenced projectors and replay | Complete |
| P3 | Versioned original-asymmetric detector, ordered durable native inputs, causal EMA/ATR receipts and exact historical features/decisions | Complete |
| P4 | All three policies open through committed opportunities, ordinary selection, composition, funded risk and emulator execution | Complete |
| P5 | Actual-fill full-threshold trails, targets, tick-free calendar cutoff, source-loss protection and atomic financial capacity release | Complete |
| P6 | 25 full-host strategy cases: 22 automatic round trips and three deliberate H2 rejections; both bearish windows and morning entry choices | Complete |
| P7 | Startup/shutdown barrier, native WAL recovery, actor restart, source retry/conflict, history/month rollover, deployment lost replies and effect-once settlement | Complete within the tested isolated boundaries |
| P8 | 756 partitions / 289,758,979 prices; 530 bar and 355 raw trades; exact trade/month/annual parity | Complete |
| P9 | Backend provenance, Rust contracts/presentation regressions, on-demand runner and exact qualification report | Complete; shared-development activation remains a separate action |

The chronological notes below retain earlier failures and intermediate totals. They are superseded by section 10.8 for current status; a failed earlier run is not relabelled as successful.

The initial trade-unit baseline had five failures: missing settlement-command contract inventory/property-initialization coverage, a pre-symmetry detector expectation and an invalid null projection-execution fixture. Narrow test repairs pass without changing the existing symmetric detector or relaxing production validation. A separate analytics test used wall-clock weekend time for a stale-observation expectation even though freshness uses trading time; it now pins an open-session clock.

The first isolated full-host run exposed missing database component metadata for the newly registered parameter schemas. The catalog registration was corrected and the next run passed schema initialization. That run then failed `TradeSelectionRuntimeTests.Production_Function_over_NATS_projects_and_appends_Postgres_with_idempotent_replay` with `HostRecoveryRequired: Managed:Function.TradeSelectionPipelineFunction: stop timed out after 00:02:00`.

The test host explicitly sets `ApplicationStartup:AutoStartAfterBootstrap=false` and the test sends a business Function request without invoking StartApplication. The coordinated bootstrap correctly prevents business processing before activation, while shutdown cannot drain that queued request. The diagnostic rerun confirmed `actor bootstrap complete=True; business active=False; supervisor ready=True` and reproduced the same two-minute Function shutdown timeout. Its artifacts are `readiness-blocker.log` and `readiness-blocker.trx`. Do not bypass the barrier, enable live/provider services or relabel this as a passing full-host test.

Final unit regression results: **2,487 trade tests passed, one skipped; 1,516 analytics tests passed; 299 reference/parameter tests passed.** The skipped recorded-NoTrade test requires a hash-pinned exported workflow fixture; it was not relabelled as a pass. Existing emulator/transport/bootstrap component checks passed **26/26**. The focused new numerical/history suite passed **12/12**. Full-host preflight failed and was reproduced; the new strategy emulator lifecycle cases were not run. These counts are recorded separately to avoid double-counting overlapping focused and full-suite runs.

The prerequisite has now passed: `startapplication-fix-5.trx` completes real StartApplication against an isolated NATS broker and PostgreSQL, runs the Function request, and shuts down cleanly. The test-only startup adapter has no external provider dependencies. Shutdown rejects held messages without executing business work before activation; 408 shared tests pass. `es-daily-history-fullhost-6.trx` additionally uses real EMA/ATR actors and a committed session-to-history receipt through privately fenced durable projectors. P1/P2 runtime foundations now include both command actors, repositories, source read stores, source/assignment/calibration receipt checks and monthly calibration. P3 has an ordered pure session engine. P4/P5 have new evidence/selection and full-threshold monitoring foundations; activation, execution and full round-trip/recovery qualification remain in progress. Until those gates pass, no claim is made that any of the three requested strategies automatically opens or closes an emulator trade.

Machine-readable phase/test status is `.test-results/es-daily-three-strategy-implementation/qualification-status.json`; it must retain failed and skipped checks as well as passing ones.

### 10.1 Continuation evidence

The earlier failed runs above remain recorded for traceability and are resolved, not current blockers. Latest passing focused results include `es-daily-selection.trx` (79 tests), `es-daily-bundle.trx` (26 reference tests), and `es-daily-history-fullhost-6.trx` (one real actor history/indicator/handoff test). These overlap broader suites and must not be added to their totals. No automatic emulator opening/closing proof has been claimed. New selector bindings explicitly distinguish frozen DC EMA direction from order side, retain legacy direction validation, and reject unbound new-policy candidates.

### 10.2 Current continuation checks

`es-daily-pipeline-preflight-5.trx` passes both real Function and indicator/session/history/query cases together (2 tests, 42 seconds), with clean shutdown. The shutdown order now quiesces event/market intake while retaining command/query consumers until accepted handlers drain; `shutdown-quiescence-2.trx` passes 10 shared lifecycle tests and `managed-shutdown-quiescence-2.trx` passes 24 managed-lifecycle tests. The focused strategy/capacity suite passes 115 tests in `es-daily-capacity.trx`. `es-daily-deployment-build.log` and `es-daily-capacity-build-2.log` compile Core successfully without warnings. These are component and preflight checks; they do not establish the required three-strategy emulator round trips. Full-suite and emulator checks remain in progress.

### 10.3 Current regression and deployment continuation

`trade-full-current-3.trx` passes 2,541 tests with the previously recorded fixture-dependent NoTrade test skipped. `shared-full-current.trx` passes 409 tests; `reference-full-current.trx` passes 310; `analytics-full-current.trx` passes 1,516; `supervisor-full-current-3.trx` passes 74. The supervisor soak now exercises two complete synthetic pressure/recovery cycles and injected failures within a bounded deadline instead of assuming OS metrics collection sustains an arbitrary 20 Hz rate. Earlier failed runs remain evidence, not passing checks.

`es-daily-flatten-2.trx` passes 16 monitoring tests including all three policies' frozen normal/short-day no-tick cutoffs after serialization. `es-daily-composition-cap-2.trx` passes three policy-specific one-unit candidate tests. `es-daily-financial-cap.trx` passes 22 focused tests including missing/disabled/oversized fund limits and an already-held contract. Focused totals overlap broader suites and must not be summed with them.

The legacy Daily full-workflow preflight now reaches a real emulator opening fill (`existing-daily-opening-preflight-7.trx`), but that run fails its restart check because the test fixture retained the ledger writer lock. Fixture ownership has been corrected and the opening/restart check is being rerun. It is not evidence of a new-policy round trip. A new full-host test constructs six months of session histories through real indicator/session/history actors, then drives the deployment saga through publication, assignment and activation. Its first run was stopped to correct an undersized fixture deadline; its subsequent run is in progress. P1–P9 remain incomplete until the required qualification gates pass.

### 10.4 Latest qualification continuation

`es-daily-fast-deployment-opening-3.trx` passes all three checks: immutable recorded market-history prerequisites with real actor calibration; exact child/root publication, assignment and session activation through the deployment saga; and the legacy Daily actual emulator opening/restart preflight. The recorded-history fixture creates no trades, fills, positions, reserves or financial journals. The separate slow history test retains real indicator/session/history ingestion coverage. Typed PostgreSQL storage now includes the new ES/Daily table families, dependency order and actual nested root/workflow round trips (`es-daily-typed-schema-3.trx`: 20 passed). Publication/assignment effects wait for the exact committed query projection rather than assuming mutation acknowledgment implies projection visibility.

`trade-full-current-5.trx` passes 2,558 tests with one existing recorded-NoTrade fixture skip. `es-daily-deployment-resume.trx` passes three independent saga tests, including idempotent explicit resume retaining original receipts and operation identities. The full-host fault/resume fixture is being qualified separately. Rust library/parameter compatibility passes 96 tests with one ignored test; the broader Rust run exposed a missing native display getter for the ITI event's durable projection metadata, whose focused managed/native presenter parity now passes 2/2.

The new automatic round-trip fixtures publish actual strategy graphs, workflow activations and typed bundle versions; fund the isolated financial authority; generate real EMA/ATR cohorts; and submit source observations to the session actor. Orders must originate from committed strategy decisions and normal financial workflows. Catalog prerequisites and fault injection fixtures are being corrected during qualification. No new-policy round trip has passed yet. Live admission now requires the latest completed five-minute indicator cohort, and candidate planned loss uses the same tick-rounded trail as monitoring. No development assignment, live order or paid data request is authorized by these synthetic fixtures.

### 10.5 Automatic execution qualification continuation

The isolated StartApplication/shutdown preflights pass. Qualification subsequently fixed portfolio decisions entering legacy terminal-risk synchronization, a source-journal reader that fetched only the creation fact, and missing business IDs on newly created execution events. Existing journal bytes remain unchanged. The execution fixtures persist validated reconstruction routes, isolate assessment profiles, and activate the real daily-flatten worker through the persisted StartApplication flow. External market-worker subscription realization is explicitly simulated; durable intent ownership, preparations, source verification, orders, matching, positions and financial posting use their real implementations.

`es-daily-roundtrip-matrix-23.trx` records twelve actual automatic opening/closing executions across all three strategies: eight passed; four clock-cutoff cases closed correctly but failed an assertion against the price-journal monitor rather than the authoritative persisted exit plan. The assertion has been corrected; the expanded qualification adds early-close and active H2 acceptance/rejection cases. Five deployment fault cases now lose replies after real effects and verify resumed publication/assignment/activation does not duplicate versions or calibration. These expanded cases are not yet passing evidence.

`trade-full-current-6.trx` passes 2,576 tests with one existing recorded-fixture skip. Subsequent source-reader and execution-identity changes pass 108 focused tests in `es-daily-source-identities-current.trx`. Typed Rust contract regeneration now preserves nullable array elements and includes both optional monitoring records; its focused compatibility run passes 104 tests with two explicit ignored benchmarks. The broader Rust run and remaining plan gates are still in progress; none of these totals should be added together because focused checks overlap broader suites.

### 10.6 Durable native intake and full-archive qualification

The earlier statements that no new-policy round trip has passed are superseded by `es-daily-durable-intake-full-host-31.trx`: all 28 tests passed. This includes twelve normal automatic emulator round trips (all policies, exits and both bearish windows), six active H2 acceptance/rejection cases, a shortened-session cutoff, committed source/history prerequisites and five deployment lost-reply/resume boundaries. Every execution enters through the real deferred native-input worker and actor pipeline. External provider subscription realization and executable bid/ask fixtures remain explicitly isolated test adapters. No development assignment or live account was changed.

Native input capture is infrastructure-only until StartApplication activates business consumption. Original frozen EMA/ATR cohorts have a separate causal capture from the legacy morning policy; their numeric owner receipts are verified without replacing old inputs with current indicators. A bounded durable input outbox preserves original batch identities across retry/restart. Missing original indicator inputs block entry and mark history ineligible while raw source frames continue protecting existing positions. Native command retries retain 512 recent receipts plus durable original-command lookup, and checkpoints carry only the prior-five-session pressure context rather than duplicating the six-month calibration history.

Fresh source checks include 101 application tests, 409 shared tests, 311 reference tests, 1,519 analytics tests, 602 portfolio tests, 33 broker-account tests, 74 supervisor tests, 100 trade-broker tests and 224 NATS tests. Twenty-one existing NATS cases remain explicitly skipped. The Rust full run records 455 passed and 91 ignored tests; opt-in cases are not relabelled as passing. Focused counts overlap full suites. Final trade/full-host qualification remains underway.

P8 historical compatibility is now verified by `scripts/Research/Verify-EsDailyCSharpParity.py`: **756 partitions, 289,758,979 original price observations, 530 bar trades and 355 raw-tick trades**, with no trade, monthly or annual differences from the frozen three-family reference. These are the current C# actor calculation/monitoring implementations in a standalone offline replay, not 290 million broker executions. All raw/bar results remain separate. Exact archived compatibility costs are distinct from the full-host emulator's actual fills/commissions and ledger accounting. Completed-second replay inputs explicitly identify their source resolution; an initial replay-configuration error was corrected before parity was accepted.

The follow-up run `es-daily-final-full-host-32.log` exposed a three-minute deadline exhausted by an active H2 fixture delivering over 150 separately committed inputs during concurrent replay/build load. That failed run is retained. The expanded final suite uses a bounded eight-minute deadline for those fixtures and adds explicit zero-capacity/reserve assertions, original-input-loss protective closures, 15% entry/downside fallback, cold actor replay after favorable movement, and automatic daily/monthly activation. These additions remain unqualified until the final run passes; phase completion is not inferred from P8 parity.

Routing review also identified a legacy coexistence gap: an ordinary ITI Generate-complete event could still request the older automatic workflow after a new ES/Daily bundle was assigned. The backend now checks the explicit account/fund/portfolio ES/Daily assignment before permitting that older route. An assigned new bundle retains routing ownership even when disabled or retired, so disabling it cannot activate an older strategy. Missing/unavailable or mismatched assignment evidence fails visibly; no new assignment preserves prior routing. Other markets and horizons are unchanged. Seven application and two analytics regressions cover the owner/gate behavior; the latest complete suites pass 108 application and 1,521 analytics tests. Full-host fixtures additionally check the real assigned owner through that policy. Existing accepted positions retain their frozen exit ownership.

`typed-parameter-final.trx` passes 22 real storage cases. The latest complete trade suite passes 2,609 with one existing recorded-fixture skip. Final qualification is run serially because shared indicator owner streams must advance chronologically. The unchanged six-month actor-history case is retained from run32 if it passes; the expanded final rerun includes the affected lifecycle/routing/recovery cases and the real StartApplication Function preflight. The on-demand runner retains the entire suite for subsequent complete local qualifications.

### 10.7 Financial closure qualification

Run32 completed with 27/28 passing; only the active H2 fixture deadline failed. All six retained history/deployment fault cases passed. Run33's stronger zero-usage assertions then found a real accounting gap: opening settlement converted working capacity into position usage, but ordinary closing settlement did not release that position vector. Closed broker positions and correct cash alone therefore did not establish financial capacity closure. That failed run was stopped after reproducing the same defect; its log and abort status remain evidence.

Closing accounting now carries a full one-contract futures closure adjustment. The GeneralLedger actor verifies the exact committed closing command and the originally accepted opening, matching portfolio/fund, position, execution identities, contract and opposite filled quantity. It releases the original accepted vector inside the same financial transaction as the closing journal. Accepted deltas are persisted for projection replay; no risk reassessment, projection edit or historical journal rewrite is involved. Duplicate closes cannot release twice, and a later opening commission update retains the closed quantity. Appended close fields omit their default values from semantic JSON hashing, preserving historical opening hashes and old MessagePack readability.

The execution projector also now supplies the closing command UUID consistently: passing its event UUID prevented the numeric source reader from resolving the command-owned evidence. `capacity-close-portfolio-2.trx` passes 611 portfolio tests including nine new closure/ownership/replay/hash cases; `capacity-close-source-trade.trx` passes 143 focused trade tests including the corrected handoff. `es-daily-capacity-close-preflight-35.trx` passes a real morning automatic round trip with all financial capacity rows zero, flat broker/position state, reconciled cash/P&L and unchanged orders/journals/cash on retry. Run34, before the source-UUID correction, remains a failed preflight. The expanded full strategy matrix is now being qualified in run36; one passing preflight does not substitute for that matrix.

### 10.8 Final local qualification

P0–P9 are complete for the requested isolated emulator scope. [The verification report](ES-Daily-Three-Strategy-Implementation-Verification-2026-12-05.md) describes the implementation, exact boundaries and rerun provenance. The machine-readable `final-qualification.json` collector passes with 6,002 backend unit tests, 22 storage tests, 455 Rust tests and 35 distinct required full-host cases. Existing C# skips (22) and Rust ignored tests (91) are explicit and are not passing evidence.

Full-host coverage includes 22 actual automatic opening/closing executions and three active H2 rejections. Every successful lifecycle checks real fills, flat broker/positions, cash/P&L agreement, zero held/working/position capacity and reserves, and unchanged orders/journals/cash after retry. Source-loss cases keep their degraded health reason while closing exposure. The current run also passes the persisted StartApplication Function request and clean shutdown.

Evidence is combined by exact case identity: six unchanged history/deployment cases from run32, ten completed passing runtime cases from the aborted run36, eighteen passing cases from run37, and the corrected Entry15 case from run38. Run37 itself was 18 passed/1 failed; its old Entry15 fixture advanced the controlled clock while opening was in flight. Run38 fixes that sequencing and passes. This is not a claim that run37 or the entire on-demand script completed as one all-green job. All failed/aborted artifacts remain available.

Historical C# compatibility has zero mismatches across all 756 saved partitions; raw/bar economics remain separate from actual emulator accounting. No paid data, live orders, shared-development assignment activation or historical journal rewrite occurred. The running development API remained untouched. External provider/subscription realization and executable quotes are isolated adapters; these checks do not claim a live-provider or live-broker certification.
