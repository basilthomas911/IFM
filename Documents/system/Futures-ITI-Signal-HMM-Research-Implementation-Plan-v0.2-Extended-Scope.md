# Futures ITI Signal HMM Research Implementation Plan

Version 0.2 · 2026-11-29 · Planning only; every implementation phase is Not started

## 1. Baseline and boundaries

This plan implements the requirements of [research specification v0.3](Futures-ITI-Signal-HMM-Research-Specification-v0.1.md), aligned with [design v0.10](Futures-ITI-Signal-HMM-Design-v0.1.md). Specification SHA-256: `ae1fa8e8c613270f943cd93dcbf0574347d7ac6e025f5e64577625121d6de5f8`. Design SHA-256: `d0b44a58283180f153f251f8b76048a7b7e4b9a065af4935276cc3f060b995b3`. Filenames retain their original v0.1 suffix; the internal revisions above are the governing baseline. The reviewed Git baseline is `db2baf8b2ee4a5587072e87b80cf462fed210faa`; actual implementation must record its own source and algorithm revisions.

Creating this plan authorizes no application code, schema migration, runtime setting, model training, backtest execution, CI dispatch, broker command or development financial-data change. A later implementation request can authorize the relevant phase scope. Research gates below are objective completion conditions, not repeated approval prompts for routine work already authorized in that later scope.

All future output belongs to isolated research namespaces and credentials. No real fund/trade IDs, broker routes, development journals or live entry/exit rules may be used as output. Existing GitHub Actions remain manual-only; this plan adds or dispatches no workflows. Optional shadow/UI work is read-only and requires a separate explicit enablement action. Passing a phase never authorizes production trading.

The implementation should reuse the pinned C# detector, EMA/ATR accumulators and virtual stop policy where qualified. The one-minute OHLC Wilder ADX is required new research capability; existing legacy close-price/DX is not an acceptable substitute. Reuse of existing backtesting infrastructure must be qualified in Phase 0; this plan does not activate deferred broad backtesting plans or their reset/launch procedures.

## 2. Delivery sequence and evidence

| Phase | Research stage | Depends on | Deliverable | Status |
|---|---|---|---|---|
| P0 | R0 preparation | None | Source/dependency inventory, frozen inputs and holdout register | Not started |
| P1 | R0 foundation | P0 | Isolated run contracts, storage, controls and evidence layout | Not started |
| P2 | R0 qualification | P1 | Causal calendar/source/indicator adapter, qualified OHLC ADX | Not started |
| P3 | R1 | P2 | Deterministic episodes, projection, virtual stops and label replay | Not started |
| P4 | R2 fitting | P3 | Reproducible baselines, HMM/head and atomic bundles | Not started |
| P5 | R2 qualification | P4 | Frozen-fold comparison and final confirmation report | Not started |
| P6 | R3 policy construction | P5 | Native trigger audit, normalized policies and fixed wave population | Not started |
| P7 | R3 score/execution preparation | P6 | Qualified entry-period scores, quote simulator, planned flat and manifest | Not started |
| P8 | R3 validation | P7 | Candidate calibration and locked validation-selected tau | Not started |
| P9 | R3 held-out evaluation | P8 | Untouched entry-test economic report | Not started |
| P10 | R4 optional | P1–P5 plus explicit shadow enablement | Read-only backend shadow/query and Rust UI evidence | Not started |

P10 need not wait for P6–P9: observational UI inspection is separate from economic entry qualification. No UI dependency is required to run P0–P9. Interface/fixture design can proceed inside an authorized phase, but no downstream claim is accepted before its prerequisite gate passes.

Every phase report shall include input/output hashes, exact commands, runtime/library versions, test counts and outcomes, skipped/blocked checks with reasons, requirement/acceptance IDs, and reproducibility evidence. Completion means required tests passed and artifacts exist; a failed statistical gate is a valid negative research result, not successful qualification. A partial run must remain identifiable as partial. Execution Completed is distinct from a research qualification Passed: a completed negative report cannot satisfy a failed statistical gate. Track scope/case slices under AcceptanceClosure/v1 and use the final-closing table in section 14 before any stage claim.

## 3. P0 — freeze requirements, source inventory and data admission plan

**Purpose:** establish what can actually be built/replayed without changing research semantics or inspecting sealed outcomes.

**Deliverables**

- Inventory concrete detector/stop/EMA/ATR/legacy-ADX classes, source-stream ordering, calendar/roll providers, run-clock/replay support, storage/transport test facilities and available quote history. Identify additions versus reusable components.
- Create a frozen manifest schema, source/configuration inventory and dependency/gap register. Preserve all dates, timeframes, policy versions, defaults and gates from specification v0.3; do not silently substitute easier data or execution assumptions.
- Register the four fixed model research folds and untouched October confirmation partition. Record who/what has accessed outcome-derived reports. Register a distinct untouched contiguous entry-test block and preceding validation allocation; entry calibration uses labels, so those access boundaries count too. Define HoldoutAccess/v1 roles, partition grants and release-lock conditions before replay jobs exist.
- Inventory required actual-contract tick/quote/cost/multiplier evidence and availability mode. Data admission may inspect provenance/continuity; it must not expose sealed outcome summaries to model/threshold selection.

