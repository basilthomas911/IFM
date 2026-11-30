# Futures ITI Signal HMM

Draft v0.10 · 2026-11-29 · Specification-ready design baseline; implementation and empirical validation pending

## 1. Updated objective

After each confirmed, non-initialization TrendDirectionChanged event, estimate the probability that the **first TrendOvershootExtended event in that new wave occurs before the configured trailing stop is triggered**, within the remaining prediction session. Refresh that estimate after every subsequent ITI event while the outcome is unresolved. Incorporate ADX strength, directional indicators, and the five-minute EMA20/EMA50/EMA200 stack in the model observations.

The six-way next-event distribution from v0.1 remains an auxiliary diagnostic. The primary published score is now a first-passage probability over potentially many intervening events. For example, an ExtremeChanged followed by ReversalChanged can precede either overshoot success or stop failure. The probability of the very next event being OvershootExtended cannot stand in for this outcome.

Implement a contextual HMM to summarize the evolving sequence and a small supervised probability head to learn this outcome from the filtered state and current barrier geometry. Return the requested scalar probability and its policy/horizon metadata. Keep one initial stop policy and a fixed three-state HMM for the first experiment. The predictor runs observationally alongside the existing trading system until replay establishes its usefulness.

### Research emphasis

Study whether strongly directional environments and strengthening movement after DC identify waves with a higher probability of first extension before the trailing stop. The objective is a useful statistical bias across many episodes, measured by calibrated probabilities and eventual net trading results. Use a compact set of observations and the existing stop policy as the first experiment.

| Input layer | Role in the prediction |
|---|---|
| Five-minute ATR(14) | Provide the smoother volatility scale used by the existing threshold and stop-distance policy. Capture the policy's locked wave threshold for normalization. |
| Five-minute EMA20/EMA50/EMA200 state | Describe the bullish, bearish, or mixed EMA ordering; each period counts five-minute bars. |
| One-minute ADX(14), its change, and +DI/−DI | Describe recent intraday trend strength, whether it is strengthening, and alignment with the active ITI wave. |
| Events from DC onward | Update the sequence state, barrier geometry, and first-extension probability as the wave develops. |

The slow volatility scale and fast trend-strength inputs serve different purposes. Record them with separate timeframe metadata. Evaluate whether one-minute strength adds predictive information during both fast and slow waves, and whether five-minute EMA context conditioning improves outcomes. Model the probabilities first; then research probability-led entry timing against the current distance-based rule in a separate historical backtest. EMA state and ADX inform the probability rather than independently authorizing a live entry. A strongly bullish EMA context can coexist with a tradable downward intraday wave, so retain both regime and current-wave direction in the data.

### Research objective: probability-led trade entry versus the quarter-threshold rule

Choose entry timing mainly from the probability of first OvershootExtended before the carried stop, researching earlier, later and skipped entries versus the quarter-threshold rule. This is a research/backtesting design only: no live trigger, trade command, broker order or development accounting change. The [research specification v0.3](Futures-ITI-Signal-HMM-Research-Specification-v0.1.md) defines the corresponding ENTRY-01–15 contracts and executable acceptance requirements for later implementation.

The current DailyFuturesEntryRules distance test is **signedMove > 0.25 × locked threshold**, strictly more than **25% of δ**, not 0.25%. For δ=8, movement of exactly 2 points fails. The native rule also checks continuation event type, window, EMA-derived RegimeDirection, arm/pending/consumed lifecycle and surrounding workflow gates. Native code permits TrendOvershootExtended as an entry event and can release a definitive pre-order failure for a later retry. Preserve these facts in the audit; a normalized research policy is not a complete existing-strategy replication.

| Contract / policy | Research role |
|---|---|
| ExistingTriggerAudit/v1 | Faithful isolated replay of native eligibility/lifecycle, including extension-time/post-research-stop triggers and permitted retries. Use frozen workflow/outcome evidence; unavailable native state yields AuditUnavailable. No research one-attempt or preterminal overlay changes this audit. It does not claim full-strategy P&L replication. |
| QuarterThresholdNormalized/v2 | Economic comparator: native quarter-distance/non-distance checks plus common wave-side, preterminal, planned-flat and one-attempt research overlays. Preserve the DC stop; report differences from the native audit explicitly. |
| ProbabilityLedEntry/v2 | Same common overlays and non-timing checks; replace distance, DC waiting and continuation-only restrictions with first eligible genuine-DC/later-event numeric p>=tau. Initialization, terminal and null scores cannot enter. |
| ProbabilityMatchedEvents/v2 | Same probability rule, restricted to the normalized quarter policy's non-distance event eligibility. Separate the effect of probability from expanded candidate-event timing. |

Trade side must equal the scored wave sign s. At each normalized candidate require the pinned five-minute EMA-derived RegimeDirection Up for s=+1 or Down for s=−1. Opposing direction gives DirectionMismatch/no entry; Mixed/Unknown gives DirectionUnavailable. ADX-derived market_context does not replace this direction gate. Native audit retains its actual direction and reports mismatches. It also preserves native initialization-DC arming; these audit-only initialization waves have no predictor episode and are outside CommonWaveSet. Predictor bootstrap exclusion is not applied retroactively to native audit behavior. Any opposing-side trading experiment needs its own prediction target. Probability forecasts still exist for conflicting-context waves even when entry is blocked.

### Fixed wave population and research portfolio

Freeze **CommonWaveSet** before applying policies: every genuine non-initialization ES DC in the qualified manifest sessions/contracts, based only on source/calendar/roll membership. No filtering by tau, later score availability, direction alignment, outcome, capital acceptance or execution success. Preserve an admission/exclusion ledger; source qualification failures prevent a complete economic claim instead of shrinking the denominator favorably.

All normalized portfolios use identical initial capital, risk configuration, common EMA/ATR/source inputs, entry window, one-attempt-per-wave rule and independent portfolio instances. Policy-dependent capital/risk blocks remain in CommonWaveSet. ADX/head outages prevent probability decisions without retroactively preventing a valid quarter-rule decision. Known complete-history no-trade waves contribute zero; missing data or unresolved exposure is Unknown, never zero. Net expectancy per wave divides by the same fixed set size for every tau/policy. Complete evidence for every common wave is required for economic acceptance; matched-numeric-score comparisons are secondary diagnostics.

### Common stop and pre-close liquidation

Carry the original DC-anchored stop E/latch/level and first-extension rule after any normalized entry. Reject entries if the episode has resolved at decision or before fill; do not initialize a new stop at entry. A changed anchor requires separately versioned labels/probabilities. Entry price, costs and remaining reward determine cash P&L independently from the wave label.

`ResearchPlannedFlat/v1` sets **plannedFlat=min(15:55 America/New_York on the trading value date, final session cutoff−60 seconds)** and requires that instant inside an open interval. Otherwise the session fails economic admission. Native regular entry hours remain [09:30,15:55) Eastern; normalized candidates must also precede plannedFlat. At plannedFlat cancel pending entries and request liquidation. Early-close restrictions and the shared virtual exit/stop are research overlays, not claims about all native trade behavior.

Exit at the first of extension, stop, opposite DC or plannedFlat. The model's full-session horizon/labels remain unchanged: planned liquidation is not an ITI event or prediction resolution. A wave may later succeed after its trade closed. Do not describe the original probability as the probability of success before planned flat; that target requires a new horizon/model variant. Missing exit quotes, a gap, roll or closure leaves unresolved exposure and prevents completed economic acceptance. Never invent a fill at an inaccessible pre-close quote. The 60-second buffer is not a liquidity guarantee.

### Proposed entry-research settings and execution clock

The following values are **proposed experimental settings**, additional to the reviewed native code, and are frozen here to align with specification v0.3. They are not live settings or empirically proven choices. Changes require a new preregistered entry manifest before held-out results are opened.

| Setting | Initial research requirement |
|---|---|
| Tau grid | [0.50,0.55,0.60,0.65,0.70,0.75,0.80,0.85,0.90]. |
| Selection | Highest validation net expectancy per CommonWaveSet wave; ties within 1e−10 use lower maximum drawdown, then higher tau. Each candidate needs >=30 completed validation entries and >=5 sessions, complete economic evidence and the calibration gates below. |
| Size / attempts | One ES contract; one order attempt per wave in normalized policies. Native audit retry behavior remains unchanged. |
| Latency / quote wait | Order eligibility=DecisionTime+1 second; wait up to 1 second for a valid quote. Same latency/validity rules for exits. |
| Quote qualification | Market open; correct contract; positive noncrossed bid/ask; selected-side displayed size>=quantity; market age<=1 second; available under the declared clock. |
| Economic evidence | Untouched-test candidate has >=100 resolved entries and >=20 sessions, positive net expectancy per fixed wave, paired 95% improvement interval entirely above zero versus QuarterThresholdNormalized/v2, complete common-wave evidence and no breach of the predeclared capital/drawdown limit. |

`ResearchExecutionClock/v1` explicitly simulates zero feed latency: real trade/quote market timestamps become simulated availability; preserve original receipt provenance without relabeling it. This is not actual latency evidence. Recorded predictor scores may trigger research entry only if originally published Current, at actual publication time; HistoricalOnly cannot enter; synthetic event-time scores have declared zero inference delay. Probability DecisionTime=max(candidate event time, score-available time); normalized quarter DecisionTime=event time. Recheck episode/common conditions then add the full 1-second order latency. Recorded feed/inference-latency variants require separate runs, not mixed acceptance results.

