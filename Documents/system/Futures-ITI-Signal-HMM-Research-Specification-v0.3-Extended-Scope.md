# Futures ITI Signal HMM Research Specification

Version 0.3 · 2026-11-29 · Draft research specification; implementation pending

## 1. Purpose, authority and research boundary

This specification translates [HMM design Draft v0.10](Futures-ITI-Signal-HMM-Design-v0.1.md) into testable research requirements. Source design SHA-256: `d0b44a58283180f153f251f8b76048a7b7e4b9a065af4935276cc3f060b995b3`. Reviewed source baseline: `db2baf8b2ee4a5587072e87b80cf462fed210faa`. Future implementation must pin actual source revisions and reconcile semantic changes before generating labels. The linked design supplies rationale and illustrative worked examples; a mismatch requires an explicit revision, never a silent fallback.

MUST/SHALL denotes a requirement. Contract/operation/owner names below are proposed research interfaces, not existing APIs. This document authorizes no implementation, workflow dispatch, broker order or development-data mutation.

The predictor shall estimate the probability that an unresolved ITI wave reaches its **first qualifying TrendOvershootExtended before its trailing stop, session cutoff or opposite DC**, using information available at each scored event. Research shall first compare predictions with non-HMM baselines, then separately compare probability-led entry against an explicitly normalized research variant of the strict **0.25 × locked threshold** rule through classical historical backtesting, while preserving a distinct faithful native-trigger audit.

| Stage | Required output | Gate |
|---|---|---|
| R0: qualify inputs | Hashed source, availability, calendar/roll and indicator manifests | Required evidence complete; invalid sources rejected. |
| R1: reconstruct episodes | Ordered detector events, per-tick virtual stops and immutable labels | Deterministic cases and restart parity pass. |
| R2: qualify predictor | Atomic model bundles, chronological predictions and baseline/calibration reports | Fixed empirical gates pass, or a reproducible negative result is recorded. |
| R3: entry backtest | Separate entry manifest, isolated simulated ledger and paired policy report | Qualified R2 model; separate holdout and execution-data qualification. |
| R4: optional shadow/UI | Backend-owned read-only scores, history, lineage and currentness | Separately enabled later; no execution authority. |

Future implementation requires a separate action request. Live entry/exit triggers, Submit/Update/Cancel behavior, broker routes, fund accounting, development fixtures and production configuration are outside scope. Passing a research gate does not authorize trading or establish profitability.

## 2. Source, instrument, calendar and time

**SRC-01.** Use actual ES contract trade ticks with versioned product, tick size and currency. Never mix ES/MES or a back-adjusted continuous price path into trigger labels. Second bars may supply qualified warmup/robustness data, not ambiguous tick-order labels.

**SRC-02.** Source identity shall include dataset, publisher/instrument, actual contract, epoch, source sequence/ordinal and tick ID; events add event ID/emission index. Retain repeated prices/events and deduplicate by immutable identity. Equal timestamps use source order. Continuity checks must respect the source's sequence semantics, not assume arbitrary provider numbers are contiguous.

**SRC-03.** The market-data adapter owns a mandatory immutable `ResearchSessionCalendar/v1` derived from CME ES product/holiday schedules: trading value date, ordered open intervals/breaks, UTC open/cutoff, exchange timezone, source publication evidence and hash. Pin calendar and roll-map files in every run. Missing/conflicting coverage yields CalendarUnavailable; regular FuturesTradingValueDate rules cannot replace holiday/early-close overrides.

**SRC-04.** Sessions are [open, cutoff); expire before a boundary tick at cutoff. Rolls/unrecoverable gaps censor unresolved episodes and start declared segments. Do not span episodes across sessions/contracts or silently use continuation-adjusted warmup. Calendar/roll artifacts are required inputs, not presumed already available.

**TIME-01.** Primary scores are event-time estimates: feature cutoff t and outcome origin are the current ordered tick's market time/state after terminal checks. Bars must be closed and available by t. Freeze references before asynchronous scoring; delayed processing must not read later cache values.

**TIME-02.** Bars use [open, close). At a boundary finalize the earlier bar using preceding ticks, apply proven-predecessor eligible publications, then process boundary ticks. Equal timestamps without ordering evidence cannot backdate availability; defer publication eligibility to a later proven observation.

**TIME-03.** Use predictor-ingestion/commit availability, not calculation time alone. Each comparison fold uses RecordedAvailability throughout, or `SimulatedAvailability/v1` throughout with availability = bar close + 1 second if history is absent. Synthetic timing supports algorithmic research, not operational parity. Never mix modes or backdate real publications silently.

**TIME-04.** Shadow scores are Current only when contiguous, no later admitted tick remains queued at the publication gate, the episode remains unresolved at the watermark, and source-to-publication delay <=1 second. Otherwise archive HistoricalOnly and suppress the current-score projection. Reconcile known terminals before publication. Indicator closes alone do not revise forecasts; the next ITI event does.

**TIME-05.** Replay and virtual shadow stop clocks equal ordered tick market time, using tick-derived virtual position/price timestamps. Record receipt/publication times separately. This virtual-clock convention shall never be applied to real execution positions.

## 3. Vocabulary, initialization and outcomes

| Model symbol | Canonical event | Source enum |
|---|---|---|
| 0 | TrendDirectionChanged | 2 |
| 1 | TrendExtremeChanged | 1 |
| 2 | TrendReversalChanged | 3 |
| 3 | TrendOvershootExtended | 7 |
| 4 | TrendOvershootReversal | 8 |
| 5 | Trending | 0 |

**ITI-01.** Map explicitly; never cast enum ordinals. Legacy documentation aliases TrendOvershootExteneded/Tranding resolve to canonical names only. PredictedIntervalChanged/HoldTradeChanged/InTradeChanged are not observations. Reject unsupported schemas/vocabularies.

**ITI-02.** A new-frame upward DC/group 0 is an initialization seed. Identify it from prior-state/contract/timeframe/effective-frame provenance, not enum/group alone. Preserve audit evidence but exclude seeds from episodes, six-symbol HMM observations and labels. Wait for a genuine directional crossing. A verified restart resumes state; missing history cannot create a manufactured confirmed DC.

**ITI-03.** The Daily tracker is separate from indicator bar durations. Reuse pinned FuturesItiSignalCompute behavior, including one final classified event per evaluation. A future multi-emission implementation requires versioned source ordering.