**Tests and validation**

- Validate design/spec fingerprints, unique requirement IDs and AT-01–AT-28 coverage mapping.
- Check dataset contract/date coverage and prehistory against the exact [2025-11-01,2026-11-01) model interval, without substituting second bars for ordered labels.
- Exercise manifest rejection examples for absent calendar, unsupported formulas, invalid instruments, missing quote evidence and incompatible source revisions. These are admission fixtures, not fabricated market evidence.
- Confirm holdouts are genuinely untouched. If a prescribed holdout has already influenced selection, record that failure and require a preregistered revised experiment with a fresh holdout; never claim it became untouched again.

**Exit gate:** requirements/input inventory and manifest layout are concrete; every missing dependency has a named implementation/data failure. No empirical or economic acceptance is claimed from inventory alone. Absence of future entry data may leave R0–R2 possible while blocking R3 advancement.

## 4. P1 — isolated research contracts, persistence and run lifecycle

**Requirements:** OWN-01–03, DATA-01–03, QUAL-01; supporting SRC/TIME schemas. **Acceptance slices:** AT-07, AT-11, AT-13, AT-16, AT-25, AT-27–28. Schema/control slices close here; model, UI and operational slices close only at their listed later phases.

**Deliverables**

- Versioned manifest, observation, indicator, episode, forecast, outcome, bundle and report records, with research-only run/contract/policy identities.
- Research coordinator and semantic StartReplay/FitModel/EvaluateModel/RunEntryComparison/CancelResearchRun contracts; read-only status/evidence/history/report queries. Bind actual actors/routes to the ownership described in the specification, not production trade-actor verbs.
- Isolated persistent storage and transport prefixes, idempotency, cancellation/partial-run states, checkpoint compatibility checks and immutable artifact publication. Keep terminal labels separate from probability/currentness. Implement HoldoutAccess/v1 and an AcceptanceClosure/v1 evidence ledger before any real-data label job can run.

**Tests and validation**

- Unit: schema validation, null-score reasons, terminal-versus-active fields, idempotent operation receipts, incompatible bundles/checkpoints and cancellation state transitions.
- Integration: real serializer/transport/storage round trips in isolated test resources, duplicate/redelivery and restart recovery; atomic bundle/query watermark behavior.
- Isolation: reject live/development output namespaces and verify credentials lack financial/broker writes; use route spies/denials to prove zero trade-command dispatch. Do not prove isolation by issuing real orders.
- Run cancellation shall stop research work, preserve identifiable partial artifacts and never cancel a trading order.
- Holdout negative integration tests: query/export/UI endpoints, logs, direct readers and alternate manifests cannot reveal sealed raw/outcome-derived rows. Scope-controlled replay can write sealed artifacts without leaking them. Changed artifact/partition hashes and stale release grants are rejected. Denial logs omit sensitive payloads. Simulate each research/October/entry-validation/entry-test release boundary and prove it requires its own lock.
- Acceptance-ledger tests reject missing, Failed or Deferred mandatory slices, distinguish fixture parity from recorded-source parity, and keep unrequested R4 NotRequested. R2 correctness must not wait for R3 economics or UI tests.
- Offline bounded-queue/fault fixtures declare capacities and prove admitted-identity accounting, bounded pending work, controlled cancellation and fail-closed publication. These do not close full OperationalPressure/v1 shadow evidence.

**Exit gate:** lifecycle/serialization/control slices pass, HoldoutAccess/v1 negative tests pass before P3 real-data label production, no production write path exists and no success state conceals partial/failed output. Later model/UI/operational slices remain Deferred, not implicitly Passed.

## 5. P2 — source/calendar adapter and qualified indicators

**Requirements:** SRC-01–04, TIME-01–03, TIME-05, IND-01–05, FEAT-01–03. **Acceptance:** AT-08, AT-09; supporting AT-11.

**Deliverables**

- Immutable ES session/holiday/early-close and roll manifests, actual-contract source identity/continuity adapter, completed-bar aggregation and causal availability joins.
- Qualified five-minute ATR14 and EMA20/50/200 using existing accumulators; new one-minute OHLC Wilder ADX14/DI and adjacent-bar ADX change with distinct configuration identity.
- Recorded versus simulated availability modes, exact bar-boundary ordering, readiness/freshness, missing/empty interval handling, source provenance and warmup/resume support.

**Tests and validation**