At a simulated instant enforce closure/plannedFlat first, then proven same-source trade/quote order, then score availability/order timers. For unprovable cross-stream ties use conservative batches: trades/terminals, quotes, score availability, execution timers. Terminal cancels a pending entry before a co-timed quote can fill. Remaining ambiguous execution is censored, never favorably resolved. Source quote updates precede equal-time timeout timers subject to closure/terminal priority. Retain raw timestamp precision/merge evidence. No fills during closed intervals.

Use the latest qualified quote at eligibility, or wait to timeout. A known complete-history timeout with no fill is a known no-trade; missing quote history is InsufficientExecutionData, not zero P&L. Buy=ask+nonnegative adverse slippage; sell=bid−slippage. Require displayed size; depth/partial-fill models are separate variants. Positions/risk remain open until the simulated exit executes. Verify actual-contract multiplier, fees and costs; do not count slippage twice. Mark-to-market drawdown uses fresh liquidation-side quotes plus costs; missing valuation prevents an economic pass.

### Entry-score calibration and separate holdout

DC-anchor qualification alone does not authorize later-event probability entries. Define **CandidateScoreSet** independently of tau, risk acceptance or fills: all numeric preterminal scores on CommonWaveSet satisfying shared direction/window/plannedFlat/source/EMA/ATR checks. Use 1/N per-wave weights within each cohort and report null revisions/coverage separately. Evaluate three panels for each probability policy: all candidate scores, later-than-DC scores, and its candidate scores with p>=selected tau. Each requires >=100 distinct resolved waves, >=20 successes and >=20 failures, >=10 sessions and ten-bin episode-balanced ECE<=0.05; preserve sparse bins and session-block uncertainty. Apply gates on prior validation when choosing tau and repeat on untouched entry test with tau locked. Failure/insufficient evidence gives EntryCalibrationFailed/EntryCalibrationInsufficient, never test-based retuning.

R3 has its own frozen EntryResearchManifest covering scores, CommonWaveSet, direction/audit evidence, clocks, all execution/capital/cost choices, exits, calibration cohorts and independent chronological partitions. The original October HMM qualification holdout cannot tune entries and is not a fresh entry holdout once inspected. Require separate untouched contiguous entry-test sessions and preceding validation excluded from score-generating fits; otherwise EntryHoldoutUnavailable. Model qualification folds and DC gates remain unchanged.

Report native-audit versus normalized differences; fixed-wave eligibility/no-entry counts; attempts, direction mismatches and late-score timing; entry p/distance from DC; first-extension labels versus holding-period exits; net expectancy/P&L, marked drawdown, missed successful waves and unresolved exposure. Bootstrap economic differences with paired complete sessions, 10,000 replicates and seed 20261129, preserving zero known-no-trade wave P&L. Keep all simulated orders/fills/journals in an isolated research ledger. No source code, live triggers or development trading data changes are part of this document work.

## 2. Vocabulary and existing-code integration

Use canonical source names. The earlier spellings `TrendOvershootExteneded` and `Tranding` are documentation aliases for `TrendOvershootExtended` and `Trending`. Version this explicit mapping; model symbols are not source enum ordinals.

| Model symbol | Canonical source event | Source enum value |
|---|---|---|
| 0 | TrendDirectionChanged | 2 |
| 1 | TrendExtremeChanged | 1 |
| 2 | TrendReversalChanged | 3 |
| 3 | TrendOvershootExtended | 7 |
| 4 | TrendOvershootReversal | 8 |
| 5 | Trending | 0 |

PredictedIntervalChanged, HoldTradeChanged, and InTradeChanged are not predictor observations. Reject unsupported vocabulary/schema versions explicitly; never map an unknown value to Trending.

Retain legitimate repeated observations and the generator's emission order. Deduplicate transport redelivery by event identity. If multiple event flags are emitted by one tick, retain source tick ID and emission index. DirectionChanged closes the prior wave and opens a new prediction episode. An OvershootReversal event alone does not necessarily end the episode; use actual generator semantics to identify the first qualifying OvershootExtended in the same wave.

Reuse the existing C# ITI generator, trailing-stop policy, qualified EMA/ATR bar accumulators, actor serialization, and replay runner; the qualified OHLC ADX producer is a required addition as specified below. Prefer C# for the initial library and adapter to minimize duplicate numerical and market-state logic. Keep model artifacts portable if a later implementation uses Rust. Record the actual ownership mapping in Codex's implementation notes.

### Initialization DCs

The current detector emits an upward DC with group ID 0 at the first price of a new frame. This initializes state; it does not prove a directional crossing. Its same-frame check includes contract, timeframe, and effective frame start. Exclude such seeds from prediction episodes, supervised labels, and the six-symbol HMM observation sequence. Preserve them in the audit stream with `is_initialization`, `initialization_reason`, and whether prior same-frame detector state existed. Determine initialization from detector provenance, not the DC enum or group ID alone.

Initialize the HMM segment from pi at its first accepted non-bootstrap observation. Wait for a genuine directional-trigger crossing before opening the first virtual episode. A verified checkpoint restart resumes the existing segment and episode without inventing another seed. Missing history requires recovery or censoring, not a manufactured confirmed DC.

## 3. Episode, target, and stop definition

At a DC, create episode_id and capture wave ID, direction, DC price, locked threshold, target rule, trailing-stop policy ID/version, session cutoff, and source observation identity. Locate the **first extension event defined by the existing detector**, including any current offset or band rule. Do not substitute an assumed DC + 1δ target if that differs from the implementation. If the level is known, persist the projected target price for distance features and audit.

The main forecast is:

    P(first extension before trailing-stop trigger and before episode expiry
      | observations available through the current event, episode still unresolved,
        fixed target definition and trailing-stop policy)

The trailing stop is a moving path-dependent barrier. Build labels by replaying the real stop state through every source tick, including ticks between ITI events. Capture the initial stop, favorable watermark, current effective stop, and amendment/activation rule. Once the policy ratchets the stop, subsequent snapshots use the new level. The future path follows that same versioned policy. Reusing only the current stop as a permanently fixed barrier changes the target.

For the initial signal-level experiment, use a virtual position initialized at the DC's ES reference price, managed by the existing configured stop policy in ES prices. Generate these episodes even when the trading strategy rejects an entry. This gives every wave the same research basis. Declare this assumption in configuration. A later actual-position variant can initialize from a confirmed ES/MES fill and broker-effective stop, with separately versioned training records and execution observations. Scores from a virtual ES stop must be identified as such when displayed next to an actual MES position.

### Exact initial stop policy

Pin the behavior of `FuturesTrailingStopModel` as proposed research policy `DailyFuturesLockedAtrHalfTrail/v1`, recording the implementation commit/hash and actual parameters. This name is design metadata, not a claim that a runtime policy identifier already exists. Let s be +1 for long/up and −1 for short/down, P0 the confirmed DC price, and δ the positive five-minute ATR threshold locked at that DC. The virtual opening price and entry metadata DC price are both P0. Keep a stable virtual position/leg identity throughout the episode.

| State or operation | Exact rule |
|---|---|
| Initial state | Favorable extreme E = P0; tightened = false; stop = P0 − sδ. |
| Fresh price p | Long E = max(E, p); short E = min(E, p). Update on every source tick. |
| Tightening latch | Set tightened when s(E − P0) >= δ/2; once set, retain it until the episode ends. |
| Distance | δ before tightening; δ/2 after tightening. |
| Ratchet | Candidate = E − s × distance. Long stop = max(previous stop, candidate); short stop = min(previous stop, candidate). Never loosen. |
| Trigger | On a fresh price, s(p − stop) <= 0. Equality triggers. Tightening and ratcheting apply immediately on that tick. |

Use the existing freshness contract: open position, phase other than Close, position and last-price timestamps no later than the evaluation clock and no older than `MaximumDataAgeSeconds`, with last-price time in UTC. The parameter defaults to 30 seconds; persist the configured value. Both historical replay and live shadow evaluate this virtual research policy with nowUtc equal to the ordered source tick's market time, using virtual position/last-price timestamps from that tick; publication latency is governed separately by the Current/HistoricalOnly gate. Do not evaluate old replay ticks against today's wall clock or apply this virtual clock convention to real execution positions. Stale inputs cannot advance the extreme or establish a stop trigger; recover missing observations or censor the interval. Always populate DailyFuturesEntry metadata: the model's legacy 10-point fallback when that metadata is absent is forbidden for this experiment.

This is a virtual price-trigger policy, not a broker fill simulation. Actual strategy entry gates, its later entry price, and execution latency do not change these research labels. An actual-position model requires its own policy and dataset version.

### Exact first-extension rule

Use the final event emitted by `FuturesItiSignalCompute` as label authority. With current price p, DC reference P0 and locked δ, directional `BandLevel = s(p − P0)/δ` must be **strictly greater than 1** and the structural event must be ExtremeChanged. A price exactly one threshold from DC is not an extension. The default band size is 0.20δ; record the applied value and implementation version.

The existing branch order is material. An opposite-direction trigger is checked first. In an up wave, an extreme requires BandLevel > 1 and p >= previous TrendExtreme + band; the reversal branch also requires overshoot and p <= previous TrendReversal − band. Earlier moves in the detector’s Daily tracker can emit Trending; this tracker timeframe is separate from the indicator bar durations. In a down wave, p <= previous TrendExtreme − band and p >= previous TrendReversal + band are checked without the overshoot precondition; a further lower extreme can also qualify through the band-anchor movement branch. Final classification promotes an extreme or reversal to its overshoot mode only when BandLevel > 1. Preserve this directional asymmetry in replay rather than replacing it with symmetric barrier logic.