**EP-01.** At a genuine DC create deterministic episode/wave/source identities; capture s=+1 up/−1 down, P0, positive locked five-minute ATR δ and lineage, target/stop versions, stable virtual position/leg identity and cutoff. Generate virtual research episodes even when the real strategy rejects an entry.

| First terminal condition | Label | Reason |
|---|---|---|
| First qualifying extension | 1 | OvershootReached |
| Active virtual stop reached | 0 | StopTriggered |
| Session cutoff first | 0 | SessionExpired |
| Opposite DC first | 0 | WaveInvalidated |
| Roll/gap/ambiguous order prevents a valid label | null | DataCensored with detailed cause |

**EP-02.** Labels and forecasts are separate immutable records. Censored outcomes are excluded from binary training/metrics. A label 0 is not necessarily a cash loss; observed labels never rewrite earlier probabilities.

## 4. Exact extension, projection and stop

**EXT-01.** Success requires the final same-wave TrendOvershootExtended: structural ExtremeChanged and finite `BandLevel = s × (price−P0)/δ > 1`. Equality is not success. Pin default band=0.20δ and actual implementation version.

**EXT-02.** Opposite DC has priority. Up-wave extreme/reversal branches require overshoot first; an extreme then needs price>=prior extreme+band. Earlier Daily moves can emit Trending. Down-wave extreme/reversal branches do not require prior overshoot; an additional lower-extreme branch accepts price<prior extreme with movement >=band from the current anchor. Final enrichment promotes structural modes only when BandLevel>1. Preserve this asymmetry.

**EXT-03.** Extreme updates both extreme/reversal; reversal updates reversal only; Trending preserves both. Every emitted event updates the band anchor. DC/structural extreme updates set the opposite directional trigger one δ from that price; reversal/Trending preserve it. Do not substitute a symmetric ±δ touch rule.

**EXT-04.** `NextFavorableTickExtension/v1`: clone post-current-tick detector state, hold command time/context fixed, and independently test grid prices farther in the favorable direction. Select the nearest same-wave OvershootExtended candidate. Never advance the clone through search prices. Search through the first grid price strictly above max(P0+δ, extreme+band, current price) for up, or strictly below min(P0−δ, extreme−band, current price) for down. Validate nearest eligibility, state hash and revision. Invalid/nonfinite/domain-inconsistent state or no bounded result yields TargetProjectionUnavailable and a null full score; no distance imputation or durable search events.

**STOP-01.** Use FuturesTrailingStopModel with separately owned virtual state under proposed `DailyFuturesLockedAtrHalfTrail/v1`. Virtual opening and DailyFuturesEntry.DcPrice both equal P0; δ remains locked. Missing entry metadata must fail admission rather than use the legacy 10-point fallback.

| Operation | Required rule |
|---|---|
| Initialize | E=P0, tightened=false, stop=P0−sδ. |
| Fresh price | Long E=max(E,price); short E=min(E,price). |
| Tighten | Latch permanently when s(E−P0)>=δ/2. |
| Distance D | δ before latch, δ/2 after latch. |
| Ratchet | raw=E−sD; long stop=max(prior stop,raw); short stop=min(prior stop,raw). |
| Trigger | Fresh tick with s(price−stop)<=0, including equality. |

**STOP-02.** Update every source tick, including no-event ticks. Preserve existing open/non-Close phase, UTC/future timestamp and configured MaximumDataAgeSeconds checks (default 30), evaluated under TIME-05. Stale prices cannot advance E or establish a trigger; recover or censor. Tightening/ratcheting apply immediately on the fresh tick.

**STOP-03.** Use decimal prices/stops, existing binary64 detector conversions/comparisons, original threshold bits and the existing C# decimal cast for entry δ. Do not round δ/bands/raw stops or add epsilon. Audit effective grid triggers as floor(raw stop/tick)×tick for long, ceiling for short; this is not a broker amendment. Convert model features only after raw arithmetic. Test non-grid ATR and conversion boundaries.

## 5. Indicator and feature contracts

### 5.1 Formulas and readiness

| Series | Required calculation | Minimum readiness |
|---|---|---|
| Five-minute EMA20/50/200 | Existing `ema-sma-seed-v1`: first N closes form SMA seed, then prior+2/(N+1)×(close−prior). | 200 valid completed five-minute observations; all EMAs ready. |
| Five-minute ATR14 | TR first=high−low; later=max(high−low,abs(high−prior close),abs(low−prior close)); seed mean of 14 TRs; then (13×prior ATR+TR)/14. | 14 valid bars, positive/ready/valid ATR; baseline-ratio readiness is not an extra gate. |
| One-minute ADX14/DI | Proposed `adx-ohlc-wilder-14-v1` below. | ADX after 28 bars; adjacent ADX change after at least 29. |

**IND-01.** OHLC ADX: UpMove=high−prior high; DownMove=prior low−low. +DM is positive UpMove strictly greater than DownMove; −DM is symmetric; ties set both zero. TR uses prior close. Seed smoothed TR/DM with sums of 14 transitions, then prior−prior/14+current. DI=100×smoothed DM/smoothed TR (both zero if TR zero). DX=100×abs(+DI−−DI)/(+DI+−DI), or zero if denominator zero. ADX seed=mean of first 14 ready DX, then (13×prior ADX+DX)/14.

**IND-02.** Existing `adx-legacy-compatible-v1` close-price/DX is not IND-01. A qualified OHLC producer/adapter is required future work; never relabel a cache to bypass formula qualification. Pin configuration IDs and source hashes. No daily-bar EMA/ATR/ADX input is required.

**IND-03.** Use valid non-provisional completed bars. Distinguish Empty/Missing; never invent OHLC. Missing/invalid intervals stop readiness until recovered. Adjacent ADX change cannot skip an unexpected missing/empty interval. Preserve same-contract accumulator state across normal scheduled closures, using adjacent scheduled trading intervals. Reset/rewarm after unrecoverable gaps or contract changes.

**IND-04.** DC ATR must be the detector-captured value with matching contract, positive finite δ, UTC observed/calculated times<=DC time and observed age<=630 seconds. Never recompute a later ATR for a historical label.

**IND-05.** `FeatureFreshness/v1`: scheduled closes satisfy close+1 second<=event time t and available-at<=t. Five-minute EMA/ATR require the latest expected interval, allowing zero missing expected intervals. One-minute ADX may lag by at most one interval but needs adjacent ready ADX values for change. Scheduled breaks create no missing-bar penalties. A required Empty interval makes the full feature unavailable without implying corruption. Keep this rule separate from DC admission and stop freshness.