- Unit: independent formula fixtures; EMA SMA seed at 20/50/200; ATR14 seed/smoothing; ADX 28-bar readiness and 29-bar change; zero denominators and directional-movement ties. Never compare the new ADX to legacy DX as if they were equivalent.
- Replay integration: ticks→bars→snapshots with shared timestamps, late publication, unavailable inputs, gaps, ordinary closures and contract rolls. Check 630-second DC ATR admission separately from feature freshness and 30-second virtual-stop default.
- Negative cases: legacy ADX configuration rejected; no daily-bar substitution; no fabricated OHLC; no future bar/availability mutation changes an earlier snapshot.
- Calendar fixtures: regular sessions, DST, holidays, early closes and invalid/absent records; last expected five-minute interval and one-interval ADX lag rules.

**Exit gate:** point-in-time indicator evidence is reproducible and matches the stated 200/14/29 readiness. Missing history yields named unavailable/admission results rather than invented values.

## 6. P3 — episode/label replay, target projection and per-tick stop

**Requirements:** ITI-01–03, EP-01–02, EXT-01–04, STOP-01–03, LIFE-01–03, OWN-02–03, DATA-03. **Acceptance:** AT-01–AT-10, with numeric support AT-11.

**Deliverables**

- Shared-detector event reconstruction, seed provenance/exclusion, genuine-DC episode IDs and the exact per-tick virtual stop using stable research position identity.
- NextFavorableTickExtension/v1 cloned-state projection, raw/grid stop audit fields and deterministic terminal/censoring records.
- Serialized tick/event transition and checkpoint/replay mechanism; update HMM observation history exactly once even for terminal/after-resolution events. Filtering itself is qualified in P4.

**Tests and validation**

- Golden upward/downward successes and stop-first branches from AT-02–AT-05: exact prices/stops/event types, strict >1δ and equality stop triggers.
- Boundary tests: half-δ latch, ratchet/no loosening, no-ITI-event stop, non-grid ATR/binary64-to-decimal conversion, no legacy 10-point fallback and nearest projection without durable search events.
- Integration: source duplicate/redelivery, old terminal/new-DC order, target consumed once, bootstrap exclusion, session timers, rolls/gaps, deterministic restart and incompatible-checkpoint rejection.
- Compare uninterrupted and interrupted replay outputs by source identity/revision and numeric tolerances; independently recompute worked-path stop arithmetic rather than merely snapshot implementation output. Run blocked-consumer/burst fixtures to prove deterministic event accounting and terminal order; actual alpha parity remains a P4 slice. Real-data outcomes and derived audit summaries must remain sealed under P1 access rules.

**Exit gate:** deterministic R1 label/stop/detector/recovery slices pass and censored/ambiguous evidence is retained. HMM alpha/model-artifact and recorded-shadow slices remain Deferred until P4/P10. No real entry/fill or P&L is inferred from a binary episode label.

## 7. P4 — baselines, HMM/head fitting and atomic model artifacts

**Requirements:** MOD-01–02, FIT-01–06, FEAT-01–03, DATA-02; EVAL-01–02 candidate definitions. **Acceptance:** AT-11, AT-12; terminal-state continuation AT-07.

**Deliverables**

- Fit historical-rate and identical-direct-feature logistic baselines first, then K=3 mixed-emission HMM plus logistic probability head; retain auxiliary next-event distribution separately.
- Freeze transforms, feature/category order, seeds [11,29,47], variance/scale floors, objective/convergence settings, regularization grid and chronological label availability exactly as specified.
- Atomic bundles and shared forward-only inference, masked-term handling and predeclared context/refresh/ADX diagnostics.

**Tests and validation**

- Numeric unit fixtures: categorical alpha=[15/17,2/17] and next-event vector [337,129,107,96,96,85]/850; logistic ln(3) fixture; independent mixed-emission/masked-term and normalized-row calculations.
- Verify nonnegative finite alpha sums within 1e−12, p in [0,1], and offline/inference parity within absolute 1e−10. Design example probabilities are illustrative, never model-output expectations.
- Fit/replay integration: artifact round trip, category-order corruption rejected, missing head inputs null, seeded repeatability, no smoothing/future transforms/late labels crossing splits and explicit nonconvergence failure.
- Check that the direct baseline receives every direct head feature and only omits alpha; no artificially weak comparator or unequal eligible cohort. Repeat uninterrupted/interrupted and burst/blocked-consumer fixtures with actual filtered alpha and loaded artifacts. Close the R2 numeric/recovery slices, while recorded-source operational parity remains deferred to P10.

**Exit gate:** reproducible fits and inference pass technical checks. No claim of HMM value or entry usefulness precedes P5. Freeze the primary procedure before opening research test reports.

## 8. P5 — chronological predictor qualification and untouched confirmation

**Requirements:** FIT-01–06, EVAL-01–05. **Acceptance:** AT-12 plus P1–P4 technical evidence.

**Deliverables**