For completeness, a genuine down DC occurs when an up wave's price is <= its stored DownTrendTrigger; a genuine up DC occurs when a down wave's price is >= its stored UpTrendTrigger. DC and structural extreme updates set the opposite trigger one locked threshold from that update's price (up wave: price − δ; down wave: price + δ). Reversal and Trending preserve it. This directional trigger is distinct from the virtual trailing stop, which tightens at half a threshold and can resolve an episode before the next DC.

An extreme updates both extreme and reversal; a reversal updates reversal only; Trending preserves both. Every emitted signal updates the band anchor. Therefore the target is a fixed **first qualifying event rule**, while a projected eligible target price can change with detector state. Use the immediate-next-tick projection defined below, recording its revision. It is a conditional detector feature, not a guaranteed future barrier. A failed projection makes the full score Unavailable; do not invent DC ± δ or distance zero. Never retarget to a second extension after success.

### Deterministic target projection and numerical boundaries

Define `target_projection = NextFavorableTickExtension/v1`: after applying the current tick/event, clone the authoritative detector state and hold its contract, frame, locked ATR and command context fixed. Among valid instrument-grid prices q strictly farther in the wave direction than current p, choose the nearest q for which one detector evaluation emits TrendOvershootExtended in the same wave. Evaluate every candidate independently from that same clone; do not advance the clone through the search prices. Store the input state hash, projected price and projection revision. This is the first eligible **immediate next favorable tick**, not a forecast of the intervening path; recompute at each scored event.

Bound the favorable search using the strict overshoot and extreme-plus-band conditions: an up-wave price strictly above max(P0 + δ, TrendExtreme + band, p) qualifies; a down-wave price strictly below min(P0 − δ, TrendExtreme − band, p) qualifies, subject to the authoritative detector's domain checks. Search tick indices from the next favorable tick through the first grid price strictly beyond that bound. Validate the selected candidate against the detector and verify that all nearer candidates fail. Search occurs on a clone and emits no durable events. Reject non-finite inputs, invalid tick grids, missing same-wave state, out-of-domain bounds or a failed bounded search with reason TargetProjectionUnavailable. No imputation/missing-distance feature is permitted in the v1 logistic head. The projection must reproduce 5816.25 and the successive downward band-dependent boundaries in the worked paths.

Use source decimal prices and exact instrument tick indices for grid enumeration. Invoke the existing detector with its current binary64 price/ATR conversions and strict comparisons; do not add epsilon tolerances or round δ/bands. Persist the original binary64 threshold bits and convert that same value once using the existing C# decimal cast for virtual DailyFuturesEntry. Run stops with decimal price arithmetic and no extra tick rounding, preserving FuturesTrailingStopModel semantics. Raw stops may lie between ticks: a long triggers at any observed grid price <= raw stop and a short at any price >= raw stop. Record the effective grid trigger separately (floor-to-grid for long; ceiling-to-grid for short). It is not a broker-order amendment rule. Only model features convert to binary64 after raw price/stop calculations. Golden cases must include non-grid ATR, strict boundaries, large price jumps and conversion round trips.

### Session and market basis

The initial experiment uses actual ES contract trade ticks for both detector and virtual stop, with the instrument's recorded tick size. Bid/ask-triggered or actual-fill variants are separate datasets/policies. Use the authoritative exchange-session calendar and trading value date, with versioned UTC open and cutoff, including DST and early closes. The prediction window is [session open, cutoff); expire before processing a tick at cutoff. This horizon is the full exchange session, not the strategy's narrower entry window.

Use a mandatory immutable `ResearchSessionCalendar/v1` input owned by the market-data adapter. Populate it from the CME-published ES product trading/holiday session schedule; each record contains product, trading value date, ordered open intervals (including breaks), UTC open/cutoff, exchange timezone, source reference/publication date and content hash. Pin the complete calendar file/hash in the experiment manifest. This is a required implementation/data deliverable, not a calendar already supplied by FuturesTradingValueDate. That helper may check regular-session/DST consistency but cannot supply holiday or early-close overrides. Missing, conflicting or uncovered session records fail dataset admission/live scoring with CalendarUnavailable; never fall back to a regular 17:00 close. Use the same file for aggregation, freshness expectations, session expiration and replay. During scheduled breaks no bars or missing-bar penalties accrue; time_remaining remains wall-clock time to final cutoff as defined below.

Do not span an episode across a contract roll, session boundary, policy change, or unrecoverable source gap. Record roll boundaries and censor unresolved episodes at a roll or missing-data boundary rather than label them as ordinary failures. Never mix ES and MES identities or use a back-adjusted continuous price path for trigger labels. Warmup must use the actual contract or a separately versioned, point-in-time roll mapping.

| First terminal outcome | Binary label | Recorded reason |
|---|---|---|
| First qualifying extension occurs before the active stop | 1 | OvershootReached |
| Active trailing stop triggers first | 0 | StopTriggered |
| Session cutoff arrives before extension or stop | 0 | SessionExpired |
| New opposite DC invalidates the wave first | 0 | WaveInvalidated |
| Gap or incomplete history prevents determining order | Unavailable | DataCensored |

Thus the published probability includes expiry and wave validity in its stated horizon. Retain all outcome reasons so stop-first and expiry can be assessed separately. If the existing stop policy exits at an opposite DC, record that policy's trigger rather than inventing a second stop. Tie and price-jump resolution follow ordered detector/stop processing on the source tick. If an ordering cannot be justified, mark the outcome ambiguous and exclude it from binary evaluation while reporting its count.

Compute detector and stop transitions from the same ordered tick before publishing any new forecast. If an opposite DC and the stop coincide, both imply label 0; record StopTriggered when the actual stop predicate is reached. If success and stop cannot be causally ordered, record Ambiguous/DataCensored, never target-first by convention. The current detector emits at most one classified signal per call; a future multi-emission implementation requires an explicit ordered-emission contract and version.

A stop trigger is the prediction's adverse event. An actual exit fill and realized loss are separate execution outcomes. Tick data should establish trigger order; a one-second bar touching both levels may be ambiguous.

## 4. Update lifecycle

1. Advance source ticks in contiguous epoch/sequence order. Check session cutoff before admitting a tick at or after cutoff. Apply the current tick to the detector and virtual stop from their prior states, establishing the prior episode's terminal outcome before any forecast publication.
2. Every accepted non-bootstrap ITI event updates the HMM **exactly once**, including first extension, events emitted on stop-trigger ticks, and events after an episode has already resolved. Resolve episode outcomes independently of whether an event exists. Bootstrap seeds do not update alpha. Session-expiry timers do not create HMM observations.
3. On a genuine DC, resolve the old episode, incorporate the DC into the continuing session HMM, then create the new virtual episode and stop. The same tick cannot trigger the freshly initialized positive-distance stop. A stop-first resolution before a later DC does not disable sequence updates or future episodes.
4. For an unresolved episode, join eligible indicator snapshots, compute the target projection and current geometry, then score once after that event's HMM update. Invalid/missing inputs produce a revision with probability null and an explicit reason; they do not produce a fabricated active probability. HMM updates with masked unavailable terms still occur.
5. On first extension publish OvershootReached with observed label 1; on stop publish StopTriggered with observed label 0. Do not also publish an active forecast for that episode on the terminal tick. A normal DC may publish the old episode's terminal record and a distinct new episode's score in that order.
6. Subsequent extensions cannot retarget a resolved episode. Session expiry resolves an unresolved episode as SessionExpired. Persist all historical forecasts unchanged; outcomes are separate records.

Indicator closes alone do not revise the forecast in v1; the next accepted ITI event uses the eligible snapshot. Stop state still advances on every fresh tick. Expose forecast source time, publication time, stop-state watermark and status separately so a UI cannot present an old forecast as newly recalculated. An unresolved event always produces a revision record, but not necessarily a numeric score.

### Causal decision-time contract

The primary research score is an event-time, zero-execution-latency estimate. For an ITI event with market time t, set feature cutoff = t and outcome origin = its source tick/sequence after current-tick terminal checks. Only indicator bars with close <= t and availability <= t are eligible; freeze this snapshot before any asynchronous scoring. Within bars use half-open intervals [open, close). At an exact boundary, close the earlier bar using preceding ticks, apply eligible indicator publications, then process boundary ticks in source order. A publication with equal time but no provable predecessor ordering is conservatively deferred until a later source tick; do not invent ordering from timestamps alone.

Use the recorded predictor-ingestion/commit availability time, not CalculatedAtUtc alone. If that history does not exist, the research dataset uses a separately labeled `SimulatedAvailability/v1`: availability = bar close + 1 second, with the deterministic ordering above. Simulate that rule for the entire comparison dataset; do not mix real and invented availability within a fold or backdate an existing publication. Record dataset mode and latency. Synthetic timing establishes algorithmic research results only; claims of replay/live operational parity require recorded live availability and source-watermark replay.

Live shadow processing computes the same event-time score, labeled as such with actual receipt/publication times. Mark a numeric score Current only if processing is contiguous, no later admitted tick remains queued at the publication gate, the episode is still unresolved at that watermark, and source-event-to-publication delay is <= 1 second. Otherwise archive any computed score as HistoricalOnly with its original event-time feature cutoff and suppress it from the current-score projection. Resolve any terminal condition already seen before updating that projection. Recovery/backlog replay does not publish intermediate scores as current. Any future model intended to predict from actual delayed execution time needs separately defined decision-time labels; it cannot reuse the zero-latency labels silently.

## 5. Market direction and strength

Use **EMA(20), EMA(50), and EMA(200) on completed five-minute bars**. The periods count five-minute bars, not trading days. Capture the EMA state from the latest closed and available five-minute snapshot; it can change during the session. Use **ATR(14) on five-minute bars** and **ADX(14)/+DI(14)/−DI(14) on one-minute bars**. Bar duration and indicator lookback are separate contract fields.