### 5.2 Context and features

**FEAT-01.** EMA state: Bullish if EMA20>EMA50>EMA200, Bearish if reversed, Mixed for other ready orderings, Unknown if unready. Composite context checks readiness first, then StronglyBullish for bullish EMAs, ADX>=25 and +DI>−DI; StronglyBearish symmetrically; RangeboundCandidate if ADX<20; Transitional otherwise. The 20/25 thresholds are research settings, not entry permissions.

| Feature | Definition |
|---|---|
| event_type; market_context; direction | Explicit vocabulary, five context categories, s=±1. |
| adx_1m; adx_change_1m | ADX/100; adjacent ready one-minute ADX difference/100. |
| di_balance_1m; aligned_di_balance_1m | (+DI−−DI)/(+DI+−DI), zero only for two ready zero values; aligned=s×raw balance. |
| ema_20_50_gap; ema_50_200_gap | Five-minute EMA differences/latest eligible positive five-minute ATR. |
| stop_distance; target_distance | s×(price−stop)/locked δ; s×(projected target−price)/locked δ. |
| stop_tightened; favorable_excursion | Latch; s×(E−P0)/locked δ. |
| elapsed | ln(1+seconds since previous accepted event); first segment event/equal-time difference=0. |
| time_remaining | Clip((cutoff−event time)/(cutoff−session open),0,1), actual calendar duration. |

**FEAT-02.** EMA normalization intentionally uses current ATR; geometry uses DC-locked ATR. Store both references; later ATR never amends stop/extension labels.

**FEAT-03.** Missing/stale/invalid/unready/unprojectable head inputs produce probability null and reason, not zero values. HMM inference continues with unavailable continuous terms masked and context Unknown. Feature outages do not erase valid source labels or reset alpha. Event-only fallback is a separately trained/model-identified baseline. Repeated snapshots are not independent new confirmations.

## 6. Model, lifecycle and ownership

**MOD-01.** K=3; categorical event/context emissions and diagonal-Gaussian direction, ADX/change, raw DI, both EMA gaps and elapsed. Factor terms by state in log space. Numeric-Gaussian direction and repeated context are explicit v1 approximations subject to diagnostics. Forward filter only: first emission uses pi; later prior=alpha×A, multiply emissions and normalize. Smoothing is permitted only during HMM training.

**MOD-02.** Logistic head uses K−1 filtered probabilities, event, direction, stop/target distances, stop phase, excursion, remaining time, ADX/change, aligned DI, both EMA gaps and context. p=sigmoid(linear predictor). Pin category/reference order, feature order and transforms. Schema mismatch fails, never silently reorders. Auxiliary next-event distribution alpha×A×event emissions is a diagnostic, not the first-passage score.

**LIFE-01.** Per tick: enforce cutoff; advance detector/virtual stop; establish old episode terminal outcome; update alpha exactly once for every accepted non-bootstrap event including terminal/after-resolution events; process any genuine DC's new episode; publish terminal and/or eligible nonterminal records. A DC may publish old terminal then distinct new episode score. No active forecast for an episode on its terminal tick; no-event stop ticks still resolve.

**LIFE-02.** New episode initialization cannot trigger its own positive-distance stop. Coincident stop/opposite DC uses StopTriggered when its predicate holds. Unresolvable target/stop order is censored. First extension is consumed once. Every unresolved accepted event produces a numeric or explicit null revision. Retain historical forecasts unchanged.

**LIFE-03.** Reset alpha at session, contract/tracker, incompatible artifact/policy or unrecoverable-gap segment boundaries. Normal DC does not reset it. Activate complete bundles only at session boundaries after old episodes close.

| Proposed owner | Responsibility |
|---|---|
| Research coordinator | Validate manifests; run deterministic replay/fitting/evaluation; isolate artifacts. |
| Source/indicator adapter | Contiguous ticks, causal snapshots, calendar/contract/formula qualification. |
| Serialized context per run/contract/tracker/policy | Alpha, episode, virtual stop and coordinated tick/event transitions. |
| Fitter/evaluator | Atomic bundles, baseline comparisons and reports; no trading-command access. |
| Query/projection owner | Read-only scores/history/currentness/evidence, consistent source watermark. |
| Rust UI, if later implemented | Display backend results; no duplicate stop/eligibility logic or trade-button changes. |

**OWN-01.** Proposed research operations: StartReplay, FitModel, EvaluateModel, RunEntryComparison, CancelResearchRun. Queries: GetRunStatus, GetEpisodeEvidence, GetForecastHistory, GetComparisonReport. These are research-only interfaces, not production trade-actor verbs. Runs have immutable input hash/idempotency key and Created/Validating/Running/Completed/Failed/Cancelled states. Research cancellation cannot cancel a trading order.

**OWN-02.** Checkpoint alpha/bundle, detector-state reference/hash, causal indicator references, episode/target revision, E/latch/stop, virtual identity, source epoch/sequence and publication revision. Resume only compatible state; recoverable gaps pause current publication until replay, unrecoverable gaps censor/reset. Idempotent replay/publication must match uninterrupted output. Economic attempts follow ENTRY-15 whole-partition restart rather than resuming financial state from these episode checkpoints.

## 7. Data records and isolation

| Record | Mandatory contents |
|---|---|
| ResearchManifest | Run/schema; design/spec/source hashes; dataset/availability/calendar/roll references; contracts/tick sizes; formulas/policies; folds/seeds/selection; output namespace. |
| OrderedObservation | Immutable tick/event IDs, epoch/ordinal/emission, market/receipt/availability times, contract/price and initialization provenance. |
| IndicatorSnapshot | Formula/hash, bar open/close/availability, contract/roll, values/readiness/validity, seed/checkpoint and gaps. |
| EpisodeState | DC/wave/episode IDs, direction/P0/threshold bits and decimal conversion, ATR/cutoff, E/latch/stop, target/state hash/revision, watermark. |
| ForecastRevision | Immutable identity, source/episode/event, raw features/lineage, schema/bundle/alpha, probability or null/reason, event/publication times and currentness. |
| EpisodeResolution | Episode, terminal source/time, label/reason/censoring and outcome availability. |
| ModelBundle | HMM/head/both transforms, schemas/vocabularies/policies/formulas, fit settings/objective trace, boundaries/activation and hashes. |
| ComparisonReport | Cohorts/exclusions, candidates/baselines/selection, metrics/intervals, manifests, replay and gate evidence. |