- Automated fixed-fold runner, validation-selected baseline evidence, pooled/monthly DC-anchor and episode-balanced snapshot metrics, calibration/coverage and diagnostic reports.
- Reproduce the four June–September 2026 research test months using the specification's exact six-month HMM/one-month head partitions. Head months split by calendar sessions, first floor(0.70N) training, rest validation, minimum ten/five sessions.
- Final bundle fits the prescribed March–August HMM and September head partitions; keep October outcomes sealed until that bundle/report manifest is locked. Access scopes must permit earlier test months in later training only as prescribed, without manual procedure changes based on test reports.

**Tests and validation**

- Independently check Brier/log-loss calculations, fixed ten-bin ECE, 1/N wave weights, sparse/empty evidence behavior and paired session-block bootstrap (10,000 replicates, seed 20261129).
- Audit training/validation/test access and outcome availability; rerun deterministic report fixtures to ensure no mislabeled terminal predictions or changed denominators. Exercise actual primary-procedure/final-bundle release locks, denied premature queries and the scoped report gate; fixture-only parity and deferred R3/R4 evidence cannot be mislabeled as a whole-system pass.
- Research gates: >=95% coverage on qualified complete-history sessions plus unconditional coverage; >=1,000 resolved numeric DC anchors, >=100 each outcome, >=30 sessions across all four research months; >=2% relative Brier improvement over validation-selected non-HMM baseline, no worse log loss, paired Brier-difference upper 95% bound<0, DC ECE<=0.05.
- Final gates: >=100 resolved DC anchors, >=20 each outcome, >=10 sessions; positive Brier improvement, no worse log loss and DC ECE<=0.05. Subgroup claims need >=100 waves and >=20 each outcome.
- Report all predeclared diagnostics and fast/slow groups from head-training median duration; never choose a new primary model using test performance.

**Exit gate:** technical and empirical conditions all pass for R2-qualified HMM claims. Insufficient data, failure of incremental value or final confirmation yields an explicit negative/insufficient report and blocks advancement as a qualified HMM into P6–P9. Keep simpler-baseline evidence; do not quietly rescue the experiment by tuning on test data or dropping difficult cohorts.

## 9. P6 — native trigger audit and normalized entry candidates

**Requirements:** ENTRY-01–05, supporting ENTRY-06, ENTRY-14 and DATA-03; specification Section 10 policy definitions. **Acceptance:** AT-14, AT-15, AT-18–AT-20.

**Deliverables**

- ExistingTriggerAudit/v1 using pinned native arm/pending/consumed/release behavior, including native initialization arming, extension-time/post-stop triggers and permitted retry evidence. Missing workflow/outcome evidence returns AuditUnavailable.
- Separate QuarterThresholdNormalized/v2, ProbabilityLedEntry/v2 and ProbabilityMatchedEvents/v2 candidate evaluators. Document research overlays rather than claiming full-strategy replication.
- Requalify R3 actual-date source/calendar/roll/availability/warmup inputs with the P2/P3 engines, including dates outside the model year; reconstruct genuine DC membership before freezing CommonWaveSet. Keep native real-data audit outputs sealed by partition. P7 must verify these input hashes again before scoring.
- Frozen CommonWaveSet, source-admission/exclusion ledger, direction gate and independent identical-capital portfolios. Require trade side to equal scored wave and the pinned EMA-derived RegimeDirection; ADX composite context cannot substitute for side eligibility.

**Tests and validation**

- Quarter-threshold boundaries: δ=8 signed move 2 fails, >2 may pass if all native checks pass; native direction controls its sign. Compare genuine helper behavior through isolated replay inputs.
- Preserve native audit bootstrap/extension/retry behavior while normalized policies reject bootstrap/terminal entries and apply one attempt. The normalized cap never changes audit output.
- DirectionMismatch/DirectionUnavailable cases, p=tau acceptance, null/terminal rejection and matched-event restrictions.
- Population invariance across tau, alignment, risk/capital blocks and missing head scores. Known complete-history no-trades stay zero; unknown source/execution/position evidence never becomes zero or disappears from the denominator.

**Exit gate:** the audit and normalized policies are visibly distinct; every common wave has stable membership and a policy-specific candidate/rejection trace. No simulated financial fills are claimed from candidate events alone.

## 10. P7 — entry-period scores, isolated execution and entry manifest

**Requirements:** ENTRY-04–07, ENTRY-09–11, ENTRY-14–15, DATA-01, DATA-03; preserve SRC/TIME evidence. **Acceptance slices:** AT-16, AT-20–21, AT-23–26. Full financial/report closure occurs at P9.

**Deliverables**