For the first experiment, use **ADX(14), +DI(14), and −DI(14) on completed one-minute bars** as the intraday strength and direction inputs. Include the one-bar change in one-minute ADX to represent strengthening or weakening. Keep the observation timeframe configurable and versioned so the earlier five-minute ADX configuration can be compared in replay. Use **five-minute ATR(14)** for the existing volatility/threshold policy. Capture that policy's actual applied threshold at DC. ADX measures trend strength; the relative +DI and −DI values describe directional movement. [Fidelity ADX explanation](https://www.fidelity.com/viewpoints/active-investor/average-directional-index-ADX)

No daily-bar EMA, ATR, or ADX input is required for this experiment. Keep the five-minute EMA ordering as an independently auditable `ema_state_5m` (Bullish, Bearish, Mixed, or Unknown). The composite market context below combines that ordering with the latest available one-minute ADX/DI. Seed EMA200 and other indicators using the existing initialization convention with adequate prehistory. Aggregate historical ticks/one-second bars into the specified completed bars without including future prices.

| Composite market context: five-minute EMAs + one-minute ADX/DI | Draft classification |
|---|---|
| EMA20 > EMA50 > EMA200, one-minute ADX >= 25, one-minute +DI > −DI | StronglyBullish |
| EMA20 < EMA50 < EMA200, one-minute ADX >= 25, one-minute −DI > +DI | StronglyBearish |
| One-minute ADX < 20 | RangeboundCandidate |
| Other ready combinations, including ADX 20–25 or conflicting direction | Transitional |
| Required five-minute EMA or one-minute ADX/DI inputs unavailable | Unknown |

Check readiness first: Unknown takes precedence over the ready classifications. EMA state refreshes on available five-minute closes; the composite context can also change on available one-minute ADX/DI updates.

The 20/25 thresholds are initial research settings. RangeboundCandidate is an operational weak-trend label and needs outcome testing. A mixed EMA ordering alone does not establish a trading range. The extra Transitional category preserves ambiguous cases without forcing them into a strong regime or range. These categories are context observations; the HMM's learned hidden states remain unlabeled statistical states. Regime context influences the probability through the model rather than applying an automatic trading gate in this feature.

## 6. Model inputs

Use the following versioned observation at every accepted non-bootstrap ITI event. Normalize stop distance, projected target distance and favorable excursion by the episode's DC-locked δ. EMA gaps are an explicit exception: normalize them by the latest eligible five-minute ATR, which may change during the wave. Neither EMA-gap denominator nor later ATR updates amend locked stop geometry. Only score the target while the episode is unresolved. All indicator values carry their bar-close and availability timestamps.

| Input | Definition |
|---|---|
| event_type | One of the existing six symbols |
| market_context | One of the five market context categories above |
| ema_state_5m | Bullish when EMA20 > EMA50 > EMA200; Bearish for the reverse; Mixed for other ready orderings; Unknown if unready. Audit field underlying market_context. |
| direction | Current wave direction, +1 up or −1 down |
| adx_1m | Completed one-minute ADX divided by 100 |
| adx_change_1m | (latest completed one-minute ADX − preceding completed one-minute ADX) / 100 |
| di_balance_1m | One-minute (+DI − −DI) / (+DI + −DI); zero only when both ready DI values are zero |
| aligned_di_balance_1m | Current wave direction s × di_balance_1m. Positive values support the active wave and negative values oppose it. |
| ema_20_50_gap | (five-minute EMA20 − EMA50) / latest available five-minute ATR(14) |
| ema_50_200_gap | (five-minute EMA50 − EMA200) / latest available five-minute ATR(14) |
| stop_distance | s × (current_price − current_stop) / δ for active episodes |
| target_distance | s × (projected eligible target_price − current_price) / δ, with projection readiness/version |
| stop_tightened | Latched stop phase; distinguishes δ from δ/2 distance |
| favorable_excursion | s × (favorable_watermark − P0) / δ |
| elapsed | ln(1 + seconds since previous ITI event) |
| time_remaining | (cutoff − event time) / (cutoff − session open), clipped to [0,1], using the actual calendar session |

Keep raw values as audit metadata and fit numeric transforms on training data only. Handle indicator readiness as an explicit observation status. Unknown market context permits a separately identified event-only baseline score; the full model returns Unavailable until every required head input is ready, valid and fresh. Report readiness coverage. Do not pass fabricated zeros as warmed-up indicators.

The first contextual HMM uses categorical event and market-context emissions plus a small diagonal-Gaussian block for direction, adx_1m, adx_change_1m, di_balance_1m, the two EMA gaps, and elapsed. Use numerical variance floors, recorded transforms, and masked likelihood terms for explicitly missing observations. Under each state, factor the event categorical, regime categorical, and continuous-block likelihoods and evaluate in log space. Treat this conditional independence as the initial model assumption. Five-minute EMA context repeats across many events; assess its incremental contribution in a held-out comparison.

At each event, join the latest completed indicator snapshots eligible under the causal event-time cutoff above, never the latest cache values at later processing time. Consecutive ITI events can share that snapshot while the event sequence and stop/target geometry continue to change. Compute adx_change_1m from adjacent completed one-minute bars, rather than from adjacent ITI snapshots. For a long wave, positive DI balance is aligned. For a short wave, negative raw DI balance becomes positive aligned balance. Give the HMM raw signed balance plus direction and give the probability head the aligned balance. This keeps the initial feature set compact while making support for the current wave explicit.

The supervised head receives K−1 filtered state probabilities, current event encoding, direction, stop_distance, target_distance, stop_tightened, favorable_excursion, time_remaining, adx_1m, adx_change_1m, aligned_di_balance_1m, both normalized EMA gaps, and market-context encoding. Start with regularized logistic regression. This head lets the score reflect the actual remaining target and stop distances that a type-only HMM cannot represent. Use a single preprocessing and feature-order contract. The initial stop policy is independent of this score so label generation remains consistent.

### Required data contract

| Contract group | Required fields and invariants |
|---|---|
| Instrument and rules | Dataset, actual contract ID, product, tick size, currency, tracker/timeframe, trading value date, session/calendar and roll versions, source implementation hash, event vocabulary, target and stop policy versions. |
| Ordered source | Immutable event ID, source epoch and sequence, originating tick ID, emission index, market timestamp, received/available timestamp, processed/published timestamp. Deduplicate identity, not equal prices or timestamps. |
| Episode and stop | Episode/wave ID, initialization provenance, direction, P0, locked δ and frozen ATR snapshot reference, virtual position identity, current price, extreme, tightening latch, effective stop, freshness parameter, target projection/readiness/revision, UTC session cutoff. |
| Indicator lineage | Indicator name, period, timeframe, contract/roll basis, bar open/close, trading value date, value, available-at time, producer/seed version, readiness and gap status. Record EMA/ATR timeframe = five minutes and ADX/DI timeframe = one minute. Distinguish the DC-locked ATR from the latest five-minute ATR used for EMA-gap normalization. |
| Prediction and resolution | Atomic artifact/schema version, activation time, source watermark, forecast revision and probability/status; separate terminal reason, event/availability times, censoring cause and lead time. Historical predictions are immutable. |

Join only observations whose bar has closed and whose availability satisfies the event-time cutoff and source-order contract above. EMA20/50/200 and ATR(14) use completed five-minute bars; ADX(14)/DI and ADX change use completed one-minute bars. EMA-gap normalization uses the latest available positive, ready five-minute ATR snapshot, while stop geometry always uses the ATR locked at DC. Store both snapshot references even when their values match. Preserve the existing indicator seeding convention and sufficient prehistory, including EMA200. No daily ATR denominator or daily-bar feature is used.

### Indicator calculation, readiness and freshness contract

The DC threshold remains the actual captured five-minute ATR, frozen thereafter. Apply the existing DailyItiAtrThreshold usability rules: matching contract, positive finite threshold, UTC observed/calculated times <= the DC source time, and observed age <= 630 seconds. This admission check is separate from feature freshness and the virtual stop's configured 30-second default. Record the ATR reference from the detector; do not recompute a different threshold for the label.

| Series / proposed configuration ID | Exact calculation and minimum readiness |
|---|---|
| Five-minute EMA20/50/200 / `ema-sma-seed-v1` | Reuse FuturesEmaAccumulator: close-price SMA seed for each N, then EMA = prior + 2/(N+1) × (close − prior). Require at least 200 valid completed five-minute observations and all three values ready; a restored checkpoint must prove that history. |
| Five-minute ATR14 / `atr-wilder-14-v1` | Reuse FuturesAtrWilderAccumulator: first TR = high − low; later TR = max(high − low, abs(high − previous close), abs(low − previous close)). Seed with mean of 14 TRs; subsequently (13 × prior ATR + TR)/14. Require 14 valid completed five-minute bars, positive ATR and producer IsWarm/IsValid. An ATR-baseline ratio is not a model input and is not an additional 20-bar readiness gate. |
| One-minute ADX14/DI / `adx-ohlc-wilder-14-v1` | Required future bar-based producer: use adjacent completed OHLC bars. UpMove = high − prior high; DownMove = prior low − low; +DM = UpMove only if positive and strictly greater than DownMove, otherwise 0; −DM is symmetric (ties give both 0). TR uses prior close. Seed smoothed TR/+DM/−DM with the sums of the first 14 transitions, then update each as prior − prior/14 + current. DI = 100 × smoothed DM / smoothed TR; both DI = 0 when TR = 0. DX = 100 × abs(+DI − −DI)/(+DI + −DI), or 0 for a zero denominator. Seed ADX with the mean of the first 14 ready DX values, then (13 × prior ADX + DX)/14. First ready ADX requires 28 bars; ADX change requires a second adjacent ready ADX, hence at least 29 bars. |