**DATA-01.** Mandatory run-specific research namespaces and credentials/routes without broker or development financial-ledger write permissions. Research orders/fills/journals are isolated artifacts: no shared development fund/trade IDs, no production-table output, no fabricated live financial events.

**DATA-02.** Publish artifacts atomically; never swap HMM/head/transforms independently. Separate episode state (Unresolved/Resolved/Censored), score availability and publication currentness (Current/HistoricalOnly). A terminal label never occupies an active probability field. Each query snapshot identifies its committed source watermark.

## 8. Frozen fitting experiment

**FIT-01.** Required trading-value-date coverage is [2025-11-01,2026-11-01), plus verified earlier warmup. Missing coverage yields DatasetNotQualified; date changes require preregistered revision. All ranges below are half-open complete-session partitions.

| Fold | HMM and its transforms | Head month | Test month |
|---|---|---|---|
| 1 | 2025-11-01 to 2026-05-01 | 2026-05-01 to 2026-06-01 | 2026-06-01 to 2026-07-01 |
| 2 | 2025-12-01 to 2026-06-01 | 2026-06-01 to 2026-07-01 | 2026-07-01 to 2026-08-01 |
| 3 | 2026-01-01 to 2026-07-01 | 2026-07-01 to 2026-08-01 | 2026-08-01 to 2026-09-01 |
| 4 | 2026-02-01 to 2026-08-01 | 2026-08-01 to 2026-09-01 | 2026-09-01 to 2026-10-01 |
| Final | 2026-03-01 to 2026-09-01 | 2026-09-01 to 2026-10-01 | 2026-10-01 to 2026-11-01 |

**FIT-02.** Head month: first floor(0.70N) calendar sessions training, rest validation; minimum ten/five sessions respectively. Keep whole waves in one partition; purge labels unavailable before fit cutoff/validation start. Reset alpha by session. Numeric transforms use training mean/population standard deviation, scale floor 1e−6; HMM transforms fit its six months, head transforms fit head-training sessions only. Missing values do not become zero measurements. Head weights=1/N eligible numeric snapshots per wave; HMM likelihood is event-weighted.

**FIT-03.** Seeds [11,29,47]; uniform initial pi/transitions; categorical Dirichlet(1) initialization using pinned PRNG; continuous means from K distinct seeded complete training observations, unit initial standardized variances. Record PRNG/state/observation IDs; insufficient observations fail. Masked dimension updates use observed weighted terms; zero observed weight retains the prior parameter.

**FIT-04.** Baum–Welch: categorical/transition pseudocount 1, variance floor 1e−4, maximum 200 iterations; converge after five consecutive relative penalized-objective changes<=1e−6. Reject nonfinite values/decrease>relative 1e−8. Objective=observed-sequence log likelihood plus matching log-prior terms under variance constraint; relative denominator=max(1,abs(prior objective)). Select converged seed by highest per-event objective, smaller seed for ties within 1e−10; none yields ModelFitFailed. Store objective trace/numerical runtime versions.

**FIT-05.** Logistic objective=mean episode-balanced log loss+lambda/2×coefficient squared norm, intercept unpenalized. Lambda grid [0.001,0.01,0.1,1,10]; validation DC Brier, then log loss, then larger lambda for ties within 1e−10. L-BFGS gradient-infinity tolerance 1e−6, maximum 1,000 iterations; reject nonconvergence. No validation refit or extra calibrator. Rate baseline=(successes+1)/(episodes+2), head-training episodes only.

**FIT-06.** Freeze primary settings before opening research tests. Prior test months enter later training only through the fixed table. Final October labels stay sealed until the final bundle/report manifest is locked. A failed confirmation requires a new experiment/fresh holdout, never tuning against October.

## 9. Model evaluation and acceptance

**EVAL-01.** Compare historical rate, direct-feature logistic, event-only-HMM+geometry diagnostic and full contextual model. Direct logistic gets every direct full-head feature with the same transforms/weights/selection; only alpha is absent. Select strongest non-HMM baseline on validation DC Brier, then log loss, then simpler rate for ties within 1e−10. Compare identical eligible episodes/snapshots; report independent baseline coverage separately. Valid outcomes persist despite score outages.

**EVAL-02.** Predeclared diagnostics: remove context/EMA gaps; refresh-only context likelihood; paired one-minute/five-minute ADX. Refresh-only consumes the context categorical term when constituent snapshot identity changes and each indicator continuous term when its source/derived identity changes. Both EMA gaps refresh when EMA or denominator ATR changes; ADX-change identity includes both ADX snapshots. First segment event consumes all ready terms; omitted likelihood factor=1. Event/direction/elapsed remain per-event; head uses latest eligible values. Train each diagnostic with its exact likelihood. ADX variants recompute ADX-derived context while holding five-minute ATR/EMA, labels and source path fixed; report common-cohort metrics plus coverage. No diagnostic replaces the frozen primary model after test inspection.

**EVAL-03.** DC metrics use one initial numeric anchor per episode; missing DC scores cannot be replaced later. Snapshot metrics weight w=1/N numeric eligible nonterminal forecasts per wave; terminal/null revisions excluded from N but reported in coverage. Brier=weighted mean (p−y)^2; log loss=weighted mean negative binary log likelihood, clipping p to [1e−12,1−1e−12] for that metric only. Empty denominator yields InsufficientEvidence.

**EVAL-04.** ECE: ten fixed equal-width bins [0,0.1), …, [0.9,1]; sum bin weight/total weight×abs(weighted mean p−weighted mean y). Never merge/hide sparse bins (<30 distinct episodes); display counts/uncertainty without a bin-specific claim. DC ECE is the R2 gate; general snapshot ECE is an R2 diagnostic. R3 entry use additionally requires the mandatory candidate-event calibration cohorts in ENTRY-12; a DC-only pass is insufficient.

**EVAL-05.** Paired session-block bootstrap: 10,000 replicates, seed 20261129; resample whole sessions within each month with replacement, preserving paired predictions and all episodes. Preserve original monthly session counts, pool weighted records rather than averaging month metrics, and use linear-interpolated 2.5th/97.5th percentiles. Difference=full Brier−baseline Brier; relative improvement=(baseline−full)/baseline. Zero-Brier baseline favors simpler model. Final confirmation bootstraps its own month only. Use session blocks for calibration uncertainty too.