- EntryResearchManifest pinning CommonWaveSet, separate holdout boundaries, qualified model/score references, direction/audit evidence, clock/merge rule, size/latency/quote wait, planned flat, capital/risk, fees/slippage/multipliers and output isolation.
- **Explicit entry-score generation:** create EntryScoreMap/v1 for entry validation/test partitions. Default to one qualified frozen bundle across both, without retraining. Lock assignments before entry-validation inspection; require every training/preprocessing/regularization cutoff before its assigned partition starts. Return EntryScoreUnavailable if no qualified causal bundle exists, never use fitted scores.
- Verify P6 entry-date input qualification against exact tick/calendar/roll/availability/indicator hashes; repeat qualification if inputs differ. Replay the actual entry dates with P2/P3 plus P4 inference and persist immutable score/input/bundle/partition evidence. Entry-test outcomes and scores stay sealed. This is explicit work, not an assumption that the original model-year reports contain future entry scores.
- Implement EconomicRestart/v1: economic attempts do not resume partial financial state. Failed/Cancelled attempts retain immutable partial output; restart the whole affected comparison partition from initial capital/cursor under the same locked manifest in a fresh attempt namespace, including all validation candidates or the locked test policies. Only a report and attempt-completion state committed atomically can be consumed.
- ResearchExecutionClock/v1 and quote-driven fills/positions/P&L in an isolated research ledger, not the running broker emulator or development portfolio.
- ResearchPlannedFlat/v1 and common exit rules carrying DC stops: plannedFlat=min(15:55 Eastern, final session cutoff−60 seconds), valid only inside an open interval. Prediction episodes/labels continue to their original full-session cutoff.

**Tests and validation**

- Entry-score tests prove fit/transform/regularization cutoffs, deterministic bundle assignment and actual-date warmup. Mutating future data cannot change earlier scores; incompatible bundles/checkpoints cannot cross partitions. Missing qualification/map blocks P8; sealed test artifacts cannot be queried.
- Decisions honor score availability: recorded scores must have been Current; HistoricalOnly cannot enter. Full 1-second execution latency starts at DecisionTime, not an earlier source event; simulated zero feed/inference latency is clearly labeled and not mixed with recorded-latency variants.
- Merge tests: proven same-source ordering; conservative cross-stream ties; terminal before a co-timed entry quote; closures/planned-flat cancellations before fills; same-time quote/timeout handling; reproducible raw timestamp precision/order evidence.
- Quote tests: contract/session, positive noncrossed prices, market age<=1 second, displayed selected-side size>=quantity, 1-second quote wait and known-data timeout versus missing history. Default one ES contract/one normalized attempt; no partial/depth model silently enabled.
- Execution tests: buy=ask+adverse slippage, sell=bid−adverse slippage, verified multiplier and costs without double counting, pending-entry cancellation on terminal/flat, actual position retained until executed exit.
- Regular/early-close flat fixtures; no inaccessible pre-close fills after closure; failed exits remain unresolved. Assert explicitly that planned-flat trade closure does not terminate the predictive episode or rewrite its label.
- Reconcile simulator cash/positions/fees/P&L solely within the isolated research ledger; value drawdown with fresh liquidation-side quotes and fail incomplete valuations.
- Inject cancellation/crashes after order acceptance, fill mutation, fee/cash/position changes and before/after report commit. A failed attempt cannot appear completed, be financially resumed or be combined with a later attempt. Fresh whole-partition reruns match clean semantic outputs (ignore only attempt IDs/physical timestamps); no duplicate fills/fees or stale risk reservations. General episode checkpoints are not financial checkpoints.

**Exit gate:** simulator/isolation/restart technical slices pass, qualified immutable EntryScoreMap/v1 outputs exist, all required manifest fields are present and premature release tests pass. P8 cannot consume missing/in-sample/unqualified scores. Full entry-test economics/report recovery remains Deferred to P9. Missing quotes/costs yield InsufficientExecutionData; absent fresh entry holdout yields EntryHoldoutUnavailable. A partial signal-only report cannot be accepted as completed trade economics.

## 11. P8 — candidate calibration and validation-only entry selection

**Requirements:** ENTRY-07–08, ENTRY-12, ENTRY-14–15, DATA-03; EVAL metric/uncertainty definitions. **Acceptance slices:** AT-15, AT-17, AT-20, AT-22–26. Entry-test closure is P9, not P8.

**Deliverables**

- Consume only P7 qualified EntryScoreMap/v1 artifacts. A missing map, wrong partition/bundle or unavailable actual-date inputs fails admission before calibration. Release entry-validation artifacts only after bundle/clock/selection-protocol lock; entry-test artifacts remain sealed.
- CandidateScoreSet fixed independently of tau, orders, fills or risk acceptance: numeric preterminal scores satisfying the specification's shared wave-side/window/plannedFlat/source/EMA/ATR conditions.
- Per-policy validation panels for all candidate scores, later-than-DC scores and candidate scores with p>=tau; preserve missing/null-score coverage separately.
- A locked validation selection manifest identifying the selected primary probability tau and matched-event diagnostic settings before entry-test outcomes are opened.

**Tests and validation**