The reviewed FuturesAdxSignalCompute/`adx-legacy-compatible-v1` consumes close-price movement and returns current DX as its ADX value. It is **not** the specified OHLC Wilder ADX and must not be accepted under the new configuration ID. Reusing the existing ADX name/cache without formula qualification is forbidden. Implementing/qualifying the bar-based producer is a later specification task; no producer code changes are part of this document revision. Source algorithm hashes and checkpoint versions accompany all configuration IDs.

For every series, accept only valid non-provisional completed bars from the calendar-defined open intervals. A legitimately empty interval is an explicit Empty interval with no invented OHLC; no observation is added to indicator counts. A missing interval is Missing, not Empty. An unexpected Missing/invalid bar stops feature readiness until recovered replay; it cannot be skipped to manufacture adjacent ADX readings. Preserve indicator state across ordinary session closures for the same actual contract. After an unrecoverable gap or an actual-contract change, discard that indicator segment and warm up again from verified history. No future-fitted continuation adjustment is allowed.

Freeze `FeatureFreshness/v1` as follows. At event time t, eligible closes are scheduled bar closes for which close + 1 second <= t, excluding scheduled breaks. Require the latest eligible five-minute interval for EMA/ATR, permitting **zero missing expected five-minute intervals**. For one-minute ADX/DI permit at most one interval behind the latest eligible close; the selected ADX and its preceding ADX must still correspond to adjacent valid one-minute intervals. Observed available-at must also be <= t. A legitimately empty required interval makes the full feature unavailable until a qualifying fresh snapshot exists; known-empty does not imply data corruption. The one-second grace and permitted lag are fixed research settings, not existing runtime guarantees; record them in the artifact. Apply the same eligibility schedule with recorded availability or simulated availability, so faster observed publication cannot silently change the research rule.

Missing, stale, invalid, unready or unprojectable head inputs return probability null with a stable reason. Do not change source outcome labels because scoring inputs are unavailable. HMM inference continues with unavailable continuous terms masked and market_context = Unknown; it does not invent zero measurements or reset alpha solely for feature unavailability. Full-head readiness can recover at a later event; report the missing revisions and coverage. A separately trained event-only baseline has its own model ID, never a disguised full-model result.

## 7. Training and chronological calibration

Use the one-year ES tick history to reconstruct ordered events and virtual-stop episodes. Each numeric eligible event snapshot in an unresolved episode receives the eventual binary outcome of that episode, with its terminal/availability time; unavailable revisions remain in the audit/coverage stream only. Exclude snapshots at or after the terminal condition from prediction training. All snapshots in a wave belong to the same chronological split. Weight numeric snapshots by 1 / eligible_numeric_snapshot_count_in_episode for the first probability-head fit so event-rich waves do not dominate the objective. Report event-weighted and episode-balanced metrics separately.

### Frozen experiment schedule and fitting procedure

The initial manifest covers exchange trading value dates [2025-11-01, 2026-11-01), with earlier verified indicator warmup. These dates are a design requirement, not a claim that the full dataset has already been audited or supplied. If coverage is insufficient, report DatasetNotQualified; changing dates requires a new preregistered manifest/design revision before inspecting outcomes. Do not silently shorten windows or substitute the three-year second-bar history for ordered tick labels.

Every range below is half-open [start, end), assigned by complete exchange-session trading value date. Sessions/episodes never split across partitions. Only labels resolved and available before the relevant fit cutoff are eligible. HMM fitting and transform fitting use only their earlier six-month partition; later head features use causal forward filtering with that fixed HMM. Reset alpha at session boundaries in every partition, matching live inference.

| Fold | HMM / HMM-transform fitting | Head fitting and validation month | Frozen forward-test month | Role |
|---|---|---|---|---|
| 1 | 2025-11-01 to 2026-05-01 | 2026-05-01 to 2026-06-01 | 2026-06-01 to 2026-07-01 | Research test |
| 2 | 2025-12-01 to 2026-06-01 | 2026-06-01 to 2026-07-01 | 2026-07-01 to 2026-08-01 | Research test |
| 3 | 2026-01-01 to 2026-07-01 | 2026-07-01 to 2026-08-01 | 2026-08-01 to 2026-09-01 | Research test |
| 4 | 2026-02-01 to 2026-08-01 | 2026-08-01 to 2026-09-01 | 2026-09-01 to 2026-10-01 | Research test |
| Final | 2026-03-01 to 2026-09-01 | 2026-09-01 to 2026-10-01 | 2026-10-01 to 2026-11-01 | Untouched confirmation |

Within each head month, order the N scheduled open sessions from the pinned calendar; the first floor(0.70N) are head training and the rest validation. Require at least ten training sessions and five validation sessions, otherwise the fold is InsufficientEvidence. Determine the split from calendar sessions, not successful observations. Head-training labels must be available before the first validation session opens. Fit numeric mean/population-standard-deviation transforms on the appropriate training partition only (scale floor 1e−6); unknown/missing values are excluded from transform fitting, never zero-filled. HMM continuous transforms are fitted on its six-month partition; separate head numeric transforms are fitted on its head-training partition. Both are stored in the same bundle.

Freeze K = 3 and HMM random seeds [11, 29, 47]. Run each seed on identical sequences with event-weighted mixed-emission Baum–Welch, uniform initial pi and transition rows, categorical probabilities drawn from Dirichlet(1) using a version-pinned PRNG per seed, and continuous means initialized from K distinct seeded sampled training observations complete for those dimensions (unit initial standardized variances). If fewer than K such observations exist, fitting fails. Record PRNG identity/state and chosen observation IDs for reproducibility. For masked observations, update each continuous mean/variance only from that dimension's observed weighted terms; no observed weight leaves the prior parameter unchanged. Add pseudocount 1 to categorical and transition expected counts; floor each continuous variance at 1e−4 in standardized units. Use at most 200 iterations; stop after five consecutive relative penalized-objective changes <= 1e−6. Reject non-finite parameters or an objective decrease greater than relative 1e−8; no silent failed-seed fallback. Select the converged seed with highest per-event training objective, breaking ties within 1e−10 by the smaller seed. If none converge, mark the fold ModelFitFailed. Use the penalized training objective equal to observed-sequence log likelihood plus the log-prior terms corresponding to the stated count pseudocounts, with the variance-floor constraint. Pin PRNG, numerical library/runtime version and objective trace in the artifact; identical inputs/seeds must reproduce the fixture tolerances. These are new fitting requirements, not a claim that a trainer currently exists.

For the logistic head and direct-feature baseline, minimize mean episode-balanced binary log loss + lambda/2 × squared coefficient norm, leaving intercept unpenalized. Select lambda from [0.001, 0.01, 0.1, 1, 10] by validation DC-anchor Brier score, then validation log loss, then larger lambda for a tie within 1e−10. Use L-BFGS with gradient-infinity-norm tolerance 1e−6 and at most 1,000 iterations; reject nonconvergence. Do not refit on validation or fit an extra probability calibrator in v1. Keep validation available for diagnostics. Fit historical-rate baselines on head-training resolved episodes with Laplace estimate (successes + 1)/(episodes + 2).

Freeze feature sets, weights, seeds, regularization grid and selection rules before the four research test months are opened. Earlier test months can become training history in a later fold only according to the fixed chronological table; no manual changes based on their test scores. After the research gate, the selected predeclared v1 procedure is fitted using the Final row without inspecting October outcomes. October remains untouched until that artifact and report manifest are locked. Failure of a gate is recorded; revising the procedure requires a new experiment and a fresh holdout, not repeated tuning against October.

Persist the complete HMM, probability head, preprocessing, vocabularies, stop/target definition, indicator timeframes, dataset hash, fitting settings, and publication/activation time as one compatible artifact. A coefficient or hidden-state version cannot be replaced independently of the head trained to consume it.

Purge episodes whose outcomes are unavailable at a fitting cutoff; do not carry their later labels backward across a split. All point-in-time joins use availability, not just bar-close time. The 1/N head weights do not make HMM fitting episode-balanced: its likelihood remains event-weighted, which must be reported. Repeated five-minute and one-minute values are correlated observations, not independent confirmations. Run the predeclared context-removal and refresh-only ablations below to assess repetition-driven overconfidence; they are diagnostic and cannot replace the frozen primary v1 model after test inspection.

The three-year one-second dataset is an additional robustness experiment after overlap comparison with the tick data. Moving-stop first-passage labels require tick ordering. A bar hitting both target and stop cannot resolve that order reliably; record censoring instead of assuming a favorable path.

## 8. Inference and published result

For each observation, retain alpha[i] = P(hidden_state_i | all available observations). Compute the prior from alpha_previous × A, multiply by the current state's mixed-emission likelihood, and normalize. Start a segment with pi and the current emission; elapsed is 0 for that first accepted event and thereafter uses nonnegative market-time difference between accepted events, including terminal events. Source order resolves equal timestamps. Use log-sum-exp or equivalent scaling. Training may use backward smoothing inside its training set; live scores use the forward state only.

Preserve the auxiliary next-event forecast by projecting alpha through A and the event-emission matrix. The scalar first-passage probability is sigmoid(head(features)), using the head and transforms in the same artifact. Evaluate calibration on future episodes; a sigmoid output is not sufficient evidence of calibrated probabilities.