| Gate | Required result |
|---|---|
| R2 correctness | All mandatory R0–R2 slices pass under QUAL-01; R3 economics and optional R4 UI are not prerequisites for R2. |
| Numerical | Finite nonnegative alpha, sum within 1e−12 of 1; p in [0,1]; offline/live fixtures within absolute 1e−10. |
| Coverage | >=95% numeric DC anchors and unresolved event snapshots on complete-source sessions with required warmup supplied; disclose unconditional coverage/all exclusions. |
| Research sample | All four research test months; >=1,000 resolved numeric DC anchors, >=100 each outcome, >=30 sessions. |
| HMM value | Pooled DC Brier improvement>=2% over validation-selected non-HMM baseline, no worse log loss, paired 95% difference upper bound<0. |
| R2 calibration | Pooled research DC ECE<=0.05; R3 has separate ENTRY-12 candidate-event gates. |
| Subgroup claim | >=100 episodes and >=20 each outcome per direction/context subgroup; otherwise InsufficientEvidence. |
| Final confirmation | >=100 resolved DC anchors, >=20 each outcome, >=10 sessions; positive Brier improvement, no worse log loss, DC ECE<=0.05. |

These are preregistered research settings, not market standards or proven performance. Publish monthly/direction/context results, exclusions, seeds and hashes. Fast/slow episode groups use the head-training median duration (fast<=median), never a test-derived threshold.

## 10. Probability-led entry research

### 10.1 Faithful audit versus normalized economic comparison

**ENTRY-01.** Probability-led timing is compared with **strict signedMove>0.25×δ (25%, not 0.25%)**: δ=8 requires >2 points, equality fails. Separate the faithful existing-trigger audit from the normalized economic experiment; never label a modified rule as a full reproduction of the current strategy.

| Contract / policy | Required behavior |
|---|---|
| ExistingTriggerAudit/v1 | Use pinned DailyFuturesEntryRules and surrounding eligibility/lifecycle checks in isolated replay. Preserve native RegimeDirection, DC wait, allowed continuation modes including TrendOvershootExtended, entry window, pending/consumed state and release/retry after definitive pre-order failure. Report triggers even at/after research-episode resolution. This is a trigger audit, not a full-strategy P&L replication. |
| QuarterThresholdNormalized/v2 | Use native quarter-distance and non-distance entry checks, then impose common research overlays: wave-side alignment, preterminal eligibility, planned-flat boundary and one attempt per wave. Keep the carried DC stop. Explicitly log every departure from the native audit; do not claim identical retry, exit or actual-position-stop behavior. |
| ProbabilityLedEntry/v2 | Same common overlays and shared non-timing checks, but replace quarter-distance, DC waiting and continuation-only restrictions with first numeric p>=tau at a genuine DC or later accepted nonterminal event. |
| ProbabilityMatchedEvents/v2 | Same as probability-led, restricted to the normalized quarter policy's non-distance event eligibility. Report separately to isolate the effect of changed candidate-event timing. |

**ENTRY-02.** The native audit also preserves any native initialization-DC arming behavior; the predictor's bootstrap exclusion is not retroactively applied to it. Such audit-only initialization waves have no prediction episode and are outside CommonWaveSet. Native audit retry evidence must come from frozen workflow/outcome history. If needed native states/outcomes are unavailable, return AuditUnavailable; never invent an order failure/retry sequence. Audit late triggers get ExtensionTimeTrigger, PostStopTrigger or other explicit resolution context; they remain visible even though normalized policies cannot enter then. Native failures do not consume the normalized policies' attempt budget. The comparison is entry-rule research under common virtual exits, not a backtest of the entire existing live strategy.

**ENTRY-03.** The traded side must equal scored wave sign s at every candidate. Require pinned five-minute EMA-derived RegimeDirection Up for s=+1 and Down for s=−1; do not use ADX composite context as a replacement regime-direction gate. A disagreement yields DirectionMismatch/no entry for all normalized policies; Mixed/Unknown yields DirectionUnavailable. Native audit preserves its original direction and records disagreements. Market context can still affect the research score for any wave, but no probability about a down wave may authorize an up trade. Opposing-side trading needs its own prediction/experiment.

### 10.2 Fixed comparison population and capital

**ENTRY-04.** Before applying policies, freeze CommonWaveSet: every genuine non-initialization ES DC in the manifest's sessions/contracts, identified solely by qualified source/calendar/roll membership. Do not select waves by tau, later score availability, direction agreement, realized outcome, risk acceptance, retry success or fill availability. Preserve an exclusion ledger for records that fail source admission; unqualified source history prevents a complete economic claim rather than silently improving the denominator.

Each normalized policy evaluates the same CommonWaveSet in its own portfolio with identical initial capital, risk/capital configuration, entry window and one-attempt limit. A changing portfolio can block an entry but cannot remove its wave from the common denominator. Shared indicator checks use the same qualified EMA/ATR inputs; ADX/head unavailability blocks only probability decisions and is reported, not retrofitted into baseline eligibility. No mutable live fund/workflow state is consulted.

Known complete-history no-entry/risk-blocked/direction-mismatch waves contribute zero trade P&L. Missing execution evidence, interrupted source or unresolved exposure is Unknown, never zero. Economic acceptance requires complete source admission and resolved/no-trade evidence for every wave in CommonWaveSet; reports may show incomplete results but cannot declare a winner. Net expectancy per wave divides by the fixed set size, independently of threshold or policy. Report a matched-numeric-score diagnostic separately; it cannot replace this primary denominator.

### 10.3 Stop path, planned liquidation and label separation

**ENTRY-05.** Retain the DC-anchored E/latch/stop and first-extension detector rule after entry. Never reset stop to the chosen fill. Reject normalized entry if the episode is already terminal or terminates before fill. A separately anchored stop needs new labels/model. Actual trade P&L uses the actual simulated entry/exit and costs, not the DC success label.

**ENTRY-06.** `ResearchPlannedFlat/v1` sets plannedFlat=min(15:55 America/New_York on the trading value date, final session cutoff−60 seconds). It must lie inside a qualified open interval; otherwise the session is invalid for economic admission. Native EntryAllowed's regular interval remains [09:30,15:55) Eastern; normalized entry must additionally be before plannedFlat. At plannedFlat cancel pending entry attempts and request liquidation of open research positions. Early-close overrides are research overlays, not claims about the native helper.

Exit at the first of extension, stop, opposite DC or plannedFlat. Planned flat does not create an ITI event or resolve the prediction episode. Model labels/scores continue to their original full-session horizon; a later extension can therefore label a wave success after its research trade has already closed. Report this distinction and do not advertise the original probability as probability of reaching extension before planned flat. Predicting the actual holding-period target would require a new horizon/model variant.