- Weight 1/N per wave within each panel; check sparse bins, repeated event correlation, outcome availability and separate source label versus actual trade-exit evidence.
- Each required panel needs >=100 distinct resolved waves, >=20 each outcome, >=10 sessions and ten-bin episode-balanced ECE<=0.05. A DC-only calibration pass does not qualify later-event entries.
- Use tau grid [0.50,0.55,0.60,0.65,0.70,0.75,0.80,0.85,0.90]. Each economic candidate also needs >=30 completed validation entries and >=5 sessions; calibration minima still apply. Never lower one gate to meet another.
- Among qualified candidates maximize validation net expectancy per fixed CommonWaveSet wave, then lower maximum drawdown, then higher tau for ties within 1e−10. Validate no-trade zero versus unknown handling and threshold selection independently from the simulator implementation.
- Enforce out-of-sample score provenance and no access to entry-test/October qualification outcomes for entry tuning. Rejected alternate manifests/direct reads must not bypass the lock. Crash/cancel during validation selection reruns the whole comparison partition under the same settings, not a favorable subset of tau candidates. If execution evidence is unavailable, allow only clearly labeled signal diagnostics and no P&L-optimal tau/winner claim.

**Exit gate:** a threshold qualifies on prior validation, all settings/cohorts are locked and the separate entry test remains untouched. EntryCalibrationFailed/EntryCalibrationInsufficient or no qualified candidate stops the entry-winner experiment. Do not search an expanded grid after inspecting the test set.

## 12. P9 — untouched entry test and economic report

**Requirements:** ENTRY-07–15, DATA-03, QUAL-01; existing EVAL uncertainty rules. **Acceptance closure:** AT-17, AT-20–26, AT-28 for R3 plus P6–P8 prerequisite slices.

**Deliverables**

- Execute the frozen normalized baseline, probability and matched-event policies on the separate untouched entry test, retaining the native audit report as a distinct trigger comparison.
- Report every fixed-set wave, independent portfolio state, entry/exit evidence, no-trade reason, labels versus holding-period exits, unresolved exposure, net expectancy per wave/per trade, P&L, marked drawdown and missed successful waves.
- Publish primary result and direction/EMA/ADX/matched-event diagnostics with full provenance; never select a new winning variant from test results.

**Tests and validation**

- Verify score-map/manifest consistency and release entry-test access only after tau/cohort/execution lock. Repeat all three ENTRY-12 calibration panels on untouched test with tau locked; same sample/ECE rules and no refitting.
- Economic gate: complete evidence for every common wave; >=100 resolved candidate entries and >=20 sessions; positive net expectancy per fixed wave; paired improvement versus QuarterThresholdNormalized/v2 with session-block 95% interval entirely above zero; no breach of the predeclared capital/drawdown limit.
- Paired bootstrap uses whole entry-test sessions, 10,000 replicates/seed 20261129 and matched wave P&L including known no-trades. Unknown exposure/data prevents completed acceptance rather than being assigned zero.
- Reconcile report totals with isolated order/fill/cash/position records and independently verify multiplier, commissions/slippage and market-value drawdown arithmetic. Inject report-publication/cancellation faults with the actual report gate, prove atomic completion/idempotent publication, and compare a fresh whole-test-partition restart with a clean run. No cross-attempt output may be merged.
- Cross-check existing native audit differences, retry overlays, direction blocks, entry timings and planned-flat exits are disclosed, not presented as a full replication of the current strategy.

**Exit gate:** either a supported research result satisfying every predeclared gate, or an explicit negative/insufficient result with reasons. Failed test results do not permit tau/horizon/data changes on the same holdout. Even a passing economic report cannot enable a production trigger.

## 13. P10 — optional observe-only backend and Rust UI verification

**Requirements:** TIME-04, OWN-01–03, DATA-01–03, QUAL-01, MOD/LIFE inference semantics. **Acceptance closure:** AT-07, AT-11, AT-13, AT-16, AT-25, AT-27–28 for requested R4 scope. R2 fixture parity alone does not close recorded-source shadow evidence.

**Deliverables**

- Backend shadow context consuming existing ordered source/qualified indicators without altering source detector, trade workflows or execution settings. Use only a technically and empirically qualified frozen bundle.
- Research-only queries and Rust UI views for probability/revision, episode/outcome, input lineage, stop state, source/publication timestamps, currentness and unavailable reasons.
- Explicitly gated enable/disable controls for research observation only; existing Submit/Update/Cancel/Remove rules remain unchanged.

**Tests and validation**