Each published record includes model and feature versions, event/wave/episode IDs, observed direction and time, effective indicator timestamps, one-minute ADX/change and aligned DI balance, market context, target and stop policy IDs, current target/stop/watermark prices, virtual versus actual-position mode, remaining horizon, probability, and status. An unresolved score has status Active. Terminal statuses retain their observed reason. Numerical or input failures return Unavailable. Persist scores for replay and resolve outcomes later without rewriting the historical probabilities.

### Worked examples: illustrative probabilities, deterministic stop calculations

**Every forecast probability below is invented for explanation, not fitted, calibrated, or a trading recommendation.** Stop levels and event classifications follow the reviewed policy/detector on the stated price paths. Terminal 1 and 0 are observed labels, not model probabilities. These examples assume complete ordered fresh ticks, ready indicators, no intervening unlisted prices, and ample session time. Each row is a later source observation; indicator changes represent newly closed and available bars, never future data.

Common setup: genuine non-initialization DC at P0 = 5808 in the Daily tracker, five-minute ATR δ = 8 locked at DC, default band = 0.20δ = 1.6, ES tick size = 0.25. The Daily tracker name does not mean daily-bar indicators. EMA20/50/200 use five-minute bars; ADX(14)/DI use one-minute bars. For simplicity, later ATR remains 8 for EMA-gap normalization; the stop would still retain locked δ if subsequent ATR changed.

Long stop calculation: E = highest fresh price since DC; initial stop = 5808 − 8 = 5800. At E >= 5812, permanently tighten distance D from 8 to 4. Each update sets stop = max(previous stop, E − D); price <= stop triggers failure.

Short stop calculation: E = lowest fresh price since DC; initial stop = 5808 + 8 = 5816. At E <= 5804, permanently tighten D from 8 to 4. Each update sets stop = min(previous stop, E + D); price >= stop triggers failure.

EMA alignment and ADX changes are explanatory inputs, not fixed probability bonuses. A favorable move can both bring extension closer and tighten the stop. The fitted model must learn their combined effect. The tables retain a supportive EMA state; changing that state would require a new available five-minute snapshot, while ADX/DI can refresh each minute.

#### Upward wave: observed success

Five-minute EMA state is Bullish (EMA20 > EMA50 > EMA200); one-minute +DI > −DI throughout. With all inputs ready, the composite context is Transitional at ADX 23/24 and StronglyBullish at ADX >= 25. The raw EMA ordering remains Bullish during the temporary ADX weakening.

| ITI event | Price | Latest 1m ADX | Favorable E | D | Effective stop calculation | Output: illustrative p or observed label |
|---|---|---|---|---|---|---|
| Confirmed upward DC | 5808 | 24 | 5808 | 8 | 5808 − 8 = 5800 | Active, p = 0.58 |
| Trending | 5811 | 26 | 5811 | 8 | max(5800, 5811 − 8) = 5803 | Active, p = 0.66 |
| Trending on pullback | 5809 | 23 | 5811 | 8 | max(5803, 5811 − 8) = 5803 | Active, p = 0.49 |
| Trending; half-δ tightening | 5812 | 27 | 5812 | 4 | max(5803, 5812 − 4) = 5808 | Active, p = 0.70 |
| Trending | 5814 | 30 | 5814 | 4 | max(5808, 5814 − 4) = 5810 | Active, p = 0.76 |
| Trending; BandLevel = 1 | 5816 | 32 | 5816 | 4 | max(5810, 5816 − 4) = 5812 | Active, p = 0.82 |
| First OvershootExtended | 5816.25 | 33 | 5816.25 | 4 | max(5812, 5816.25 − 4) = 5812.25 | OvershootReached, observed label = 1 |

The pullback reduces the illustrative probability despite bullish EMAs: price approaches the stop and ADX weakens. At 5812 the favorable move reaches δ/2 and tightening applies immediately. At 5816 there is no extension because BandLevel must be strictly > 1. At 5816.25 the detector's stored TrendExtreme is still 5808: the earlier Trending events preserved it. The price therefore satisfies the extreme-plus-band condition, despite moving only 0.25 from the latest Trending anchor. On this path, the first eligible extension price is 5816.25.

#### Downward wave: observed success

Five-minute EMA state is Bearish (EMA20 < EMA50 < EMA200); one-minute −DI > +DI throughout. The composite context is Transitional at ADX 23/24 and StronglyBearish at ADX >= 25. Direction-aligned DI is positive for this short wave even though raw DI balance is negative.

| ITI event or source tick | Price | Latest 1m ADX | Favorable E | D | Effective stop calculation | Output: illustrative p or observed label |
|---|---|---|---|---|---|---|
| Confirmed downward DC | 5808 | 24 | 5808 | 8 | 5808 + 8 = 5816 | Active, p = 0.57 |
| ExtremeChanged | 5805 | 27 | 5805 | 8 | min(5816, 5805 + 8) = 5813 | Active, p = 0.67 |
| ReversalChanged | 5807 | 23 | 5805 | 8 | min(5813, 5805 + 8) = 5813 | Active, p = 0.50 |
| ExtremeChanged; half-δ tightening | 5804 | 28 | 5804 | 4 | min(5813, 5804 + 4) = 5808 | Active, p = 0.71 |
| ExtremeChanged | 5802 | 31 | 5802 | 4 | min(5808, 5802 + 4) = 5806 | Active, p = 0.78 |
| ExtremeChanged; BandLevel = 1 | 5800 | 33 | 5800 | 4 | min(5806, 5800 + 4) = 5804 | Active, p = 0.83 |
| Tick only; no ITI event | 5799.75 | 33 (unchanged) | 5799.75 | 4 | min(5804, 5799.75 + 4) = 5803.75 | No forecast revision; episode unresolved |
| First OvershootExtended | 5798.25 | 34 | 5798.25 | 4 | min(5803.75, 5798.25 + 4) = 5802.25 | OvershootReached, observed label = 1 |

Downward structural extremes can occur before BandLevel > 1, unlike the upward branch in this example. At 5804 the price is not a full band below the stored extreme 5805, but it is a new low and has moved at least a band from the reversal anchor 5807, so the detector's additional new-low branch emits ExtremeChanged. At 5800, BandLevel is exactly 1, so the event is not yet an overshoot.

At 5799.75, BandLevel is > 1 but the movement from the stored extreme/anchor 5800 is only 0.25: neither applicable extreme condition is satisfied. There is no ITI event, although the tick still advances the virtual stop. At 5798.25, price <= 5800 − 1.6 = 5798.4, and the tick-grid price satisfies both the extreme condition and strict overshoot condition. Thus first extension occurs at 5798.25 on this path, not automatically at 5799.75. This difference comes from detector history and branch rules, not different ATR or stop formulas. Other paths may produce other eligible boundaries.

#### Upward wave: observed stop-first failure

This is an alternative branch from the upward example at 5814, not a continuation after its success. Prior state: E = 5814, D = 4, stop = 5810, last illustrative p = 0.76. The bullish five-minute EMA ordering persists, but one-minute ADX weakens and DI alignment can deteriorate.

| ITI event | Price | Latest 1m ADX / DI | Effective stop calculation | Output |
|---|---|---|---|---|
| Trending on pullback | 5812 | ADX 25, +DI still dominant | max(5810, 5814 − 4) = 5810 | Active, illustrative p = 0.55 |
| Trending on stop tick | 5810 | ADX 22, −DI now dominant | max(5810, 5814 − 4) = 5810 | StopTriggered, observed label = 0 |

At 5810, price equals the active long stop: 5810 − 5810 = 0 satisfies the inclusive trigger. No first extension has occurred. Resolve the episode before publishing any active forecast for that tick's Trending event. The stop does not loosen to 5808 or revert to an 8-point distance on the pullback. Bullish EMAs cannot override the observed failure; the terminal label does not rewrite the earlier 0.76 or 0.55 forecasts.

#### Downward wave: observed stop-first failure

This is an alternative branch from the downward example at 5802. Prior state: E = 5802, D = 4, stop = 5806, last illustrative p = 0.78. The bearish five-minute EMA ordering persists, while the rebound weakens ADX and reverses DI alignment.

| ITI event | Price | Latest 1m ADX / DI | Effective stop calculation | Output |
|---|---|---|---|---|
| ReversalChanged | 5804 | ADX 26, −DI still dominant | min(5806, 5802 + 4) = 5806 | Active, illustrative p = 0.53 |
| ReversalChanged on stop tick | 5806 | ADX 22, +DI now dominant | min(5806, 5802 + 4) = 5806 | StopTriggered, observed label = 0 |

At 5806, price equals the short stop: −1 × (5806 − 5806) = 0 satisfies the inclusive trigger. No first extension has occurred. Publish terminal failure before any active event revision, retain the tightened stop, and preserve earlier forecasts unchanged. These stop ticks happen to emit ITI events; the identical stop outcome must also be detected on a tick that emits none. A failed virtual episode is a stop-trigger outcome, not a claim about an actual exit fill, commission, or realized cash P&L.

## 9. Actor ownership and recovery

The ITI source and existing stop owner supply ordered updates. Maintain one serialized predictor context per contract/tracker/policy, containing HMM state plus active episode state. Stop checks run on source ticks through the existing monitor/replay path, even when no ITI event is emitted. Coordinate those checks and event delivery with source sequence identifiers so the predictor cannot publish an active score after a known terminal trigger.

Reuse existing C# actor, NATS/MessagePack, scheduler, and projection conventions. Avoid two competing stop implementations. The virtual research stop should call the same reusable policy as the existing strategy in replay, with a separately owned virtual state. Actual broker stop handling remains with the execution owner. Checkpoint model-bound alpha, event position, episode target, effective stop/watermark, and last source sequence. Reconcile or replay after a restart, and identify gaps explicitly.