Continue executing an already requested exit while the market is open. Default exit quote wait is 1 second after its 1-second execution latency. A missing exit, gap, roll or market closure leaves explicit unresolved exposure; never fill at an inaccessible last pre-close quote, invent liquidation or set its P&L to zero. This fails completed economic acceptance. The 60-second pre-close buffer permits ordinary planned execution but does not guarantee liquidity. Source cutoff still expires the prediction episode independently.

### 10.4 Entry manifest, threshold selection and execution timeline

**ENTRY-07.** Freeze EntryResearchManifest before selection: qualified out-of-sample bundles/scores, CommonWaveSet hash, chronological training/validation/test sessions, sealed-test policy, direction provider/configuration, audit evidence, candidate grid/objective/ties, calibration cohorts, clock/merge policy, latency/quote timeout/size, planned flat, sizing/risk/initial capital, fees/slippage/multiplier evidence, exits/calendar/rolls and isolated namespace. Missing fields yield EntryManifestInvalid. Do not tune entries on the original HMM October confirmation month; after HMM inspection it is not a fresh entry holdout. Require separate untouched contiguous entry-test sessions and preceding validation excluded from score-generating model fits. If unavailable, EntryHoldoutUnavailable. All score/model/threshold choices are causal walk-forward results.

**ENTRY-08.** Proposed tau grid=[0.50,0.55,0.60,0.65,0.70,0.75,0.80,0.85,0.90]. Select among validation-qualified candidates by highest net expectancy per CommonWaveSet wave (known no-trade=0), then lower maximum drawdown, then higher tau for ties within 1e−10. Require >=30 resolved validation entries and >=5 sessions per candidate, complete economic evidence and the later-event calibration gates below. Freeze winner before any entry-test inspection. Without execution evidence, report signal-only diagnostics and do not select a P&L-optimal tau. Changes require a new manifest before test access.

**ENTRY-09.** `ResearchExecutionClock/v1` is an explicitly simulated event-time feed: real historical trade/quote market timestamps are the simulated availability times (zero feed latency); retain actual receipt timestamps as provenance, never relabel them. Predictor indicators still obey the declared RecordedAvailability or SimulatedAvailability contract. A recorded score becomes usable only if it was originally published Current under TIME-04, and only at its actual publication time; HistoricalOnly scores cannot trigger a recorded-score research entry; a synthetic event-time score becomes usable at its source event time with declared zero inference delay. DecisionTime=max(candidate event time, score-available time) for probability entries; normalized quarter decisions use event time. Recheck all common conditions and episode state at DecisionTime. Fixed order eligibility=DecisionTime+1 second. Do not silently measure latency from an earlier event when the score arrived later.

The default event-time-feed assumption is not a claim of actual execution timing. Recorded feed/inference-latency variants need separately pinned receipt ordering and availability logic and are separate runs. Do not mix their results in one acceptance claim.

At each simulated instant: enforce closed-session boundaries and plannedFlat cancellation first; apply same-source trade/quote events in proven source order, updating stop/terminal knowledge as trades arrive; then apply score availability and order timers. For cross-stream ties without provable ordering, use a declared conservative batch: all trade/terminal effects before quote updates, then score availability, then entry/exit execution timers. A terminal cancels a pending entry before a co-timed executable quote can fill it. If ordering cannot support a uniquely justified outcome under this convention, mark AmbiguousExecution, not a favorable fill. Preserve original timestamp precision, source order and merge policy in evidence. Scheduled closed intervals cannot supply fills.

**ENTRY-10.** Proposed default size=one ES contract, one normalized order attempt per wave; all capital/risk parameters are mandatory manifest inputs. At order eligibility use the latest available valid same-contract noncrossed positive bid/ask with selected-side displayed size>=order quantity, quote market age<=1 second and current session open. Otherwise wait up to 1 second for a qualifying quote, then mark NoExecutableQuote/no fill and consume the attempt. At equal timeout/quote time, process the proven source quote before the timer, subject to terminal/closure priority. Recheck terminal, risk and size at execution. A data-qualified quote timeout with no order filled is a known no-trade; missing quote history is InsufficientExecutionData, not a timeout treated as zero. Native audit retries are unaffected.

Buy fill=ask+adverse slippage; sell fill=bid−adverse slippage, with nonnegative manifest slippage and executable-size evidence. Record modeled fill price versus observed quote separately. Apply the same latency/quote validity/size rules to exits, with exit order priority over new entries. Hold position/risk until exit execution. Depth/partial-fill or other size models require a separate variant.

**ENTRY-11.** Actual-contract multiplier and cost evidence are mandatory. Gross P&L=side×(exit−entry)×quantity×multiplier; net subtracts fees and costs not already included in fills. Never double-count slippage, mix ES/MES identities, invent a missing quote or contaminate development/live ledgers. Incomplete execution/cost evidence yields InsufficientExecutionData with signal-only results separate.

### 10.5 Candidate-event calibration and economic conclusions

**ENTRY-12.** DC calibration alone does not qualify later-event entry. Define CandidateScoreSet before tau/risk/fill selection: every numeric preterminal event score in CommonWaveSet satisfying shared direction/window/plannedFlat/source/EMA/ATR conditions. Do not condition this set on whether an order was placed or filled. Weight each wave's candidate snapshots 1/N within the cohort; terminal observations/null scores are excluded from calibration but counted in coverage.

For each probability policy and selected tau, validate three panels: all CandidateScoreSet scores, later-than-DC scores alone, and scores with p>=tau in that policy's candidate-event set. Each panel needs >=100 distinct resolved waves, >=20 successes and >=20 failures, >=10 sessions and ten-bin episode-balanced ECE<=0.05. Use the existing fixed-bin/session-block bootstrap reporting; sparse bins remain visible without individual claims. Apply gates on prior validation to select admissible candidates and repeat on untouched entry test with tau already locked. Insufficient panels yield EntryCalibrationInsufficient; failure yields EntryCalibrationFailed. Never retune after test failure. Report late-score availability/currentness; a score can only cause entry after DecisionTime and before any terminal.