- Backend integration: recorded live availability and source watermark replay, restart/duplicate/gap recovery, atomic query state, no active score after a known terminal, Current versus HistoricalOnly and no fabricated operational parity from synthetic timing.
- Rust UI unit/presentation tests: null/unready, Active/Resolved/Censored, probability versus observed 0/1, stale historical score versus current source/stop state, formatting/lineage and error rendering.
- UI integration using deterministic research fixtures: inspect upward/downward success and failure evidence, delayed score, unavailable feature, terminal history and reconnect. Existing trading buttons/eligibility cannot change because of an HMM score.
- OperationalPressure/v1 isolated tests declare R/B/M/D/C and bounded in-flight allowance before load: ten minutes at R, one minute at 2R, 30 seconds blocked consumption. Reconcile every admitted identity to processed-once/durable pending/explicit failure; check configured memory/queue/spill high-watermarks, cancellation by C, source/terminal ordering and alpha parity. Saturation recovers through durable backpressure/replay or aborts fail-closed with declared gaps; never silently drop ticks or publish Current across unproven continuity. Record latency distributions without inventing a universal SLA. Synthetic load fixtures are not market/economic evidence.
- Query/UI/export/log paths must continue to deny sealed partitions, while explicit R4 evidence publication is permitted only under its own scope. The acceptance ledger cannot label unrequested UI/operational evidence Passed.
- Opt-in running-stack smoke only after separately authorized shadow enablement: verify research health/evidence, zero broker/trade-command dispatch and isolated storage. No real order is placed to prove isolation. Cleanly disable shadow without stopping production services.

**Exit gate:** UI displays backend facts accurately, recorded-source parity and full OperationalPressure/v1 invariants pass, holdout/query boundaries remain intact and the observation path has no execution authority. Economic qualification remains a separate P9 conclusion; shadow/UI success cannot substitute for it.

## 14. Requirement and test coverage matrix

Each range is inclusive; implementation reports must expand it into individual requirement/case outcomes. A cross-cutting case may be verified in multiple phases, but none may be omitted.

| Specification requirements | Primary phases | Acceptance cases |
|---|---|---|
| SRC-01–04 | P0, P2 | AT-08, AT-09 |
| TIME-01–05 | P2, P3, P7, P10 | AT-07–09, AT-13, AT-23 |
| ITI-01–03; EP-01–02 | P3 | AT-01–07 |
| EXT-01–04; STOP-01–03 | P3 | AT-02–06, AT-10 |
| IND-01–05; FEAT-01–03 | P2, P4 | AT-08, AT-11 |
| MOD-01–02; LIFE-01–03 | P3, P4, P10 | AT-07, AT-11, AT-13 |
| OWN-01–02; DATA-01–02 | P1, P3, P4, P10 | AT-07, AT-11, AT-13, AT-16 |
| FIT-01–06; EVAL-01–05 | P4, P5 | AT-11, AT-12 |
| ENTRY-01–05 | P6 | AT-14, AT-15, AT-18–20 |
| ENTRY-06 | P7 | AT-16, AT-21 |
| ENTRY-07–08; ENTRY-12 | P7, P8, P9 | AT-15, AT-17, AT-22 |
| ENTRY-09–11 | P7 | AT-16, AT-20, AT-21, AT-23 |
| ENTRY-13 | P9 | AT-17, AT-20–23 |
| DATA-03 | P1, P3, P5, P7–P10 | AT-25 |
| ENTRY-14 | P6–P9 | AT-24 |
| ENTRY-15 | P7–P9 | AT-26 |
| OWN-03 | P1, P3, P4, P10 | AT-27 |
| QUAL-01 | P1, P5, P9, P10 | AT-28 |

### 14.1 AcceptanceClosure/v1 final ownership

This table defines closure **by claimed scope**, not a promise that every case is fully implemented in its earliest phase. Store case ID/scope/phase slice/closing phase/artifact hash/status in the evidence ledger. Allowed statuses are NotStarted, Deferred, Passed, Failed, Blocked and NotRequested for optional R4. An early phase passes only its completed slices; later slices stay Deferred. Scope-specific revalidation is mandatory when changed inputs/code affect prior evidence.