Checkpoint the tightening latch, initialization provenance, source epoch, indicator references and artifact version as well. Reset alpha to pi on a new session, contract/tracker segment, incompatible policy/artifact activation, or unrecoverable gap; a normal confirmed DC starts a new episode but does not reset sequence memory. Activate a replacement bundle at a session boundary after the old episode closes. Recoverable delivery gaps pause publication until contiguous replay completes; unrecoverable gaps censor the episode and start a declared segment. Replay and restart must preserve the same terminal result and forecast revisions without double publication.

## 10. Evaluation and tests

Compare the original event-only HMM and simple event-frequency/Markov baselines on auxiliary next-event metrics. For the primary outcome, compare (a) the historical resolved-episode rate, (b) a direct-feature logistic baseline, (c) a categorical-event-only HMM state + geometry head, and (d) the full contextual predictor. The direct-feature baseline receives **every direct full-head feature**: event encoding, direction, stop/target distance, stop phase, favorable excursion, time remaining, ADX/change, aligned DI, both EMA gaps and market_context. Its sole omission is filtered alpha. Use the same transforms, weighting and regularization selection procedure wherever applicable. Select the strongest non-HMM comparator (a or b) by validation DC-anchor Brier, then log loss, then simpler rate model for a tie within 1e−10. This choice cannot use test scores.

Score comparisons on identical full-model-eligible snapshots and resolved episodes. Report a separate baseline coverage panel on all of its own eligible episodes; never compare metrics from different missing-data cohorts. Drop censored/ambiguous labels from binary metrics, retaining their counts and original reasons. A full-model input outage does not erase an independently valid episode outcome. The primary acceptance claim is incremental HMM value versus the selected non-HMM baseline, not superiority over a deliberately weaker feature set.

Report binary log loss, Brier score, reliability by probability band, and coverage. Report DC-anchor forecasts separately, then snapshot results by event type, market context, direction, stop policy, and remaining horizon. Group uncertainty estimates by session or wave. List success, stop, expiry, invalidation, and censoring counts. A separate trading replay measures costs and execution effects before any score controls orders.

Run the predeclared paired five-minute-versus-one-minute ADX/DI diagnostic on the same held-out sessions, preserving five-minute ATR/EMA, event/stop labels, sessions and source price path. Recompute the composite market_context using each variant's own ADX/DI timeframe; do not hold an ADX-derived context fixed while claiming to change all ADX inputs. Fit each variant on the same chronological partitions with its own qualified indicator readiness, and report both common-eligible-cohort results and separate coverage. The primary v1 remains one-minute ADX/DI. Compare DC scores and later event revisions, probability calibration, and log loss/Brier score. Define fast versus slow by each fold's median resolved episode duration in head-training data (fast <= median; slow > median), then report test results separately without recomputing that threshold. Record eventual net P&L, drawdown, and missed large winners when evaluating entry filters, including aligned bullish/upward and bearish/downward cohorts and conflicting-regime cohorts. Use those results to assess the practical bias toward strongly directional opportunities.

Required tests include terminal-event alpha updates exactly once (including stop-tick emissions), post-resolution sequence continuity, backlog Current/HistoricalOnly suppression, equal-time bar/event ordering, recorded versus simulated availability modes, raw versus grid stop thresholds, bounded target projection with unavailable propagation, qualified OHLC ADX versus rejected legacy DX, target-first, stop-first, no-ITI-event stop trigger, trailing ratchet between event snapshots, new DC and session expiry, same-tick ordering, first extension consumed once, target unchanged after success, duplicate events, restart parity, and no future leakage. Verify that every unresolved accepted ITI event produces either a numeric forecast revision or an explicit probability-null unavailable revision and that resolved observations are excluded from forecast metrics.

For indicators, test +DI/−DI direction independently of ADX strength, strict five-minute EMA ordering, all five context categories, latest available completed five-minute EMA snapshots, one-minute bar availability, five-minute ATR threshold capture, DST and early closes, and EMA/ADX warm-up. A five-minute EMA/ATR or one-minute ADX snapshot must not appear before its bar closes and it becomes available. Test five-minute EMA refresh independently of one-minute ADX refresh, positive five-minute ATR normalization, and frozen DC ATR despite later updates. Verify positive alignment for both bullish DI in an up wave and bearish DI in a down wave, and verify adx_change_1m uses adjacent closed bars even when many ITI events share one indicator snapshot.

For numerical scoring, retain the v0.1 two-state categorical fixture as a core-regression test:

    pi = [0.6, 0.4]
    A = [[0.8, 0.2], [0.3, 0.7]]
    B = [[0.5, 0.1, 0.1, 0.1, 0.1, 0.1],
         [0.1, 0.3, 0.2, 0.15, 0.15, 0.1]]

After symbol 0, alpha = [15/17, 2/17] and next-event probabilities = [337,129,107,96,96,85] / 850. For a fixed probability-head fixture with intercept 0 and coefficient ln(3) on a single feature, inputs 0 and 1 must yield 0.5 and 0.75. Add mixed-emission likelihood, normalization, artifact-round-trip, and feature-order fixtures. Validate train/live scoring parity with one shared preprocessing contract.

### Predeclared context ablations and exact metric definitions

Keep the primary model fixed. Diagnostic A removes market_context and both EMA gaps from HMM emissions and the head; its head-transform fit uses exactly that reduced schema. Diagnostic B keeps the primary schema, but the HMM consumes the market_context categorical likelihood only when its constituent snapshot identity changes, and each indicator-derived continuous likelihood only when its own snapshot/derived-input identity changes. Both EMA gaps refresh together when their EMA or denominator ATR snapshot changes. When the preceding ADX snapshot changes, the ADX-change derived-input identity changes too. The first event of every segment consumes all ready context terms regardless of prior-session snapshot identity. Omit unchanged terms (likelihood factor 1); retain event, direction and elapsed on every accepted event. Never exponentiate or repeat a static term to imitate missing refreshes. The head still sees the latest eligible values at every forecast. Train each ablation with its exact inference likelihood and the same fold/seed rules. Report comparisons without selecting a replacement primary model from test results.

For numeric scores with resolved labels, DC-anchor metrics give one weight per episode with a valid initial DC score; a missing anchor cannot be replaced by a later score. Later-snapshot metrics give weight w = 1/N to each of the N eligible nonterminal numeric forecasts in that episode. Probability-null revisions and terminal observations are excluded from N and listed separately in coverage. Brier = sum(w × (p − y)^2)/sum(w); log loss = −sum(w × [y ln(p) + (1−y) ln(1−p)])/sum(w), clipping probabilities to [1e−12, 1−1e−12] **for log-loss computation only**. DC and snapshot metrics are always separate panels; no combined gate.

Use ten fixed bins [0,0.1), ... [0.9,1]. Episode-balanced ECE = sum over nonempty bins of (bin weight / total weight) × abs(weighted mean p − weighted mean y). Do not merge or omit sparse bins. Define sparse as fewer than 30 distinct contributing episodes; display the counts and uncertainty, and make no bin-specific calibration claim. The R2 <=0.05 acceptance gate applies to DC-anchor ECE in the pooled four research test months and separately to the untouched final month. General snapshot ECE is an R2 diagnostic using the 1/N weights above; the separate R3 candidate-event cohorts have additional mandatory calibration gates in section 1. Empty denominator or insufficient evidence yields InsufficientEvidence, never a passing zero metric.

For primary Brier-difference uncertainty, use a paired session-block bootstrap with 10,000 replicates and seed 20261129. Within each test month, resample complete exchange-session blocks with replacement, retaining paired model/baseline scores and all episodes in a selected block. Pool the resampled months using their original session counts; for the final month bootstrap only that month. Use the 2.5th/97.5th empirical percentiles (linear interpolation) as the 95% interval. The comparison difference is full model minus its validation-selected baseline; negative is better. Brier improvement is (baseline Brier − model Brier)/baseline Brier. Compute pooled metrics from weighted records, not an unweighted average of monthly metrics, and publish each month separately. Preserve session blocks for calibration uncertainty too. The four research folds require the sample counts below; final confirmation additionally requires at least 100 resolved DC-anchor episodes, 20 successes, 20 failures and ten distinct sessions, otherwise report InsufficientEvidence and collect a new preregistered holdout.

### Proposed acceptance criteria

The following are initial, preregistered research gates, not established market standards or evidence that this model already works. Freeze them, the dataset manifest, feature schema, and baseline selection procedure before evaluating held-out data. A failed predictive gate favors the simpler baseline; it is not permission to tune on the test set.