**ENTRY-13.** Reports show fixed population/exclusions, native-audit versus normalized-rule differences, candidate/entry/rejection/timeout counts, attempts, direction mismatches, p and time/distance from DC, label outcomes versus actual holding-period exits, reward/stop distances, net expectancy per fixed wave/per trade, P&L, marked-to-market drawdown, missed successes and unresolved exposure. Value open positions for drawdown at a fresh executable liquidation-side quote plus costs; missing valuation prevents a drawdown/economic pass. Compare long/short and EMA/ADX cohorts plus matched-event diagnostic separately.

A normalized probability policy is a research winner only if its locked untouched-test result passes ENTRY-12, all common waves have complete economic evidence, it has >=100 resolved entries and >=20 sessions, net expectancy per fixed wave is positive, and the paired difference against QuarterThresholdNormalized/v2 has a session-block 95% interval entirely above zero. Reuse 10,000 replicates/seed 20261129 on whole entry-test sessions, preserving paired wave P&L including known no-trades. Honor the predeclared common capital/drawdown limit; a breach fails. The audit is not the P&L comparator. These are proposed R3 gates, not production authorization.

## 11. Required acceptance evidence

Creating this specification implements/runs no tests. Later tests shall trace each case to requirements and preserve evidence with the run manifest.

| Case | Expected result |
|---|---|
| AT-01 Mapping/initialization | Exact enum mapping; unsupported schema rejected; bootstrap excluded; genuine crossing creates episode. |
| AT-02 Upward success | P0=5808, δ=8; prices 5808,5811,5809,5812,5814,5816,5816.25; stops 5800,5803,5803,5808,5810,5812,5812.25; extension only at final tick. |
| AT-03 Downward success | Prices 5808,5805,5807,5804,5802,5800,5799.75,5798.25; stops 5816,5813,5813,5808,5806,5804,5803.75,5802.25; 5799.75 no event; final tick extension. |
| AT-04 Upward failure | Branch from 5814 to 5812,5810; stop stays 5810; equality gives label 0 before active terminal-tick publication. |
| AT-05 Downward failure | Branch from 5802 to 5804,5806; stop stays 5806; equality gives label 0. |
| AT-06 Stop boundaries | No-event trigger, immediate half-δ latch, no loosening, non-grid ATR/raw-grid trigger conversion and no legacy fallback. |
| AT-07 Lifecycle/recovery | Terminal/after-resolution events update alpha once; duplicate/restart parity; gap pause/censor; old/new episode ordering; first target consumed once. |
| AT-08 Indicators/causality | 200/14/29 readiness; OHLC ADX versus rejected legacy DX; missing/empty/adjacency; exact availability/freshness; changing future data cannot change prior scores. |
| AT-09 Session/roll | Cutoff tick cannot win; DST/holiday/early close fixtures; calendar missing rejected; roll censors; no contract contamination. |
| AT-10 Projection | Nearest eligible cloned-state candidate; no durable search events; directional path parity; unavailable cannot become zero distance. |
| AT-11 Numerics/artifacts | Categorical/logistic fixtures below; mixed likelihood/masking; normalization, feature order, atomic round trip, offline/live parity. |
| AT-12 Fitting/report | Fixed partitions/purging, no future fit/smoothing, seeds/grid, equal-feature baseline, weights/ECE/bootstrap; sparse/empty evidence cannot pass silently. |
| AT-13 Query/UI | Consistent watermark, Current/HistoricalOnly gate, immutable history, label separate from p; no trade-button rules changed. |
| AT-14 Quarter-threshold | δ=8: signed move 2 fails, >2 passes distance only when all native checks pass; source RegimeDirection determines native sign; normalized side alignment is an additional overlay; not 0.25%. |
| AT-15 Probability entry | Genuine DC/other nonterminal candidates allowed; matched-event restriction; p=tau qualifies; null/terminal/stopped/revised-future scores cannot enter. |
| AT-16 Execution/isolation | Carried stop, terminal during latency cancels; closed/stale/crossed/undersized/missing quotes cannot fill; buy/sell slippage signs and multiplier/cost arithmetic; no double costs; unresolved exits disclosed; no live-ledger route. |
| AT-17 Entry holdout/economics | Separate sealed test; prior-only tau selection; fixed-wave no-trade zeros and paired bootstrap/sample/risk gates; no economic claim from partial evidence. |
| AT-18 Native audit fidelity | Native initialization arm, extension-time/post-stop trigger and definitive pre-order retry remain visible; missing native outcomes yield AuditUnavailable; normalized one-attempt overlay never changes audit behavior. |
| AT-19 Wave/trade alignment | Down-wave score cannot authorize an up trade; mixed/unknown direction blocks normalized entry; audit retains native direction and reports mismatches. |
| AT-20 Fixed population | Different tau, risk blocks, missing numeric score, no fill and policy-specific capital cannot remove a CommonWaveSet wave; known no-trade=0, data/position uncertainty is Unknown. |
| AT-21 Planned liquidation | Regular plannedFlat at 15:55 Eastern; early close uses cutoff−60 seconds; pending entries cancel; closed market never fills; failed exit stays unresolved; prediction labels continue to original cutoff. |
| AT-22 Candidate calibration | All-score, later-only and selected-tau panels obey weights, 100-wave/20-each/10-session minima and ECE<=0.05; DC pass alone cannot qualify R3; no test retuning. |
| AT-23 Execution ordering | Decision clock uses actual score availability when recorded Current; HistoricalOnly cannot enter; full latency starts at DecisionTime; terminal beats tied quote; size/session checks and conservative cross-stream ordering are reproducible. |
| AT-24 Entry score provenance | Entry-date input qualification and immutable bundle/partition map; cutoffs precede evaluation; no in-sample/future score substitution; P8 cannot run without qualified P7 score artifacts. |
| AT-25 Holdout access | Query/export/log/direct-reader/alternate-manifest denials before lock; scoped sealed replay succeeds without leakage; mismatched/stale release token rejected; release timing matches the declared experiment. |
| AT-26 Economic restart | Crash/cancel at pending order, fill, fees/cash/position and report commit cannot publish partial economics or double count; fresh-attempt whole-partition rerun matches clean semantic results. |
| AT-27 Operational pressure | Declared R/B/M/D/C load and blocked-consumer profiles preserve identity accounting, bounded resources/cancellation, terminal order and fail-closed currentness; no production command/write. |
| AT-28 Scoped acceptance | Missing/failed/deferred slices block only their mandatory claims; R2 does not require R3/R4; fixture parity is not live parity; unrequested R4 cannot become Passed. |