| Case | Earlier evidence / partial phase | Mandatory closing point |
|---|---|---|
| AT-01 | P2 source identity fixtures | P3: R1 vocabulary/initialization replay. |
| AT-02 | P2 qualified inputs | P3: R1 upward-success path. |
| AT-03 | P2 qualified inputs | P3: R1 downward-success path. |
| AT-04 | P2 qualified inputs | P3: R1 upward-failure branch. |
| AT-05 | P2 qualified inputs | P3: R1 downward-failure branch. |
| AT-06 | P1 input/schema checks | P3: R1 real-policy stop boundaries. |
| AT-07 | P1 persistence; P3 detector/episode replay | P4: R2 actual-alpha recovery; P10 adds R4 recorded-shadow recovery if requested. |
| AT-08 | P2 R0 formulas/causality | P2: R0 qualification; P7 must revalidate actual R3 score-map inputs. |
| AT-09 | P2 calendar/source tests | P3: R1 episode cutoff/roll behavior. |
| AT-10 | P2 detector-state input validity | P3: R1 nearest bounded projection. |
| AT-11 | P1 schema/atomic envelope; P4 loaded-artifact numeric fixtures | P4: R2 offline/inference fixture parity; P10: R4 recorded-source live parity if requested. |
| AT-12 | P4 fit/selection technical checks | P5: R2 actual fold, metric and report evidence. |
| AT-13 | P1 query/watermark/schema slices | P10: requested R4 UI/currentness evidence; P1 queries may pass without UI. |
| AT-14 | P3 signal provenance | P6: R3 strict quarter-threshold/native-condition tests. |
| AT-15 | P6 policy/event eligibility | P8: R3 validation selection and score-consumer behavior. |
| AT-16 | P1 storage/route isolation | P7: R3 execution/isolation; P10 adds requested R4 no-trade-route verification. |
| AT-17 | P7 manifest/execution; P8 validation lock | P9: R3 untouched-test economic/report gate. |
| AT-18 | P1 frozen-input schemas | P6: R3 native audit initialization, late triggers and retries. |
| AT-19 | P2 pinned EMA inputs | P6: R3 wave-side mismatch and audit distinction. |
| AT-20 | P6 fixed-set invariance; P7 simulator no-trade/unknown handling | P9: R3 actual fixed-denominator totals and paired comparisons. |
| AT-21 | P2 calendar; P6 candidate constraints | P7: R3 planned-flat/label-horizon separation. |
| AT-22 | P8 validation candidate panels | P9: R3 selected-tau untouched-test panels, without retuning. |
| AT-23 | P7 synthetic/recorded-score clocks and tied-event fixtures | P9: R3 frozen end-to-end entry-test ordering evidence. |
| AT-24 | P6 actual entry-date qualification; P7 score producer/map | P8: R3 consumer rejects missing/unqualified map; P9 verifies locked map unchanged. |
| AT-25 | P0 access/release design | P1: R0 negative access controls before labels; P5/P8/P9/P10 must verify their actual release boundaries. |
| AT-26 | P7 simulator crash/cancel and restart fixtures | P9: R3 actual report atomicity and clean-versus-fresh-attempt semantic parity. |
| AT-27 | P1 bounded queue; P3 event accounting; P4 alpha parity | P4 closes offline R2 slices; P10 closes full R4 operational-pressure manifest if requested. |
| AT-28 | P1 ledger/report-gate unit fixtures | P5 closes R2 report scope; P9 closes R3; P10 closes requested R4 without altering earlier scope claims. |

R2 correctness requires mandatory R0–R2 slices only; it must not depend on P6–P9 economics or P10 UI. R3 requires all mandatory R3 slices, including later-event calibration and actual financial/report evidence. R4 requires recorded-source/operational/UI slices and is NotRequested until explicitly enabled. A successful test executable does not override a Failed or Deferred slice. A Completed negative research report is valid execution output but never a Passed qualification. Missing/skipped mandatory evidence blocks the relevant claim, not an unrelated completed earlier scope.

## 15. Test placement, execution policy and phase handoff

Prefer existing appropriate test projects after verifying their actual ownership/dependencies at implementation time:

- [Market-data analytics unit tests](../../TomasAI.IFM.Domain.MarketData.Analytics.UnitTests/TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.csproj): detector adapters, bar/indicator formulas, projection and model numerics where the project layering permits.
- [Trade-domain unit tests](../../TomasAI.IFM.Domain.Trade.UnitTests/TomasAI.IFM.Domain.Trade.UnitTests.csproj): reused stop/native-entry behavior and normalized policy boundaries, without adding market-data-to-trade coupling solely for tests.
- [Storage integration tests](../../TomasAI.IFM.Application.Storage.IntegrationTests/TomasAI.IFM.Application.Storage.IntegrationTests.csproj): compatible research persistence and serializer integration. Use isolated transport/storage resources; do not assume the development stack is safe test storage.
- [Rust eGui workspace](../../TomasAI.IFM.UI.Rust.eGui/Cargo.toml) and [Rust UI workspace](../../TomasAI.IFM.UI.Rust/Cargo.toml): only later read-only display/contract regression coverage; inspect existing harness ownership before placing tests.

If existing project layering cannot accommodate a research suite, propose the smallest appropriately owned test project during the authorized implementation; record the reason and exact commands rather than inventing test-project names here. Run focused meaningful unit tests first, then relevant integration/replay/UI suites once their dependencies exist. Broaden only for affected shared source changes or unresolved concerns. No blanket rebuild, live recovery drill, automatic service restart or GitHub workflow run is implied by this plan.

A phase handoff must list completed requirements, exact artifacts and hashes, tests/commands/results, qualified data range/cohorts, holds/negative findings and the next phase's concrete prerequisites. Never mark a statistical gate passed because a test executable ran successfully. Preserve enough ordered evidence to reproduce a result from a clean research namespace without touching development history.

## 16. Plan completion status

This revision updates the plan and aligns its source design/specification documents only. All P0–P10 implementation phases remain Not started. Delivery-evidence additions preserve the original HMM folds, probability target, stop rules and entry-research numerical gates. No application tests, fitting, historical runs, shadow services, migrations, CI jobs or trade triggers are implemented/executed here; document-level consistency checks are not runtime qualification. Future research work follows the staged dependencies and evidence gates above; production trading remains outside this plan.