| Area | Required evidence before accepting the experiment |
|---|---|
| Detector and stop correctness | All deterministic golden cases pass: initialization excluded; confirmed crossing included; exact ±δ does not extend; next eligible tick does; up/down branch asymmetry; band-anchor changes; half-δ tightening at equality; persistent latch; long/short ratchet; inclusive stop hit; no-event stop; stale/future inputs; no legacy stop fallback. |
| Lifecycle and recovery | Target consumed once; cutoff boundary, early close, DST and roll handled; duplicate/redelivery and checkpoint restart reproduce uninterrupted outcomes and revisions; ambiguity/gaps censored; no active score after a known terminal event. |
| Numerical and causal integrity | Finite nonnegative alpha summing to 1 within 1e−12; probabilities in [0,1]; shared offline/live scoring agrees within absolute 1e−10 on fixtures; artifact round trips preserve mapping/order. Changing bars or deliveries strictly after a forecast cutoff cannot change that earlier score; changing a publication to cross the cutoff must change its eligibility, not leak its value backward. |
| Coverage and audit | Report all seeds, confirmed DCs, warmup exclusions, missing/stale inputs, censoring and outcome reasons. On sessions with supplied required warmup and complete source history, full-model coverage >=95% of eligible DC anchors and unresolved event snapshots. Also report unconditional coverage; never hide exclusions. |
| Sample sufficiency | All four fixed non-overlapping research test months, 1,000 distinct resolved DC-anchor episodes in total, at least 100 successes and 100 failures, and 30 distinct sessions. A direction/regime subgroup needs at least 100 episodes and 20 of each outcome for a supported subgroup claim; otherwise report InsufficientEvidence. |
| Incremental HMM value | At DC anchors, at least 2% relative Brier improvement over the strongest non-HMM baseline selected on validation data, no worse log loss, and a paired session-block bootstrap 95% interval for model-minus-baseline Brier entirely below zero. A zero-Brier baseline cannot be improved and favors the simpler model. All candidates use identical eligible episodes/features where applicable. |
| Calibration and repeated observations | DC-anchor expected calibration error <=0.05 using the fixed bins and formula above. Report per-bin unique-episode counts and session-block uncertainty; sparse bins remain visible and cannot support a calibration claim. Report DC anchors separately from correlated later snapshots and check context-removal/refresh ablations. |
| Final confirmation | Keep the final month untouched until selection is complete. Require strictly positive Brier improvement, no worse log loss, the same DC-anchor calibration gate and the explicit final-month sample minimum there; otherwise report unconfirmed value. Never fit or select thresholds using that month. |

Retain paired one-minute/five-minute ADX comparisons and per-direction results because detector asymmetry can create different label distributions. Publish dataset hashes, excluded counts, fold boundaries, random seeds, model versions, and baseline scores with results. No live trading threshold follows from these gates: observe-only integration comes first; a later entry filter requires separate cost-aware replay with verified contract multipliers, commissions, fresh execution quotes, and an explicitly selected risk policy.

## 11. Codex deliverables

This revision aligns the design and research specification documents only. Future implementation should first pin the event, calendar, indicator and stop contracts; build ordered episode/label replay and golden fixtures; then fit chronological baselines before adding the mixed-emission HMM and head. Add the versioned point-in-time adapter and atomic artifacts, followed by observe-only backend integration and UI display of backend-owned scores/status. Demonstrate the acceptance criteria before considering a trading filter. The primary score must be reviewable against its source price path, stop phase, indicator lineage and immutable historical revisions.

### Source references reviewed for this revision

- [Event vocabulary](../../TomasAI.IFM.Application.Contracts.MarketData.Analytics/IntrinsicTimeModeType.cs).
- [Detector and initialization](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Command/Model/FuturesItiSignalCompute.cs).
- [Ordered runtime and captured five-minute ATR](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesItiSignal/Realtime/FuturesItiOrderedRuntime.cs).
- [Trailing-stop implementation](../../TomasAI.IFM.Domain.Trade/Futures/Position/Plan/Model/FuturesTrailingStopModel.cs) and [freshness parameters](../../TomasAI.IFM.Application.Contracts.Trade/Trade/Position/Plan/TradePlanParameters.cs).
- [Daily entry ATR eligibility and separate strategy gates](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/TradeSelection/Model/DailyFuturesEntryRules.cs).

- [EMA SMA seeding and accumulator](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesEmaSignal/Command/Model/FuturesEmaAccumulator.cs) and [Wilder ATR accumulator](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAtrSignal/Command/Model/FuturesAtrWilderAccumulator.cs).
- [Legacy ADX formula](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAdxSignal/Command/Model/FuturesAdxSignalCompute.cs) and [legacy calculation-version publication](../../TomasAI.IFM.Domain.MarketData.Analytics/FuturesAdxSignal/Command/GenerateFuturesAdxSignal.cs).
- [Regular-session helper, without holiday overrides](../../TomasAI.IFM.Shared.Contracts/Compatibility/TomasAI.IFM.Domain.MarketData.Shared/FuturesTradingValueDate.cs).

Source behavior above describes the reviewed working tree. The implementation deliverable must record an immutable commit/hash and recheck these contracts before generating training labels.

## 12. Specification readiness and implementation boundaries

This v0.10 baseline resolves the review findings as design decisions: (1) all accepted terminal/nonterminal events update alpha once, (2) event-time features and publication-currentness are distinct, (3) immediate-next-tick target projection is deterministic with no head imputation, (4) locked versus latest ATR normalization is explicit, (5) timeframe diagnostics recompute ADX-derived context, (6) indicator formulas/readiness/freshness are versioned, (7) the holiday-aware session manifest has an owner and fail-closed admission rule, (8) decimal/binary64 and grid boundaries preserve source semantics, (9) the non-HMM comparator has identical direct features, and (10) fold dates, fitting choices and metric/bootstrap calculations are fixed. It additionally separates the native trigger audit from normalized entry economics, fixes wave-side/population semantics, introduces planned pre-close exits and causal executable-quote rules, and requires candidate-event calibration. These are research requirements; current implementation is preserved until later work is explicitly authorized.

The aligned research specification translates these decisions into contracts, actor/query ownership, artifact schemas, producer work, replay operations and acceptance cases for later implementation. Mandatory supplied artifacts are the hashed tick/availability manifests, qualified indicator histories/checkpoints, ES session/roll files, immutable source revisions, and the frozen experiment manifest. Their absence is a named implementation/data-admission failure, not an unresolved design default or permission to invent values. Specification-ready means requirements are concrete enough to specify and test; it does not mean data coverage, runtime support, predictive performance, or trading safety has already been demonstrated. No code, workflows, live trading settings, or production data are changed by this design revision.

## 13. Delivery evidence and scoped acceptance

This revision aligns with the phased implementation plan v0.2 and research specification v0.3. It adds implementation-evidence contracts, not a new prediction target, experiment fold, entry threshold or trading permission.

**EntryScoreMap/v1.** Before entry calibration, explicitly generate immutable out-of-sample scores for the separate entry validation/test partitions. Pin a qualified bundle and all fitting/preprocessing/regularization cutoffs for each partition; each cutoff must precede its first evaluated session. Default to one qualified frozen bundle across both entry partitions without retraining. Lock bundle assignments before entry-validation outcomes are inspected; no assignment may depend on entry-test results. If no qualified causal assignment exists, return EntryScoreUnavailable, not in-sample scores. Requalify actual-contract ticks, calendar/rolls, availability, indicator warmup and causal replay for those partitions even when they lie outside the original model-year dataset. Keep entry-test outcomes/scores sealed until the prescribed release. Report score IDs, partition/bundle hashes, input references and replay evidence; P7 explicitly owns this work before P8 calibration.

**HoldoutAccess/v1.** Enforce partition/role access before replay can produce labels. Admission can read provenance/continuity, not outcome-derived summaries; replay workers can compute and write into sealed storage; fitters can read only authorized training/validation partitions; controlled evaluators can read a holdout only after the required artifact/settings lock. General queries, UI, exports and logs must not reveal sealed rows, raw paths or outcome-derived summaries. Data-layer controls must apply through alternate manifests and direct readers, not just the UI. Log denied requests without sensitive payloads. Release the research tests after primary-procedure lock, October after final-bundle/report lock, entry validation after bundle/clock/selection-protocol lock, and entry test after tau/cohort/execution lock. Release decisions are auditable immutable records; a changed run/bundle cannot inherit release for an incompatible experiment. Sealed machine processing is permitted only within its scoped job and must not leak results to selection interfaces.

**EconomicRestart/v1.** Initial economic comparison runs are deliberately non-resumable. A crash/cancellation in P7–P9 leaves a Failed/Cancelled attempt and immutable partial output, never completed economics. Restart the entire affected comparison partition (all policies and, in validation, all tau candidates) from its initial portfolio/source cursor under the same locked manifest in a fresh attempt namespace. Do not reuse partial orders/fills/fees/positions/risk reservations or combine attempts. Commit a completed report reference and attempt completion state atomically; consumers read only that completed attempt. Idempotent publication cannot append the same fills/fees twice. Existing detector/HMM/episode checkpoints still support their declared replay recovery, but are not financial checkpoints. Native audit evidence remains immutable input. Financial checkpoint/resume is a separate future variant, not implied by general run restart support.

**OperationalPressure/v1.** Before operational shadow claims, declare isolated-test offered rate R, queue capacity B, memory budget M, durable-spill limit D (zero if unused), cancellation deadline C and in-flight allowance. Run ten minutes at R, a one-minute 2R burst, and a 30-second blocked-consumer interval. Each admitted source identity must be processed once, durably pending, or explicitly failed/censored; never silently lost. Saturation must bound resources and use durable backpressure/replay or fail closed, suppressing Current publication until continuity is proven. If retention/recovery cannot preserve continuity, abort the research attempt with declared gaps rather than publish misleading scores. Check terminal ordering, bounded cancellation and no production impact; report measured latency/queue/memory/spill high-watermarks without inventing a universal latency SLA. Offline queue/fault fixtures begin in P1/P3; P4 repeats alpha parity under load; P10 owns full shadow qualification. Artificial stress fixtures are test data, not economic evidence.

**AcceptanceClosure/v1.** Track each acceptance-case slice by research scope, implementation phase, artifact and evidence status. Early phases may pass their own completed slice while a later slice remains explicitly Deferred; they cannot claim the whole case or later research stage passed. R2 correctness excludes R3 economics and optional R4 UI, avoiding circular dependencies. Artifact/inference fixture parity is not recorded-source live parity. Optional R4 remains Not requested, not silently Passed. The plan's closure table assigns final verification points; staged claims and report publication must reject missing/failed/deferred mandatory evidence. All implementation phases remain Not started.