Numerical fixture: pi=[0.6,0.4]; A=[[0.8,0.2],[0.3,0.7]]; B=[[0.5,0.1,0.1,0.1,0.1,0.1],[0.1,0.3,0.2,0.15,0.15,0.1]]. After symbol 0, alpha=[15/17,2/17]; next-event probabilities=[337,129,107,96,96,85]/850. Logistic intercept 0/coefficient ln(3) yields 0.5 at input 0 and 0.75 at input 1. Design example probabilities are illustrative, never trained-output expectations.

## 12. Traceability and completion boundary

| Design area | Specification coverage |
|---|---|
| Objective, research-only scope and stages | Section 1. |
| Vocabulary, initialization and episode outcomes | Sections 2–3; SRC/TIME/ITI/EP. |
| Extension, projection and exact stop | Section 4; EXT/STOP; AT-02–06,10. |
| Indicators, features and readiness | Section 5; IND/FEAT; AT-08. |
| Lifecycle, backend ownership, recovery and artifacts | Sections 6–7; MOD/LIFE/OWN/DATA; AT-07,11,13. |
| Fixed fitting/evaluation and acceptance | Sections 8–9; FIT/EVAL; AT-12. |
| Native audit and normalized probability/quarter-threshold research | Sections 10, 13; ENTRY-01–15; AT-14–24, AT-26. |
| Holdout access, operational pressure and scoped closure | Section 13; DATA-03, OWN-03, QUAL-01; AT-25, AT-27–28. |

Future deliverables: qualified manifests; shared-source episode/stop replay; qualified indicator adapter including OHLC ADX; HMM/head/baselines and atomic artifacts; immutable scoring/query evidence; chronological reports; then separately the isolated entry-policy backtest/economic report. Later UI work is read-only inspection. The implementation report must name actual classes/paths/contracts and source hashes; proposed names here are not deployed services.

Revision 0.2 resolved the entry-research review: faithful audit versus normalized baseline, explicit wave-side alignment, fixed population/denominator, planned-flat versus label horizon, executable ordering/liquidity, candidate-event calibration, and proposed experiment settings aligned into the design baseline. Revision 0.3 adds the delivery-evidence requirements below, aligned with design v0.10 and implementation plan v0.2. The original R2 HMM experiment remains unchanged.

A specification review checks source hash, design coverage, numerical fixtures, table structure and links. Dataset availability, runtime capability, predictive/economic gates and production suitability remain future evidence requirements. No source changes, model training, CI dispatch, real orders or trading-data changes follow from creating this document.

## 13. Delivery-evidence requirements

These requirements close implementation-plan review findings while preserving all original R2 folds, probability/stop semantics, entry-policy defaults and research-only boundaries. They apply to [implementation plan v0.2](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md).

**DATA-03.** Implement HoldoutAccess/v1 before replay emits labels: provenance-only admission; sealed-output replay workers; partition-restricted fitters; evaluators released only against locked experiment artifacts. Query/export/UI/log/direct-reader and alternate-manifest paths cannot bypass access rules or reveal sealed raw/outcome-derived rows. Denials are auditable without sensitive payloads. Research-test release requires primary-procedure lock; October requires final-bundle/report lock; entry validation requires bundle/clock/selection-protocol lock; entry test requires tau/cohort/execution lock. Release is bound to experiment/partition/artifact hashes and cannot transfer silently to a changed experiment. Scope-controlled machine processing may write sealed artifacts before release without exposing them to model/threshold selection. Negative access integration tests must pass before P3 real-data label production, not only during later statistical audits.

**ENTRY-14.** EntryScoreMap/v1 explicitly generates immutable causal scores for separate entry validation/test partitions before calibration. Pin qualified bundles, assignments and every training/preprocessing/regularization cutoff, each before the assigned partition starts. Default one qualified frozen bundle across both partitions, without retraining; lock assignments before validation inspection. Return EntryScoreUnavailable if no causal qualified assignment exists. Re-run source/calendar/roll/availability/indicator warmup qualification and replay for the actual entry dates/contracts, even outside the R2 dataset year. Prove future input mutations cannot alter earlier scores and bundles/checkpoints cannot leak across assignments. Store score, input, partition and bundle hashes plus fit-cutoff evidence. Preserve sealed test artifacts under DATA-03. P7 owns score generation; P8 consumes its qualified artifact rather than assuming scores exist.

**ENTRY-15.** EconomicRestart/v1 economic simulations do not resume partial financial state. Crash/cancellation marks the attempt Failed/Cancelled and preserves partial output. Start the whole affected validation or test comparison partition again under its locked manifest, from initial capital/source position, in a fresh attempt namespace; validation includes all policies/tau candidates, test uses its locked tau. Never mix attempts or reuse partial fills, fees, positions or reservations. Report-reference publication and attempt completion commit atomically, with idempotent retries. Readers accept only the completed attempt. Unit/integration fault injection must cover order acceptance, fill application, fee/cash/position mutation and before/after final publication; clean and restarted semantic results must match. General episode/model replay checkpoints remain valid under OWN-02 but are not economic resume checkpoints. Cancellation does not invent liquidation or completed P&L. Native audit history is input, not mutated by restarts.

**OWN-03.** OperationalPressure/v1 requires an isolated load manifest declaring R, B, M, D, C and bounded in-flight allowance, then ten minutes at R, one minute at 2R and 30 seconds of blocked consumption. Admitted identities reconcile to processed-once, durable pending or explicit failed/censored records. No silent loss, unbounded resource growth, terminal-order violation or Current score across unproven continuity is permitted. Backpressure/durable replay may recover; otherwise fail closed and mark gaps/attempt failure. Verify cancellation by C, resource high-watermarks within configured budgets and zero production write/command impact. Measure latency distributions without an invented global SLA. P1/P3 test queue/failure contracts, P4 repeats filter parity, and P10 closes the operational shadow slice before claiming live readiness.

**QUAL-01.** AcceptanceClosure/v1 records case ID, research scope, phase slice, closing phase, artifact/hash and status (NotStarted, Deferred, Passed, Failed, Blocked or NotRequested for optional scope). Every stage claim requires all its mandatory slices Passed; a later Deferred slice cannot invalidate an otherwise complete earlier scope, but can never be relabeled as Passed. R2 claims do not require entry-economic or optional UI evidence. R3 cannot pass without candidate calibration/economic evidence; R4 requires recorded shadow/operational evidence. Partial case coverage and fixture-only inference parity cannot be presented as whole-case or live-source verification. Automated report-gate tests must exercise missing/failed/deferred evidence, scope selection and optional R4 behavior.
