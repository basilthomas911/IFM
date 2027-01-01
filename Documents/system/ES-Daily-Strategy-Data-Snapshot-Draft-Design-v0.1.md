# ES Daily strategy data snapshot — draft design

**Revision:** 2.2 — adopted overlapping afternoon windows and immutable publication compatibility.  
**Status:** Draft for review; not an implementation authorization or a completed specification.  
**Evidence basis:** Current C# source and retained December 18, 2026 published ES/Daily configuration. Published examples are evidence, not new defaults.  
**Scope:** Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension; Daily ES futures horizon only. Each has its own immutable snapshot projection and complete five-operator outline. No combined mandatory four-strategy input payload is required. Options and Weekly/Monthly strategy workflows remain excluded.  
**Change boundary:** Documentation only for this revision. No application/test/configuration/schema changes, builds, services, financial execution or Development startup. Preserve DR1/SB1/V33/original V8 and all accepted evidence/data.  

## Current afternoon policy adoption and qualification boundary

The adopted new-entry windows are Morning Bull/Morning Bear **09:30–11:00**, Afternoon Bull Fade **13:30–15:00**, and Afternoon Bear Extension **13:30–15:45 continuously**, in America/New_York, start inclusive/end exclusive and clipped by the session calendar. Regular flatten remains **15:45**, with the existing shortened-session cutoff. Morning Bear DD1750 and the selected Morning Bull stop policy are unchanged; no EMA exit is adopted.

The router evaluates at most one selected strategy. During 13:30–15:00, each afternoon candidate uses its own native DC/EMA clock: two qualifying candidates produce **AMBIGUOUS_SELECTION**, one visible routing error, zero workflow dispatches and zero orders. There is no invented priority. Confirmed open/pending financial ownership still takes precedence over new-entry selection; an existing position is managed by its owning strategy outside its entry window. Exits remain independent.

[The adopted raw-tick research study](D:/IFM/Backtesting/Research/afternoon-bull-1330-1500-bear-1330-1545-raw-2024-26-v1/report.md) reports **428 trades / $51,438.56 net** on 482 comparable sessions; 17 original exclusions remain excluded. All 73 Morning Bear trades are unchanged. Historical research skips conflicting same-observation offers (none occurred here); runtime ambiguity is an explicit routing error, not two dispatches. Research results are not Application/Development or financial admission evidence.

Current authoring uses `ES.Daily.EntryWindows.BullFade1330-1500.BearExtension1330-1545.v2`. Historical split publications remain readable without normalization. Bear signals and opportunity deadlines use the captured continuous window, normal TTL and flatten cutoff: 15:00 neither expires nor resets a continuous-window opportunity. A new immutable publication/configuration revision is required; old versions/hashes, prepared data and accepted package identities must never be rewritten. See [IN04 status and cold publication requirements](ES-Daily-IN04-Live-Source-Binding-Status-v1.md).

This current amendment governs older source-inventory descriptions below, including historical split windows, DD2000, 15:55 and legacy fanout labels. It does not relabel their original receipts as qualification of this changed candidate. Preserve DR1/SB1/V33/V8 and R24. Development and financial execution stay stopped; full crash recovery remains deferred.

**Revision 2.1 governing clarification:** Pending is financial submission state and a displayed in-progress workflow status, never a completed pipeline decision or fourth terminal outcome. The originating workflow awaits its broker response using asynchronous I/O. Later in-session entry triggers produce an immediate financial-gate No Trade without starting another strategy evaluation or queueing a future order. Sections 33.12–33.14 record the inspected candidate broker message inventory and specify two missing normalized notification contracts, `OrderSubmissionAcceptedEvent` and `OrderSubmissionFailedEvent`, for future implementation. They derive from the existing broker protocol; no second submission protocol is introduced. The two event types are defined in this design only, not added to application source. Emulator acceptance-before-fill ordering remains required; out-of-order real-broker callbacks and full crash recovery remain deferred. Preserve [exact revision 2.0](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-2.0-archive.md), SHA-256 `8c92ecbffb06d2fe5c78a47f8d0ee15c0666677f92da290b12ac382400d421bd`. Documentation only.

**Revision 2.0 governing clarification:** Sections 33.9–33.11 define the remaining three router clarifications: Entry versus ManageExisting filters/operator behavior, financial publication generation/version and cross-contract blocking, and branch-local input evaluation. The revised §33.4 tree governs earlier generic continuation/required-facts wording. Broker-ticket waiting and pending No Trade records remain as approved in §33.8. Real-broker out-of-order callbacks and full crash recovery remain deferred; no extra startup/reconciliation protocol or market-data I/O is introduced. Preserve [exact revision 1.9](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.9-archive.md), SHA-256 `3f14342fb589fa00703d9ad48313c3edb95e6bb469cf01d6fe464482ff7171f4`. Documentation only: no source/configuration/schema changes, tests, builds or service activation.

**Revision 1.9 governing clarification:** Section 33.8 requires the submitting workflow to wait for the broker submission response. Pending is an in-progress financial/workflow status, not a pipeline decision; only a correlated broker acceptance ticket permits Order Submitted. Later in-scope entry triggers during the pending submission produce an immediate recorded No Trade at the financial routing boundary, without running the strategy operators or queueing another order. This is an explicit exception to ordinary None/log-only behavior. Asynchronous transport is permitted, but fire-and-forget workflow completion is not. Broker callbacks, market/quote advancement and independent financial exits remain independently runnable. This supersedes earlier immediate-return handoff wording for this route; it does not change accounting or implement full crash recovery. Preserve [exact revision 1.8](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.8-archive.md), SHA-256 `9e735f380578a17292437139b1faaa25032fc5ce15d5322fb1f133ebec298cbd`. Documentation only; no runtime acceptance is claimed.

**Revision 1.8 governing clarification:** [Strategy Router (§33)](#33-strategy-router) is the controlling design for horizon selection, strategy-selection filters, cached financial state, single-strategy dispatch and routing outcomes. Exactly one selected strategy enters the workflow. No selection produces an operational log only; routing errors produce one visible Strategy Error before any operator runs. This supersedes earlier unconditional four-snapshot/four-pipeline capture, four-participant arbitration, four-parent/twenty-decision counts, and out-of-window/disabled-target workflow requirements wherever they remain in historical sections. The approved regular entry windows are Morning Bull/Bear [09:30,11:00), Afternoon Bull Fade [13:30,15:00), and Afternoon Bear Extension [15:00,15:45), ET. Open-position continuation is distinct from entry-window eligibility; independent exits remain mandatory. Preserve [exact revision 1.7](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.7-archive.md), SHA-256 `de78f76160a14ce7b3ee5d1775bac93fb206d6a3ae34c52f1b5fdead34717d76`. Documentation only: the current implementation, published configurations, case bank and research baselines are not migrated or qualified by this revision.

**Revision 1.7 governing clarification:** Section 32 defines the description string saved with every actually processed decision and reused unchanged by the UI. Describe the observed state/value, the required state/value and the resulting decision in one or two sentences. Preserve every positive intermediate decision through and including the terminal decision; never fabricate downstream decisions to fill five slots. The five operators remain the pipeline's available stages, not a mandatory count of executed decisions. This section supersedes older five-record finalization wording for the current route while preserving historical records. This revision documents the approved requirement; it does not implement new wording, change strategy rules or execute a backtest.

**Revision 1.4 governing clarification:** Both ITI completions and native price-milestone observations use one bounded volatile entry dispatcher for the ES/Daily trading scope. Capture all four immutable snapshots at their original observation before waiting; process one trigger batch at a time and await all four target pipelines before starting the next batch. Within a batch, targets may coordinate concurrently for group selection. Different source kinds must not have independent competing workers. Preserve per-source admission order and record the source order/arrival evidence; do not sort a late live event into a historical entry or wait indefinitely for a possibly missing counterpart. Coalesce only with actual same-observation publication evidence; the fact owner's shadow detector emission flag is not proof that a live ITI completion was published. Preserve actual ITI events, full source identity and opportunity compare-and-mark. Remove queued work on read, bound pending work, diagnose overflow/expiry/cancellation, join owned work at shutdown and never retry/replay executable intent. Price accumulation, financial acceptance, open-position monitoring, stop/target/native/time exits and existing financial recovery remain outside this entry dispatcher. No raw financial source lock or financial intake callback may await strategy completion. Deterministic research may pause its logical source iterator at a row barrier for next-record fill semantics; the exit kernel itself is independent and must consume every delivered raw row before entry handling. Preserve [revision 1.3](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.3-archive.md), SHA-256 `cb43635442492b87c2458b2db1f29649b6d97b15179fc0dfe9ae561aa05d4936`.

**Revision 1.3 governing clarification:** Intrinsic-time events establish the native waves and thresholds. Every raw observation updates those facts, and the original research can select Morning Bull/Bear entries at a first price crossing between ITI publications. Preserve every ITI evaluation and additionally capture a truthful fact-only price-observation trigger when an existing first Bull 0.15/0.25 or Bear half-threshold tuple first appears and no actual ITI covers the same original observation. Afternoon entries retain their exact original native extension semantics; a raw threshold touch is not a substitute extension. Coalesce simultaneous price milestones into one additional source trigger, with no time-window, eligibility, direction-approval, configuration or financial filter before capture. All four immutable snapshots and five operators per target use the same C# route. Source observers publish facts and never approve a trade. Nonmilestone raw ticks do not each require a workflow. A price observation has its own truthful source kind/identity and must never be fabricated as an ITI publication. This approved clarification governs older ITI-only wording throughout this draft. Best effort realtime evaluation, no operational strategy replay and separate financial-owner resilience remain unchanged. Preserve revision 1.2 byte-for-byte in [the design archive](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.2-archive.md), SHA-256 `c302af38d91ab99a6da674513ba19abbcdffd762d70bd7dfaa80badafec9b9c0`.

**Revision 1.2 changes:** Clarifies missing legacy-input treatment and research qualification scope; defines opportunity matching separately from execution/P&L parity; requires shared C# evaluator/policy/binding evidence and enforced snapshot-only economic reads; and separates scenario time from physical operational time. Full legacy archival and Morning Bear historical coverage remain explicit qualification prerequisites. Best-effort realtime evaluation, unconditional immutable snapshot capture, no operational strategy replay and deferred financial/exit resilience remain unchanged. Design document only; no specification, code, configuration, schema, service or test changes.

**Revision 1.1 changes:** Adds general P&L-skewness/risk explanations under each strategy and a shared measurement contract. Adds distinct Research Backtesting and Application Backtesting implementation-change outlines: preserve legacy research references, compare redesigned C# behavior transparently, and make application workflow evaluation directly consume immutable snapshots through the same C# operators used in Development. Strategy configuration is resolved into snapshot data; no operator-specific live parameter/data lookup is allowed for economic decisions. Full lifecycle tests additionally provide controlled fills, later observations and monitoring inputs. Adds a staged C#-first/Rust-later boundary. Performance improvements are goals to measure, not claimed results. Best-effort realtime/no operational strategy replay and deferred financial/exit resilience remain unchanged. Documentation/inventory only; no code, parameter, schema, service or test changes.


**Revision 1.5 governing bridge clarification:** [In-memory financial bridge design 2.6](ES-Daily-InMemory-Financial-Bridge-Design-v1.md) and section 30 define the replacement source/protection/financial interface. Market observations advance in RAM; native/source acknowledgement is not an SQL or broker receipt. Material financial intent/evidence, fills/accounting and required protection/recovery state stay durable under the existing financial owners. Independent exits receive the ordered price path even without an ITI or entry workflow. No per-tick-SQL exception is approved. Earlier committed-source/journal implementation assumptions do not govern the new bridge; their existing legacy code/evidence remains unchanged and unselected until explicit qualification.

**Revision 1.4 archive:** [Exact prior design](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.4-archive.md), SHA-256 `72d9d895856b24f878142d7505dec6c1743c985a1263ad81971571694e07464d`. Current integration is 1/8 qualified (12.5%), for IN00 build readiness only; this document is not a new bridge pass.

## 1. Objective and meaning of Daily

During healthy realtime operation, route each distinct ES/Daily ITI or supported strategy-event trigger using one immutable routing context. Select its applicable trading horizon first, accounting for cached position ownership, then apply that horizon's strategy-selection filters. Return exactly `Selected(strategy, purpose)`, `None(reason)`, or `Error(code, explanation)`. Only Selected creates one strategy-specific immutable snapshot and invokes one workflow; snapshot construction itself does not rerun selection or perform eligibility validation. Section 33 defines the complete controlling contract.

Daily remains the instrument/session data horizon. Morning and afternoon are intraday trading horizons, not different indicator candle resolutions. The router and selected workflow consume typed readonly facts from the same source cut; neither reads the evolving mutable head midway through a decision.

**Controlling flow:** `trigger → cached financial state + event-time horizon → routing filters → one strategy / none / error`. Selected workflows record every actually processed operator decision through the terminal outcome, together with their immutable snapshot and captured financial revision. None is logged without a workflow, strategy-decision event or Strategy Updates row. A routing Error is a documented exception: record one error with routing evidence and display it in Strategy Updates; no pipeline operator is reported as evaluated.

**Persistence boundary:** Existing event sourcing and PostgreSQL projections retain selected-workflow snapshots/actual decisions and routing-error records. No-selection operational logs do not create strategy-state parent/detail records. Financial orders, fills, accounting, reductions and exits retain their separate mandatory durable records regardless of the routing result. No executable strategy replay or recovery completion is introduced.

The session/fact owners supply measurements and provenance. The Strategy Router owns horizon and strategy selection; the selected operators own their remaining contextual assessment, trade setup, composition and risk decisions. Record routing evidence in the selected snapshot instead of recomputing those selection filters at every operator. The financial owner remains the authoritative source of position/submission state and financial admission.

This is an architectural ownership change. Removing or changing an economic strategy rule is a separate review decision; this draft inventories current behavior before proposing simplification.

## 2. Current architecture and identified problems

Current executable route:

`Ordered market inputs → ES/Daily session calculation and eligibility → accepted committed decision → opening preparation → Regime Discovery → Market Condition → Trade Selection → Order Composition → Risk Management → single actor/broker`

The session calculation currently applies entry windows, EMA conditions, guard fractions, pressure eligibility, source eligibility, consumption and capacity arbitration. `EsDailyOpeningDispatch` starts an executable workflow only for a committed accepted capacity-owning decision. `EsDailyWorkflowEntry` and `EsDailyDecisionSourceVerifier` require that accepted decision. Trade Selection subsequently validates its geometry and authority again.

Some original trade/indicator evidence is already frozen. There is not one complete trigger-bound input contract: Market Condition captures latest quote/trade/ATR/feed/calendar observations when its stage executes, and opening preparation reads configuration/account state after the session decision. The normal ITI completion bridge can create separate analysis-only workflow rows; those rows do not prove that the resident executable entry route evaluated a setup.

The December 18 Bull Fade investigation also found a timestamp-contract defect: newer indicator calculation metadata preceded the associated bar end by tens of milliseconds, causing common-cohort capture to retain an older cohort. The redesign must address truthful time/availability semantics and precise diagnostics; merely moving the old check into Trade Selection would retain the defect.

## 3. Exact current requirements of the four sub-strategies

### 3.1 Common definitions and boundaries

- Instrument: resolved current ES futures contract for the session; pin the exact contract and rollover resolution evidence per snapshot. Do not embed a calendar contract such as ES20270319 in strategy logic.
- Current contract specification: USD, 0.25-point tick, $50 per point per contract. Resolve and version these instrument facts; the values here describe ES.
- Two ordered ITI detector clocks: Bull uses `T = max(completed five-minute ATR14, 10 points)`; Bear uses a fixed 15-point threshold. Preserve the exact threshold and detector checkpoint used at each event rather than recomputing past waves from the latest ATR.
- Keep the original detector policy `ES.ITI.OriginalAsymmetric.v1` and its exact DC/extension semantics. This draft does not redefine that detector. Record its implementation/version and source lineage.
- Strong Bull at DC: EMA20 > EMA50 > EMA200. Strong Bear at DC: EMA20 < EMA50 < EMA200. These are completed five-minute observations qualified at the directional change, not a replacement EMA stack sampled later.
- DC and subsequent crossing/extension must be ordered original observations from the same contract/session/clock lineage. Entry evidence must be causal and current where required. No historical catch-up or stale intent may authorize a retroactive entry.
- Windows are America/New_York local session times, start inclusive and end exclusive, adjusted by the authoritative trading/shortened-session calendar. A window boundary is not a scheduled trade.
- The approved normal flatten is 15:45 ET; shortened flatten remains 12:45 ET. Older 15:55 publications are historical evidence, not the new routing default. Resolve the actual session flatten through the calendar/policy and pin it; do not infer it from the computer's local timezone.
- Current assignment permits at most one ES contract and coordinates a shared opening capacity decision. Distinguish strategy arbitration from final financial capacity. No silent ordering by whichever actor happens to finish first.

### 3.2 Requirements matrix

| Requirement | Morning Bull | Morning Bear | Afternoon Bull Fade | Afternoon Bear Extension |
|---|---|---|---|---|
| Policy identity | ES.Daily.MorningBull.GuardedEntry.v1 | ES.Daily.MorningBear.ATR10.Drawdown2000.v1 | ES.Daily.AfternoonBull.ExtensionFade.v1 | ES.Daily.AfternoonBear.ExtensionShort.v1 |
| Entry window | 09:30–11:00 | 09:30–11:00 | 13:30–15:00 | 13:30–15:45 continuous |
| Detector/wave | Bull clock, upward DC | Bear clock, downward DC | Bull clock, upward wave | Bear clock, downward wave |
| Trade direction | Long | Short | Short, fading upward extension | Short, continuing downward extension |
| EMA condition | Strong Bull at RTH DC | Strong Bear at RTH DC | Strong Bull at RTH DC | Strong Bear at RTH DC |
| Entry event | Subsequent price reaches DC + fT, before first extension | Subsequent price reaches DC − 0.5 × 15 = DC − 7.5, before first extension | First upward overshoot extension in window | First downward overshoot extension in window |
| Extra entry requirement | Preceding downward DC and available Morning Bull guard features; f is 0.15 or 0.25 | Completed five-minute signal-time ATR14 >= 10; researched policy exactly ATR10 / drawdown $2,000 | Shared failure-conditioned pressure evaluation | Shared failure-conditioned pressure evaluation |
| Pressure behavior | Shared pressure filter applies | Current code replaces pressure eligibility with signal ATR eligibility; see §3.4 | Applies | Applies |
| Initial/trailing protection | Bull threshold T rounded upward to a valid tick, anchored to actual fill | Cash high-water drawdown $2,000; current one-contract equivalent 40 points before fee adjustment | Bull threshold T rounded upward to a valid tick, anchored to actual fill | 15-point trailing distance from actual fill |
| Normal profit exit | First subsequent upward Bull native extension | First subsequent downward Bear native extension | Price reaches midpoint of DC price and signal price | Actual short fill − 7.5 points |
| Other exits | Trailing stop, session flatten, protection failure | Cash drawdown, session flatten, protection failure | Trailing stop, session flatten, protection failure | Trailing stop, session flatten, protection failure |

For the current continuous Bear Extension publication, a pre-15:00 trigger remains bounded by its normal opportunity TTL and 15:45 flatten, not an artificial 15:00 window end. A first extension is never recreated at a boundary. Historical split publications retain their captured earlier end for exact reproduction.

Morning Bull also carries a signal protection target equal to the first tick strictly above DC + T. This is not interchangeable with its actual monitor's native-extension exit. Preserve both their roles. Bull Fade's raw midpoint may lie between ES ticks; the final composition must follow an explicit, pinned rounding/pricing policy. This draft does not invent a rounding direction.

### 3.3 Morning Bull historical guard — exact current decision

At the upward DC, retain:

1. `AtrRatio = DC ATR14 / Bull detector threshold`.
2. `ReversalEfficiency = (DC price − preceding-down-DC path low) / accumulated absolute price movement from that low`, or zero when the denominator is zero.
3. `VwapDistanceT = (DC price − RTH VWAP at DC) / T`.
4. `RthReturnT = (DC price − first RTH price) / T`.
5. At the first subsequent 0.15T crossing, `First15DownsideT = max(0, DC price − minimum price since DC) / T`.

Use the published monthly calibration from the **preceding six complete calendar months**, with its complete session roster, eligibility records, source hashes and calibration event. Cutoffs are ATR-ratio Q40, reversal-efficiency Q40, VWAP-distance Q80, RTH-return Q80 and first-0.15-crossing downside Q60; current quantiles use linear interpolation.

Current rule:

- If VWAP distance > its Q80 **and** RTH return > its Q80: no Morning Bull entry for that wave.
- Otherwise choose f = 0.15 if ATR ratio >= Q40 **and** reversal efficiency >= Q40; else f = 0.25.
- If f = 0.15 and first-crossing downside > Q60, use f = 0.25.
- Entry requires a later source ordinal than the DC and price >= DC + fT, within the morning window and before first extension.

Missing expected guard history is not an ordinary market No Trade. Guard preparation is reusable immutable data; snapshot creation must not rebuild six months of history per trigger or test.

### 3.4 Shared failure-conditioned pressure — exact current rule

Input measurements:

- Completed one-second bars; recent window `(signal − 30 seconds, signal]`.
- Baseline `(signal − 1,830 seconds, signal − 30 seconds]`, targeting 1,800 seconds, with at least 900 seconds for a usable volume rate.
- Relative activity = recent volume / 30 / baseline volume-per-second.
- Directional efficiency = wave-direction signed price change / summed absolute price movement in the recent window.
- Gap volume is volume after a gap exceeding 60 seconds; qualification requires gap-volume share <= 0.05, finite measurements and available recent observations.
- Failure severity = failed resolved waves / all resolved waves of the same detector clock/direction from the previous five eligible sessions. Failed means the wave did not reach extension. A missing *expected* session raises a history completeness failure. An actually insufficient qualified roster/no resolved waves uses the existing declared baseline fallback.

Current eligibility keeps baseline when context is unqualified/missing, severity < 0.5, or activity < 1. If qualified severity >= 0.5 and activity >= 1, reject continuation when efficiency <= 0.10; reject a fade when efficiency >= 0.50. Otherwise keep baseline. The fallback is an explicit existing economic policy, not permission to conceal arbitrary missing mandatory data.

**Current behavior to review:** Morning Bear calls the shared decision builder but then overwrites Accepted with its signal ATR >= 10 result. Consequently pressure cannot currently veto its entry. Applying the pressure veto to Morning Bear in the redesign would change the strategy; retaining/removing that exception must be explicit.

### 3.5 Composition, funding and lifecycle requirements

The following records current composition/financial/exit behavior and required input facts. It does not specify new resilient broker handoff or exit ownership; those are deferred to the portfolio risk-manager design (§8).

All four select a single ES futures leg in the required direction. Trade Selection produces a strategy intent; it does not claim an order has been composed or submitted. Order Composition binds exact contract, side, order instructions, pricing/rounding, protection and execution-policy references. Risk Management determines permitted quantity and monetary risk. The single actor atomically admits the financial effect and submits through the bound broker route.

The user-approved funding rule is $25,000 underlying margin and $50,000 required capital per contract. Include the effective versioned funding policy, available-capital observation, stop loss budget, fees, exposure/position limits and maximum contracts. The earlier controlled cases used a 2% Morning Bull recipe and an approved 5% Morning Bear/afternoon recipe; this is not evidence for imposing one percentage on every live strategy. Capture the actually assigned risk policies and flag inconsistencies.

After fill, protection is anchored to the actual fill, not the signal price. Morning Bear's cash peak is marked P&L net of opening costs; its drawdown logic and fee adjustment must remain reproducible. A fill after authorization/window/flatten expiry, an already passed target, insufficient approved protection distance, unverified handoff or unavailable exit source requires the existing protective disposition. Fills, cash, fees, positions and close outcomes remain financially durable.

Future ticks and actual fills cannot exist in the opening snapshot. Exit monitoring consumes new immutable market observations plus a separate fill-bound position/protection snapshot; never mutate the opening evidence to incorporate future outcomes.

### 3.6 Morning Bull: minimal inputs and decisions by pipeline operator

This subsection records the reviewed approach. It separates source production, reusable context preparation, unconditional per-trigger snapshot capture, and operator-owned validation/strategy evaluation. Producer receipts are captured evidence, not a prerequisite for creating the snapshot. It does not remove the current guard or pressure policy. Conditional comparisons are not inherently unreliable; the targets are duplicate business evaluation, inconsistent observations and repeated data retrieval/preparation. No numerical latency or branch-count claim has been measured by this document.

#### A. Capture the evaluation target and original time; decide availability in the pipeline

The snapshot records `TargetStrategy=MorningBull`, `Horizon=Daily`, the original ITI signal creation timestamp, its original exchange event timestamp, and whatever session/calendar/window configuration is available. TargetStrategy identifies what will be evaluated; it does not mean time-available or approved. Snapshot creation does not compute an eligibility verdict or reject a signal outside the window. Missing time/calendar/configuration is represented explicitly.

The operators determine time applicability from those immutable facts, not the current processing clock: for a normal session, Morning Bull's window is `09:30 <= original signal creation time < 11:00` America/New_York, subject to the calendar. Regime Discovery records the first applicability/evaluation decision; later operators consume the recorded outcome and apply only their own requirements. A signal at 11:05 still creates a Morning Bull snapshot and receives explained non-applicable/non-executable decisions. Missing time/calendar facts produce an unavailable decision rather than a guessed time window.

Morning Bear shares this window, but its future evaluation is separate from the Morning Bull target. Before implementation, reconcile existing CreatedOn/event-time semantics and prove that the selected timestamp preserves intended crossing behavior (§5.1). A signal originally in-window can still expire before execution; that is a later explicit decision, never a snapshot-creation filter.

#### B. Validate and prepare outside each signal's operators

| Responsibility | Validate/prepare when | Reusable output | Invalidation |
|---|---|---|---|
| Instrument/calendar/configuration | On load/publication/session activation | Exact contract/tick/multiplier, session boundaries, windows, versioned settings, permissions | Effective contract/session/configuration revision changes |
| Original market observations | Once at source ingestion | Ordered trade/quote facts with identity, timestamps, continuity and validity receipts | Source generation/epoch changes, gaps or faults |
| Completed EMA/ATR facts | Once per produced observation/cohort | Warm/valid values, exact bar identity/completeness, availability times and source receipts | New cohort or producer health failure |
| Historical guard | Once per applicable forecast month and accepted history identity | Five cutoffs, calibration/hash/roster receipt | Applicable month, input history or calculation version changes |
| Prior-session pressure history | Once per applicable session/history revision | Five-session directional failure context and qualification | Session/history revision changes |
| Session measurements | Incrementally as genuine source observations arrive | DC features, VWAP, path lows/variation, first-crossing facts, rolling pressure measurements | New ordered observations; prior snapshots remain unchanged |
| Economic calendar/feed readiness | Prepare/cache on updates | Event schedule and coverage, feed-generation status and their validity limits | Coverage expiry, schedule/feed changes or faults |

Prepared does not mean valid forever. Capture the prepared values/versions, source watermark, producer-reported statuses and original timestamps as they stand. Do not admit/reject the snapshot based on them, wait for them to become ready, or block dispatch until preparation completes. Owning pipeline operators decide whether those facts are sufficient, fresh and applicable, recording the exact reason if not. A producer failure, expired calibration or missing configuration must still reach an explained pipeline decision. Operators reuse producer evidence without redoing tick validation, history scans or indicator reconstruction; they do not assume evidence is valid merely because a download previously succeeded.

#### C. Regime Discovery: qualify the upward wave

Read only: original signal/session/window facts; available upward DC identity/time/price and Bull wave lineage; completed five-minute EMA20, EMA50 and EMA200 at that DC; captured producer/source receipts. Always record a decision: determine Morning Bull applicability; explain missing/invalid required inputs where needed; otherwise establish the bullish wave from `EMA20 > EMA50 > EMA200` and the upward DC context. Append the regime/wave result with its evidence identity. Never require a producer-certified eligible wave before invoking this operator.

Reuse the pure classification for subsequent triggers sharing exactly the same DC/evidence/policy identity. Each workflow still records its own result envelope and trigger binding. Reuse never permits replacing DC-time EMAs with the latest stack or ignoring a source-integrity failure.

Not needed for this operator's Morning Bull economic decision: VX/options inputs, RSI, ADX, forecast confidence models, six months of raw history or current financial capacity.

#### D. Market Condition: qualify usable market conditions

Read only: original signal time and prepared calendar/session boundaries; captured ES bid/ask (or an equivalently evidenced spread), quote/trade times; ES feed continuity/readiness at the source cut; prepared economic-event schedule/status and authoritative coverage. Consume any current completed indicator-readiness evidence required by the selected market policy without reloading ATR/EMA values.

Own the configured session/market suitability result, spread classification and event-risk classification, with precise reasons for unavailable or unsuitable conditions. Do not repeat the DC EMA classification, historical guard or entry-distance decision. A compact market result may contain the measurements and classifications Selection needs without forwarding raw market histories.

Spread/event restrictions are existing configurable policies; removing them requires a separate strategy-policy decision. A trustworthy feed receipt does not make an old quote fresh. Market Condition must consume trigger-cut observations, not recapture a newer market halfway through the workflow.

#### E. Trade Selection: decide Morning Bull entry

| Minimal read-only input | Why it is needed |
|---|---|
| Morning Bull target, original time/window facts and upstream regime/market decisions | Determine whether Morning Bull can select an entry; if prerequisites failed, record why selection is non-executable |
| DC price, fixed evidence of threshold T used for that wave | Compute the entry crossing without recalculating past geometry from a new ATR |
| Signal price, original ordinal/time and wave identity | Prove a subsequent observation reached the entry level |
| First-extension and prior opportunity-use facts | Establish whether the entry opportunity remains available |
| DC-time ATR ratio | Historical guard input |
| DC-time reversal efficiency | Historical guard input |
| DC-time normalized VWAP distance | Historical guard input |
| DC-time normalized RTH return | Historical guard input |
| Downside at the first 0.15T crossing, including whether that crossing has occurred | Determine whether an otherwise early entry must wait until 0.25T |
| Five prepared historical cutoffs | Apply the exact guard in §3.3 |
| Relative activity, directional efficiency, historical failure severity and their qualification/fallback receipts | Apply the exact pressure rule in §3.4 |
| Pinned enabled strategy/assignment, guard/filter and conflict settings | Select an authorized intent deterministically |

Execution order: consume prerequisite outcomes; apply the joint VWAP/RTH Q80 exclusion; choose the 0.15/0.25 fraction from the Q40 inputs and downside rule; determine whether the later price crossed DC + fraction × T before first extension; apply pressure and opportunity constraints; emit Selected or a precise NoTrade/unavailable result. If the first 0.15 crossing has not occurred, do not invent a downside measurement. Preserve the ordered crossing when it arrives.

The accumulator supplies normalized measurements; Selection does not rescan raw tick paths, recalculate VWAP, download history or recalibrate quantiles. A cached per-wave guard calculation must be invalidated when its required first-crossing fact becomes known; a full Selected/NoTrade verdict is not reusable across changing signal prices, pressure, windows or opportunity state.

#### F. Composition, Risk Management and submission

Order Composition reads the selected long intent, exact contract/tick/multiplier, signal/DC geometry, pricing policy and protection instructions. Risk Management applies pinned funding/loss/quantity policies. The financial owner checks actual current authority and capacity before submission. Available cash, margin or broker readiness must not be an upstream reason for hiding whether the market setup qualifies.

Submission-time quote freshness, signal expiry, revocation and duplicate/capacity protection remain current checks with separate evidence (§8). Passing the first three operators is not a submission receipt. Future fills and monitoring prices are not opening-snapshot fields.

#### G. Every operator records its own disposition

During healthy operation, every distinct received ITI trigger has a Morning Bull snapshot, a Regime Discovery decision, and an explicit result for each later operator. This is the normal execution/reporting contract, not an outage-recovery completion guarantee. Use the execution-status and business-decision vocabulary in §14.1 rather than an ambiguous generic Processed result. An operator evaluates independent portions where possible, records which checks were performed, and identifies any prerequisite that prevents completing its work. There is no silent skipped stage or generic green success in place of a decision. If an operator cannot return while the controller/reporting infrastructure remains available, it attempts to record a truthful failure disposition (§14). If reporting also fails, records may remain incomplete. No recovery controller fabricates or fills five terminal decisions after restart.

A downstream operator without a selected intent records why it cannot compose/authorize; it does not manufacture a trade or perform financial side effects. Continuing the workflow for explanation does not bypass an earlier rejection or reclassify missing data as a valid market NoTrade. The snapshot remains unchanged throughout. This explicit-completion behavior is a proposed change from the current stop-on-terminal pipeline semantics and must be implemented and verified as such.

Each operator result includes trigger/workflow/snapshot ID and hash, target strategy/horizon, operator/evaluator version, decision, reason code and plain-language explanation, actual versus required values (or explicit missing status), dependency result IDs, and processing timestamps. The final strategy outcome summarizes all stage results; a first failing gate must not erase later explanations. Operational execution failures/timeouts must also be visible and attributable to the trigger, not reported as a strategy NoTrade.

## 4. Proposed snapshot contract: EsDailyStrategyDataSnapshot

This is a proposed logical contract, not an implemented type. Morning Bull is the first strategy-specific snapshot; the table inventories potential fields for later extension to the other strategies. Required sections and exact consumer obligations must become schema requirements in a later specification. “Required” describes what an operator needs to complete its decision, never a condition for snapshot creation. “Full” means the declared Morning Bull input shape with available values and explicit absences, not an unbounded database copy or a promise that every value is available.

| Section | Required data | Principal readers |
|---|---|---|
| Identity and provenance | Snapshot ID/schema/content hash; trigger UUID/type; correlation/causation; contract and Daily value date; account/portfolio/fund/environment; source dataset, publisher, instrument, epoch, ordinal/sequence; event-log/checkpoint receipts; builder/calculator versions | All |
| Time cut | Original nanosecond event time, receive time, physical capture time, source knowledge cut, available ordered session revision/watermark, clock domain, per-source observed/calculated/available times, deadline and market-data age policy; explicit absence where unavailable | All |
| Instrument and calendar | Current-contract resolution receipt/effective interval; security definition; tick/multiplier/currency; exchange session and RTH boundaries, holiday/shortened-day classification, entry windows, flatten, timezone/calendar version | All |
| Original trigger facts | Morning Bull: price/size and raw identity; original ITI mode/trend; Bull detector state reference; DC threshold; DC/extension and first-0.15/0.25 crossing facts. No Bear detector input is mandatory; §16.1 is the exact first-strategy contract | Regime, Selection, Composition |
| Morning Bull wave context | Bull clock current/prior wave identity/direction, DC facts and RTH context; preceding downward DC on that same Bull clock; first-0.15/0.25 and first-extension facts; normalized DC features and source receipts. Raw low/variation derivation data may be retained as audit references, not recomputed by operators | Selection; audit |
| Indicator evidence | DC-time five-minute EMA20/50/200 and their qualified cohort receipt; DC ATR/threshold derivation receipt; current five-minute ATR14 only where the pinned Market Condition policy requires it. Trigger-time EMA stack is not a Morning Bull entry requirement. See §16.4 for validation ownership | Regime, Market; Selection consumes normalized features/results |
| Session aggregates | First RTH price; cumulative RTH price-volume and volume; VWAP; DC-time copies; variation/low context and normalized Morning Bull features, with formula versions | Selection |
| Pressure | Bounded one-second history or exact immutable content-addressed segment; window/baseline bounds; volumes/coverage/gaps; preceding close; variation; activity/efficiency; maximum contributing source timestamp and qualification reasons | Selection |
| Prior-session failure history | Exact up-to-five expected eligible dates; roster completeness; same-clock/direction resolved/failed counts; severity; completion receipts and history fence; explicit insufficient-history status | Selection |
| Monthly Morning Bull guard | Forecast month and six-month interval; expected/eligible roster and lineage; five cutoffs and units; sample counts; quantile/calibration algorithm versions; calibration event and content hash | Selection |
| Market observations | Trigger-cut ES bid/ask/sizes, spread, last trade; event/receive times/sequences; ES feed health/generation, gaps and source completeness; session state; economic-event schedule/blackouts and authoritative download/coverage proof | Market, Selection, Composition |
| Captured strategy configuration | Morning Bull definition and captured enabled/disabled/unavailable status; thresholds/windows/guard/filter settings; composition/rounding/order/exits settings; risk/funding/cost assumptions; expiry and freshness policies; available bundle ID/version/hash/effective interval. Future strategy projections add only their declared dependencies | All |
| Catalog/assignment authority | Exact deployment/strategy/variant/product definitions and capability versions; assignment scope/revision; allowed directions/permissions; composition and risk policy content/references; source receipts | Selection, Composition, Risk |
| Financial observation | Observed cash/available funding, exposure/positions, pending-opening/consumption receipts, limits/usage, account eligibility and known grant/owner revision; observed time and financial source revision | Selection context, Risk; submission comparison |
| Captured availability/provenance | Per-field value or explicit absent/not-captured/source-fault status; original producer statuses/reasons and timestamps; recorded/synthetic provenance; rule settings needed to decide fallback applicability. Completeness/freshness/eligibility verdicts belong to operator results, not the builder | All |

### 4.1 Required versus conditional data

Use a common identity/envelope with an explicit Morning Bull payload first. Do not require a combined four-policy snapshot or complete unrelated strategy inputs. Every Morning Bull field can carry an explicit absence/source status when unavailable, including configuration/history references. Operators evaluate their required/optional dependencies and freshness; the builder does not. Pressure fallback is decided only where the pinned policy allows it. Missing mandatory evidence yields an operator DataUnavailable/ConfigurationUnavailable decision, not a fabricated valid No Trade and not suppressed snapshot creation. Future strategy-specific payloads must follow the same unconditional-capture rule.

VX curves, options chains/Greeks/IV and Weekly/Monthly regime datasets are not dependencies for this Daily futures workload. Any proposed additional dataset needs a named consumer and justification. Daily bars are not a prerequisite merely because the horizon is named Daily.

Do not require embedding every historical raw tick in every snapshot. Embed bounded scalar facts and exact immutable object/segment references sufficient to reproduce their derivation. All referenced data must be retained/available for the snapshot's supported lifetime; a path to a mutable file or “latest history” is not a valid reference.

## 5. Snapshot creation and consistency

1. Receive each distinct ES/Daily ITI trigger and establish its trace identity and explicit Morning Bull evaluation target. Do not filter by time, ITI mode/direction, session acceptance, data readiness, financial readiness or configuration availability.
2. Copy the original trigger facts and the available source/session revision **through that trigger**, not an arbitrary later head. Capture before/after crossing facts where present. If exact context cannot be obtained, record it as unavailable with its source reason; still create the snapshot.
3. Copy available immutable configuration, calibration and authority references/values with their original versions. Record missing/unprepared/disabled settings as facts. Do not load/rebuild data synchronously or demand an authorized configuration as a prerequisite for evaluation.
4. Capture the Morning Bull input sections at a declared knowledge cut, preserving each source's own timestamps/revisions and any producer fault/status. Use explicit missing/unknown values rather than invented zero/default data. Independent systems do not become transactional because their reads occurred close together.
5. Deep-freeze/canonicalize the captured object graph, compute its identity/hash, and publish the read-only handle. This is representation/transport work only: no strategy eligibility, time-window, indicator-freshness, completeness or preparation validation. Never retain mutable collection aliases.
6. Dispatch the workflow unconditionally for evaluation. Regime Discovery records its decision first; every later operator records its decision/explanation, including when it cannot execute its normal business function. No accepted session decision or ready-data snapshot-admission gate exists.
7. Bind SnapshotId/hash and trigger ID into every request/result, with whatever configuration identity was actually captured. New triggers create new snapshots. Duplicate delivery of the same trigger resolves to its original evaluation identity rather than creating another trade opportunity.

The session owner can keep advancing while the workflow runs. The workflow does not wait on that owner for “latest” values and does not reread it at subsequent stages. Capture is bounded and uses available preprepared history/configuration, not repeated database preparation. If preparation is incomplete at capture, the resulting missing evidence is evaluated inside the pipeline; it does not delay or prevent the snapshot.

Basic ability to identify, serialize, hash and deliver a message is a technical transport concern, not permission for a hidden business gate. A technical capture/delivery/overload failure is reported best effort when the reporting path is available; an entry may be missed and no durable record is guaranteed during an outage. A failure or absent record is not a strategy NoTrade. Sections 12 and 14 define normal receipt/reporting and no-replay behavior, not recovery completion. Existing event sourcing may restore committed state/projections, but must not execute a stale strategy intent.

### 5.1 Critical trigger-coverage requirement

The current resident owner evaluates raw frames using two detector clocks; Morning Bull can enter at 0.15T/0.25T and Morning Bear at half a fixed 15-point threshold. The existing general Daily ITI publication is not automatically proof that every such crossing is emitted at the correct original observation.

Before implementation, inventory all emitted ITI event kinds and prove non-lossy coverage of both clocks, first crossings, first extension and window boundaries. If the ordinary ITI event contract cannot trigger a required decision, raise a design blocker. Options for review are neutral threshold-crossing facts or a supported decision-observation trigger emitted without any eligibility verdict. Do not silently delay an early entry until a later ITI event or start the full pipeline for every raw trade as an unmeasured fallback.

### 5.2 Time and freshness contract

Distinguish exchange event time, actual receive/availability time and local computation time. A fact's original timestamps remain truthful. A completed bar must be proven complete and available by the snapshot's declared cut; an arbitrary local timestamp comparison must not leave the system indefinitely reusing stale cohorts. An explicit bounded clock-skew/availability policy and exact-cohort selection contract are required. No invented post-close timestamps, future observations or silent “latest” substitutions.

If asynchronously published EMA/ATR is not ready at capture, freeze that absence/status and dispatch the snapshot without waiting for readiness. The owning operator decides whether it can evaluate, using the captured timestamps and evidence. Later delivery does not fill in or replace an already frozen snapshot; it may be present in a later trigger's snapshot. Capture/transport has a finite operational budget, but no indicator-ready assembly wait or retry loop is an eligibility prerequisite. This is not permission to trade an old missed signal later.

## 6. Reading the snapshot through the pipeline

```mermaid
flowchart LR
    S[Received ITI trigger and available facts] --> B[Unconditional Morning Bull snapshot capture]
    B --> I[Immutable Daily snapshot]
    I --> R[Regime Discovery]
    R --> M[Market Condition]
    M --> T[Trade Selection]
    T --> C[Order Composition]
    C --> K[Risk Management]
    K --> F[Financial single actor]
    I -. same input identity .-> M
    I -. same input identity .-> T
    I -. same input identity .-> C
    I -. same input identity .-> K
    L[Current execution authority and quote evidence] --> F
```

| Operator | Reads from original snapshot | Appends/owns | Must not do |
|---|---|---|---|
| Regime Discovery | Required completed EMA stack and original DC/trigger context | Regime/wave eligibility and evidence; readiness failure where applicable | Select an order or use hidden session-owner eligibility |
| Market Condition | Captured ES quote/trade/feed/session/event context and required indicator evidence | Classified market conditions, source readiness and explicit assessment limitations | Recapture latest market/ATR/calendar inputs during this workflow; apply hidden sub-strategy entry rules |
| Trade Selection | Upstream decisions, Morning Bull definition/status, wave/crossing facts, guard/pressure/history, windows and assignment facts | Record a Morning Bull selection, explained NoTrade, unavailable or upstream-non-executable decision; proposed opportunity claim only after qualification. Cross-strategy conflict resolution is a later extension | Require a prior Accepted session decision or enabled/complete configuration before invoking the operator; silently reinterpret unavailable inputs as a market No Trade |
| Order Composition | Selected intent plus exact contract/specification, strategy protection geometry, trigger-cut reference quote and composition policy | Validated one-leg trade/order candidate, prices/rounding/protection and selected policy references | Switch contract/configuration, reselect a strategy, or silently replace signal geometry with latest market data |
| Risk Management | Composed candidate, pinned risk/funding policy and captured financial observation | Sizing/risk assessment and authorization request, exact loss/funding requirements | Treat the captured cash/grant revision as a permanent right to spend |
| Financial single actor | Snapshot identity, composed/risk-approved intent and original handoff evidence | Atomic current financial admission, opportunity reservation/consumption, order submission and durable receipts | Rewrite the original strategy snapshot or silently select another strategy |

Proposed access contract: a workflow carries SnapshotId + content hash and an immutable in-process value/read handle. Each stage receives a typed read-only projection of the **same** snapshot plus the preceding result chain. Resolve immutable segments once per workflow/cache identity; no stage-specific “get latest session” API. A remote consumer or audit/projection reader resolves the exact hash and reports absence/incompatibility. A restarted strategy does not resume old workflows from that reference; audit/state rehydration is separate from live decision execution.

Each result records SnapshotId/hash, workflow/trigger ID, operator and evaluator version, input-result hashes, evaluated time, outcome, named check values/limits and reason codes. The original snapshot never gains mutable Regime/Market/Selected/Submitted properties; a workflow record references the growing immutable result chain.

Regime Discovery and Market Condition own their respective eligibility decisions; Trade Selection consumes those results and applies entry/guard/pressure rules. An unavailable or unsuitable prerequisite prevents an executable trade but does not prevent later operators from recording an explicit non-executable disposition (§3.6G). Successful Selection means **selected intent**, successful Composition means **valid composed candidate**, successful Risk means **risk decision**, and only a submission receipt means **submitted**.

## 7. Configuration: reduce operator parameter datasets, retain policy identity

**Proposal:** one versioned `EsDailyStrategyDefinitionBundle` with a Morning Bull projection captured into its trigger snapshot first. It contains the available common instrument/session settings, Morning Bull definition, guard/filter applicability, market-readiness policy, catalog/selection rules, composition policy and risk-policy references/content. Configuration preparation resolves/validates publications once per applicable revision, not independently inside every operator for every trigger. Capture does not require that preparation to succeed: unavailable/invalid configuration status is frozen and explained by the owning operator. Extend the bundle/projections to the other sub-strategies after Morning Bull review; do not require their inputs for this first design.

| Existing parameter role | Proposed treatment |
|---|---|
| Separate Regime Discovery metadata/profile for this ES/Daily route | Consolidate the required deterministic EMA policy and evaluator identity into the bundle; avoid an unrelated generic composite-profile dependency |
| Market Condition profile | Carry its source requirements, freshness, spread/calendar/event policy in the bundle/snapshot; no later operator lookup |
| Trade Selection activation/catalog policy | Resolve exact authorized universe, definitions and strategy rules into the same bundle/snapshot; retain deployment/assignment receipts |
| Guard and failure-filter datasets | Reference immutable calibrated data and settings from the bundle; reuse large historical content by hash |
| Composition and risk settings | Include the effective rules and authority references; do not eliminate executable pricing, funding, loss limits or financial policy publication |
| Financial grant, revocation, usage and broker state | Remain owned live execution controls; snapshot contains observations/references, not transferable current authority |

A snapshot is the **captured input package**, including explicit unresolved/unavailable fields, not a substitute for defining strategy rules. Deleting all parameter data would either hardcode rules in operators or lose the version/effectivity needed to reproduce results. Existing publication datasets may remain as authoring/storage formats initially; the first goal is to eliminate repeated runtime resolution and conflicting per-stage configuration, not prematurely delete their storage.

Parameter consolidation must preserve existing scope, publication validation, assignment pinning, hashes, authority and audit semantics. Changes to current strategy values or applicability are separately approved. A configuration change creates a new bundle/snapshot identity; it cannot alter an active workflow's input content.

## 8. Boundary with portfolio risk management and financial resilience

**Revision 1.5:** Section30 and the bridge addendum specify the minimum source/protection adapter and existing financial durability boundaries needed for integration. Broader portfolio risk-manager/outage architecture remains separately designed; that deferral does not permit per-tick source SQL or unprotected exposure.

The strategy owns best-effort realtime evaluation and a snapshot-bound selected/composed/risk-assessed intent through the current five pipeline operators. Captured cash/positions/permissions are observations, not a guarantee of current authority. This draft does not add or weaken existing financial checks or alter running position monitoring.

The separate **portfolio risk-manager design** must define the concrete financial acceptance/handoff boundary, durable submission identity, acknowledgments, duplicates, unknown broker outcomes, current funding/exposure/quote authority, and failure recovery. It must also define who owns open-position protection, exit-condition detection and delivery, shutdown/outage behavior, and recovery of financial exposure. The user's requirement is that missed entry opportunities are acceptable but exit conditions for actual exposure must not be lost. This document records that requirement; it does not claim an exit guarantee or provide its implementation.

The Risk Management pipeline operator remains stage five and records its normal assessment or inability to assess. That does not establish the yet-to-be-designed portfolio risk manager's operational resilience or transfer exit ownership in current code. A selected/composed/risk-approved strategy event is not proof of an actual broker handoff.

Keep strategy audit evidence in the existing event source and PostgreSQL projection when persistence succeeds. No durable market-intent execution queue, pre-commit snapshot recovery store, recovery-driven stage completion, old-signal retries or realtime strategy replay is introduced. Missed signals/entries and interrupted evaluations remain missed. Existing financial recovery behavior stays in place and must not be replaced by replaying strategy events.

Offline application backtesting is distinct from operational replay: an explicitly started isolated backtest may evaluate historical inputs. PostgreSQL/event projection rebuild may reread committed events solely to reconstruct read state. Neither authorizes missed live entries or strategy-business resumption.

## 9. Simplification and compatibility changes required

1. Inventory every current check with owner, required input, outcome and failure code. Separate duplicate business evaluation from source/authority verification; justify each retained economic gate.
2. Refactor session accumulation to produce facts without Accepted/Rejected/CapacityDecisionId entry arbitration. Preserve detector/source ordering and measured context; do not remove state needed to reproduce first crossings.
3. Introduce the full immutable snapshot and dependency/completeness schema, read-only projections, content identity and finite retention/size bounds. Resolve historical/configuration content once.
4. Change workflow dispatch, opening preparation and source verifier: they currently require an accepted session decision. Replace that prerequisite with unconditional dispatch of the immutable Morning Bull facts snapshot for each distinct received ITI trigger. Missing/invalid configuration and source evidence are evaluated by the owning operator, not a snapshot-admission gate. Ensure financial account gating does not hide the strategy's evaluation outcome upstream.
5. Remove stage-time recapture of strategy inputs, notably Market Condition's latest reads. Keep separately identified execution-time evidence.
6. Move Morning Bull/Bear/afternoon entry rules, guard choice and pressure applicability to a single Trade Selection evaluator over the snapshot. Preserve or explicitly approve changes to Morning Bear's filter override and one-shot consumption rules.
7. Make the first three operators' outcomes and all downstream handoffs carry the same input identity. Remove duplicate economic recomputation from handoff validation; retain identity/hash/authority protection.
8. Carry snapshot identity through the existing financial integration without adding new resilience guarantees here. Defer durable broker handoff, financial authority/claim recovery and exit protection to the portfolio risk-manager design. Preserve the current financial/monitoring implementation during this documentation work.
9. Use the same builder, bundle resolution, operators and evaluator in Development and application backtesting. Harness-owned source/time adapters supply the data; no case-name eligibility or outcome injection.
10. Update UI explanations to distinguish NoTrade, unavailable input/configuration, composed, risk approved, submission accepted and filled. Include the snapshot identity/time and exact failing gate without presenting analysis-only completion as a submitted trade.

These are design requirements, not an implementation plan or permission to modify the current development application.

## 10. Acceptance requirements for a later specification

- Inventory and prove trigger coverage for all four strategies, including early entry crossings before extension.
- For Morning Bull healthy-path qualification, reconcile received distinct ES/Daily ITI triggers to immutable snapshots and five recorded decisions/explanations. In fault scenarios, disclose incomplete/missing evaluations where observable without requiring recovery completion or a guaranteed record. Duplicate delivery must not create extra trade opportunities; business filtering at capture remains forbidden.
- Demonstrate snapshots and pipeline outcomes for signals at 09:29:59, 09:30, immediately before 11:00, at 11:00 and after the cutoff; bearish/no-DC signals; missing EMA/ATR/quote/guard/calendar/configuration; stale/future producer facts; disabled strategy settings and unavailable account authority. No fabricated values or financial effects may result from an unqualified evaluation.
- Verify each operator result retains trigger/snapshot identity, decision, exact reason, relevant actual/required/missing values and upstream dependency links. Missing guard data must still allow Regime Discovery and Market Condition to record their own decisions before Selection explains the guard limitation; an out-of-window or missing-EMA result must still yield explicit downstream dispositions. No producer-ready certification or populated prerequisite value is required to construct the snapshot.
- Produce exact schema fixtures for all sections and per-strategy conditional dependencies; hash/serialize/reload round trips reproduce evidence.
- Freeze one snapshot, advance the live session/market/configuration repeatedly, and verify every pipeline stage's original inputs remain identical.
- Verify each operator records its disposition for an inapplicable, unavailable or rejected trigger without creating downstream trade/financial effects; verify reusable validation/classification is not repeated unnecessarily and invalidates on the exact source/configuration revision changes.
- In explicitly isolated offline/backtesting qualification, evaluate the same original snapshot/result chain with the same evaluator versions and compare classifications/selection/composition. This is a deterministic test, not operational strategy replay or permission to resume old live workflows.
- Reproduce the December 18 clock-skew/stale-common-cohort failure without fabricated timestamps; include delayed/asynchronous EMA/ATR and future-frame cases.
- Verify Morning Bull guard quantiles/first-0.15 crossing, pressure boundaries/fallbacks and normal one-shot/no-late-entry behavior first. Other strategies are future expansion. Financial recovery/exit-resilience qualification belongs to the portfolio risk-manager design; this strategy work must preserve existing financial behavior.
- Qualify Morning Bull profit/loss happy lifecycles through the existing single actor and open/close accounting on an accepted candidate, with prepared-history reuse. Expand to the other strategies after their designs are reviewed. These are healthy-path backtesting proofs, not financial outage/exit-resilience guarantees.
- Preserve the existing account/grant/quote admission behavior when connecting the snapshot-bound intent to the current execution path. The new resilient handoff protocol and its failure tests are deferred to the portfolio risk-manager design.
- Verify bounded capture/serialization/operator costs, no per-trigger history rebuild and no repeated database scan for unchanged configuration. Set numerical latency/size/retention budgets before implementation acceptance.
- Preserve original frozen DR1; this redesign changes shared strategy contracts/behavior ownership and therefore requires an explicitly qualified new reference, not relabelled DR1 evidence.

## 11. Remaining policy reviews and implementation qualification

| ID | Decision needed | Draft recommendation / unresolved point |
|---|---|---|
| D01 | Trigger implementation qualification | Concrete completion-event mapping and crossing precedence fixed in §16.3; verify actual publication coverage and ordered Bull context. No invented intermediate observations or strategy replay |
| D02 | Policy consolidation | One logical configuration bundle with an explicit Morning Bull projection first; capture missing references as facts, preserve publication/authority, extend to other strategies after review |
| D03 | Which economic checks to remove | Keep current strategy semantics as the comparison baseline; review each rule explicitly rather than making data-readiness defects disappear through looser filters |
| D04 | Morning Bear pressure applicability | Resolved in §18: preserve signal ATR >= 10 eligibility; no failure-pressure veto or incidental historical-pressure input dependency |
| D05 | Time/budget qualification | Freshness ownership, reference times and required policy values fixed in §16.4. Qualify latency/capture behavior under §14.2; no readiness wait, replay or recovery-completion budget |
| D06 | Live arbitration and financial boundary | Applicability-aware same-observation arbitration and its evidence are fixed in §23.1–23.2; resilient financial admission/recovery remains deferred |
| D07 | Pricing/protection and quantity semantics | §19 pins raw midpoint plus first qualifying ES tick for short exit; §18 preserves one-contract $2,000 cash drawdown. Multi-contract drawdown scaling and resilient exits remain separate future design |
| D08 | Storage/performance qualification | Persist all per-signal evidence under §12–13; qualify physical size/index/storage budgets and retention before rollout. No automatic audit purge and no durable stale-signal execution queue |
| D09 | UI/route qualification | Each target has one trigger/evaluation identity; legacy analysis display references it without duplicate evaluation. Verify the selection-group projection (§23.2), preparation statuses (§23.4) and truthful per-target outcomes |
| D10 | Configuration versus live financial authority | Inventory exact current per-strategy risk settings and versions; pin strategy configuration but recheck current authority at submission |

## 12. Revision 0.5: realtime triggers and snapshot-bearing decision events

### 12.1 Realtime trigger boundary and identity

The evaluation targets are MorningBull, MorningBear, AfternoonBullFade and AfternoonBearExtension, all Daily, for each technical evaluation scope and environment/run namespace. The healthy live receiver attempts snapshot capture/evaluation for each distinct received normalized ES/Daily ITI publication: DC, trending, extreme change, extension, bullish, bearish and out-of-window signals. Business eligibility, missing data/configuration or account readiness do not filter creation. A live process/storage/transport failure may miss a signal or entry, which is acceptable; no generation-to-capture atomicity guarantee is imposed.

Use a stable technical EvaluationScopeId installed with the reporting pipeline, independent of current business assignment readiness. Capture account/portfolio/fund metadata as available facts; missing business metadata does not prevent identifying the evaluation. The key is `(environment-or-run namespace, EvaluationScopeId, original trigger UUID, StrategyCode, Daily)`. Four strategy codes produce distinct evaluation/snapshot identities; transport duplication does not. Derive EvaluationId/SnapshotId from it; process restart or later configuration must not create a new evaluation for a duplicate trigger. Keep original publication kind, source ordinal/epoch and available payload hash as evidence.

Unify the current analysis bridge and resident accepted-candidate route into one normal evaluation per publication and target, not duplicate executable routes. Prove that the selected event kinds cover the intended early 0.15T/0.25T crossings. Any additional neutral crossing publication is a separately qualified source-contract change, not an upstream eligibility verdict.

Duplicates noticed in the live path or existing committed records do not start another workflow. A replayed/catch-up event from event-source recovery is not a fresh realtime entry trigger and must not resume business evaluation. The projection reader may reconstruct existing records. New genuine realtime signals after restart are evaluated normally, with missing context explicitly represented. No controller scans historical signals to create missed strategy snapshots or orders. Malformed delivery and overload are diagnosed best effort; reporting failure does not create an unbounded persistence obligation.

### 12.2 Snapshot-bearing decision events through existing event sourcing

Proposed authoritative event family:

| Event | Persisted content when the normal append succeeds | Meaning |
|---|---|---|
| `EsDailyStrategySignalDecisionRecorded` | Evaluation/trigger identity; complete immutable target-specific snapshot; StrategyCode; schema/hash and original times; five-operator roster; EvaluationRequested control disposition/explanation | Captured inputs for evaluation, not strategy approval |
| `EsDailyStrategyPipelineDecisionRecorded` | Evaluation/trigger/operator identity; the same immutable snapshot value/hash; actual prerequisite result IDs; execution status, business decision, checks and explanation; recording identity/times | An actual operator result or truthful best-effort failure disposition |
| `EsDailyStrategyEvaluationFinalized` | Snapshot/evaluation identity; all five recorded decision references; aggregate explanation; known handoff references if any | Normally completed five-stage strategy evaluation, not proof of submission |
| `EsDailyStrategyEvaluationIncidentRecorded` | Available identity, fault/attempt category, original payload/hash reference and diagnostic explanation | Best-effort operational incident, not an executable retry request |

Embed the same immutable target-specific snapshot and StrategyCode in that evaluation’s initial and operator decision events. The EsDailyStrategy* event names supersede the earlier draft MorningBull* names; no implemented event/serialization migration occurs in this document. Embed compact measurements/configuration and retained immutable source references rather than six months of raw history. Preserve canonical hash/encoding semantics; do not reconstruct the original data from latest caches. Qualify payload/write cost before rollout.

Use the application's **existing event-source append and event delivery conventions**. This design does not require an additional atomic generation/snapshot/outbox transaction, durable pre-commit snapshot journal, source acknowledgment protocol or persistence-before-live-evaluation gate. Each target snapshot is carried through its workflow in memory and persisted with decisions through normal event sourcing. A committed snapshot/result must remain immutable and projectable; an uncommitted snapshot may be lost on failure. Do not recapture newer data to manufacture a supposedly original event.

Missing business fields/source faults are captured explicitly without eligibility validation. If capture, append, dispatch or reporting fails, abandon/expire the affected live entry evaluation as appropriate and diagnose the failure when possible. Do not retry old ITI signals, hold an executable durable backlog or wait for storage/readiness to recover to place the missed entry. No stronger durability promise is created by calling the existing event source.

Within available live state and committed evidence, duplicates reuse/recognize the same evaluation identity. Conflicting duplicate payloads must not overwrite the first committed snapshot; report the conflict best effort. Normal infrastructure append/projection idempotency remains, but repeated event delivery or rebuilding a read model must not re-invoke strategy evaluation or broker commands.

Reporting wrappers remain independent of ready business configuration: unavailable configuration is an operator decision when normal processing can run. No runtime recovery mechanism is required to manufacture absent operator records after failure. Broker submission durability, duplicate financial effects, acceptance/timeout races and unknown financial outcomes are explicitly reserved for the portfolio risk-manager design (§8).

### 12.3 Exact immutable observation boundary and missing-value contract

Capture an immutable source-state view **through the signal-generating observation ordinal** before later observations can replace its head. Carry that revision/handle with publication; the delayed handler must not sample whatever is latest. Capture referenced producer views at the declared knowledge cut, recording their independent revision and availability times. If the exact historical view is unavailable, record `NotAvailableAtCapture`/`SourceFault`; never substitute a later view or reconstruct a supposedly original snapshot from current caches.

Routing/window policy uses `OriginalItiSignalCreatedAtUtc`, whose producer semantics are fixed as the original market-event time that caused this publication, not handler/projector creation time. Preserve the exact exchange nanoseconds, original persisted CreatedOn, actual local generation/receive/capture times and source clock domain separately. A neutral crossing publication inherits the crossing observation's event time. If original metadata conflicts or the routing time cannot be established, retain both facts and let Regime Discovery report `InputUnavailable` with the timestamp conflict. No guessed timestamp, local-time conversion or strategy filter occurs in capture. Submission additionally checks actual physical expiry.

The common immutable envelope requires only generated technical identity/schema and an explicit supported target strategy. Each business field/section uses a value-plus-captured-status representation: `Present`, `NotObserved`, `NotAvailableAtCapture`, `NotCaptured`, or `SourceFault`, with producer/source reference and a reason where provided. An actual zero is a value, not a missing-value sentinel. Producer-declared invalid/stale flags are preserved as evidence; capture neither certifies nor rejects them. Configuration, calendar, assignment and financial sections obey the same representation.

Nonfinite numeric/error payloads must be representable as diagnostic data without breaking serialization; use explicit typed status/raw diagnostic representation rather than manufacturing a numeric default. Use exact decimal/tick representations for money/prices and preserve nanosecond integers. Read-model timestamp precision must not erase the canonical time evidence. Compute content identity over the versioned canonical event/snapshot encoding, never over PostgreSQL's reformatted JSON serialization.

## 13. Explicit PostgreSQL read models of committed strategy events

### 13.1 Per-ITI strategy-state table

Proposed table: **`trade.es_daily_strategy_signal_state`**. This is a new explicit read model for strategy state at each ITI trigger, not a replacement for event-source truth or a financial command queue. One row per canonical per-target evaluation. A Selected result yields one strategy parent with its immutable snapshot and only the decisions actually processed. None yields no strategy parent/detail row. A routing Error yields one distinguishable routing-error grid/projection record with its source context and no fabricated operator decisions; §33 governs.

| Columns / group | Design contract |
|---|---|
| `evaluation_id` | Primary key; deterministic identity from §12.1 |
| `environment_namespace`, `evaluation_scope_key`, `trigger_id`, `strategy_code`, `horizon` | Unique canonical evaluation key; namespace isolates Development and each backtest run; StrategyCode is one of the four declared targets and horizon is Daily |
| `snapshot_id`, `snapshot_schema_version`, `snapshot_sha256`, **`snapshot_data jsonb`** | Full captured immutable target-specific input data, including missing/source-fault statuses; never updated from a later stage or refreshed source |
| `original_signal_payload_sha256`, `publication_kind`, `contract_id`, `value_date`, `source_epoch`, `source_ordinal`, `session_revision` | Source linkage; absent business metadata remains nullable/explicitly missing, not an insert failure |
| `signal_created_at_utc`, `signal_event_ns`, `received_at_utc`, `captured_at_utc`, `knowledge_cut`, `clock_domain` | Original time and precision evidence; routing time nullable when conflicted/unavailable |
| `snapshot_origin_event_id`, nullable `initial_decision_event_id`, `source_stream_id`, `source_stream_revision`, `last_projected_event_id` | First committed snapshot-bearing event and available initial-event link; exact source ownership/projection position. An operator event can establish the parent if initial persistence failed |
| `regime_status`, `market_status`, `selection_status`, `composition_status`, `risk_status` | Five separately named operational status columns, initially Pending; backed by canonical decision rows |
| `regime_decision_id`, `market_decision_id`, `selection_decision_id`, `composition_decision_id`, `risk_decision_id`, `terminal_operator_count` | Decision references and count 0–5; an initially Pending slot is not a completed decision |
| `evaluation_status`, `final_outcome`, `final_reason_code`, `final_explanation`, `finalized_event_id`, `finalized_at_utc` | Running/Complete/CompleteWithOperationalFailure where supported by persisted events; incomplete rows are not forced to finalize after failure |
| `applicability`, `strategy_state`, `input_readiness`, `operational_recording_state` | Separate projected dimensions from §16.2, derived only from committed decisions/finalization. Waiting/NotApplicable is not replaced by irrelevant missing data; a query-time incomplete/stale diagnostic is labelled separately |
| `financial_intent_id`, `submission_receipt_id`, `broker_order_id` | Nullable links to actual downstream evidence; a non-null selection is not inferred as submission |
| `projection_updated_at_utc` | Projection time, explicitly distinct from signal and strategy decision times |

Indexes: unique canonical key; `(environment_namespace, evaluation_scope_key, strategy_code, signal_created_at_utc, evaluation_id)` for chronological UI/query; `(environment_namespace, contract_id, value_date, source_ordinal)` for signal tracing; and a partial index for evaluations whose five terminal decisions/finalization are incomplete. Start without a blanket JSONB GIN index; add only for demonstrated query needs. Never impose SQL constraints that require valid prices, complete indicators, enabled strategy or a ready calendar to insert a snapshot.

### 13.2 Operator-decision detail table

Proposed table: **`trade.es_daily_strategy_operator_decision`**. One immutable canonical terminal row for each of the five operators in a target evaluation, primary/unique key `(evaluation_id, operator_ordinal)`, with unique `decision_id` and `source_decision_event_id`. Operator ordinals are fixed: 1 RegimeDiscovery, 2 MarketCondition, 3 TradeSelection, 4 OrderComposition, 5 RiskManagement.

Columns include evaluation/trigger/snapshot IDs/hash; operator name/ordinal; operator/evaluator version; attempt/decision IDs; execution status; business decision; reason code; explanation; `checks jsonb` (field/value/required/status/reason, including missing and not-performed); `upstream_decision_ids jsonb`; started/finished/event times; source event/stream revision; `recorded_by` Actor/Controller and recording identity; timeout/exception category where applicable. Evidence required for explanation must not require dereferencing a current mutable cache. Attempts/incidents remain append-only source events; if a separate attempt read model is added, it cannot masquerade as additional canonical operator decisions.

Normal reads join this table to the immutable `snapshot_data` in the parent. Each source operator decision event independently contains the full snapshot (§12.2); do not duplicate a mutable JSON snapshot column five times in the detail projection. The parent becomes queryable from the first committed snapshot-bearing initial or operator event. If initial persistence failed but an operator event later committed, use that event’s embedded original snapshot without fabricating an initial event. If nothing committed, no row is guaranteed. Pending/Running is shown only to the extent supported by recorded control/attempt events; an operator running timestamp must not be invented from projection time.

### 13.3 Projection integrity and rebuild

Project from persisted source events, not UI state or direct operator writes. For each ordered committed source event, create the parent from its embedded snapshot if necessary, then atomically update the applicable detail row, parent stage reference/status/count and projection checkpoint. This projection transaction is ordinary read-model integrity, not a strategy durability/acknowledgment gate. Projection re-delivery is idempotent by source event identity. Enforce committed source stream revision; fill projection-delivery gaps only from existing committed events rather than applying late events over newer state. Do not create absent strategy events to fill an initial-event or operator-decision gap. Validate matching snapshot identity/hash as a technical projection-integrity requirement; a mismatch raises an incident and never overwrites captured business data. Such projection failure cannot revoke or conceal the authoritative persisted snapshot/decision.

Only progress/result/link columns change in the parent projection. `snapshot_data`, snapshot identity/hash and original trigger facts are immutable. Rebuild into an isolated replacement projection from source events and compare identities, canonical hashes, five-stage details and aggregates before cutover. Projection replay must never call the workflow evaluator, broker or financial command API. Queries expose projection lag/incomplete counts rather than claiming missing rows are NoTrade.

### 13.4 Retention and financial linkage

Persist all snapshots and decisions, including out-of-window, NoTrade and technical failures. Do not purge this evidence merely because there was no order. The initial rollout has no automatic purge of the new event/read-model evidence. A later explicit retention/archival policy must preserve per-trigger identity, all five decisions, original snapshot content/manifests and financial audit requirements, with demonstrated query/rebuild availability. Any immutable referenced context needed to reproduce a retained decision must survive for the same supported lifetime.

Storage quotas and overload are monitored operational concerns; reaching a limit raises a publication/evaluation incident and never silently deletes unfinished rows or turns old signals into future executable work. This durable strategy-state history is an audit/read model, not the removed durable market-intent execution queue.

## 14. Best-effort five-operator decisions and realtime ordering

### 14.1 Reporting contract and result vocabulary

Separate execution status from the business decision. Nonterminal control status is Pending/Running. Canonical terminal execution status is `Evaluated`, `Failed`, `TimedOut`, `NotExecuted`, or `Interrupted`. Business decision is `Eligible`, `NotEligible`, `NotApplicable`, `InputUnavailable`, `ConfigurationUnavailable`, `Selected`, `Composed`, `RiskApproved`, `BlockedByUpstream`, or `NoDecision` for an operational failure. Use only stage-appropriate combinations. An explained economic rejection may aggregate to NoTrade; missing input/configuration or a failed operator may not.

Every operator receives the same original snapshot plus prior decision envelopes, even when an earlier stage rejected the setup. It evaluates its independent portion where possible, records all performed checks, and marks dependent checks NotPerformed with the exact upstream decision/reason. Composition without a selected intent and Risk without a composed candidate record BlockedByUpstream; they do not construct placeholder orders, request reservations or call the broker. A disabled/missing strategy definition must produce a ConfigurationUnavailable/NotApplicable decision when the live pipeline is operational; it is not a snapshot-creation gate.

Minimal operator wrappers and controller reporting must be runnable without business parameter datasets or market/account readiness. The source configuration/actor registration work must remove initialization gates that would prevent these reporting invocations. Typed missing fields are inspected only by their owning operator; no mandatory-business-value constructors or serializers may reject the snapshot first.

Each terminal record contains the fields specified in §13.2, including a plain-language explanation, actual/required/missing inputs and source result linkage. `Evaluated + Eligible` means only that stage's conditions passed. Selected/Composed/RiskApproved remain distinct from Submitted/Filled financial receipts. Use §16.2 path-dependent aggregation instead of the former blanket precedence: unneeded inputs cannot turn an out-of-window or waiting state into an input error. Keep operational recording state and financial side-effect evidence as separate dimensions; actual financial side-effect state is reported separately and cannot be hidden by that precedence. If persisted evidence shows a trade was submitted before a later recording fault, display both facts and do not attempt the entry again. The actual financial acceptance/recovery protocol is deferred to the portfolio risk-manager design; this workflow cannot infer financial absence from missing strategy records.

### 14.2 Best-effort live reporting; no recovery completion

During healthy operation, the normal controller invokes all five operators in order, including reporting paths for unsuitable/missing prerequisites. Each returns its own decision and explanation using the original snapshot. Record a final outcome only when all five terminal records exist. No downstream side effect is authorized by visiting its reporting stage.

If an operator throws, cannot start, times out or is cancelled while the controller and event source remain available, the controller may record a truthful Failed/TimedOut/NotExecuted disposition and attempt later reporting-only stages. Distinguish `recorded_by=Controller` from an actor-evaluated result. If the controller, storage or process fails, some records may remain Pending/Running/incomplete or be absent entirely. Do not synthesize five successful or completed business decisions, and do not run a restart watchdog to fill the missing stages.

On restart, existing event sourcing may rehydrate committed state and read-model projections. It must not dispatch unfinished strategy stages, reconstruct a lost pre-commit snapshot, reevaluate an old ITI signal or resubmit an intent. A query may label an old incomplete record as observed-incomplete/stale using an explicitly identified query-time diagnostic; this is not a persisted operator decision, invented failure event or business evaluation. New genuine realtime triggers are processed best effort with current captured facts.

Ordinary in-process cancellation and finite resources still apply. Do not let queued old signals become late entries: expired live work is abandoned, with a diagnostic when possible. Numerical capture/operator budgets must be measured during later qualification; the unmeasured 100 ms stage/capture limits and 5-second recovery-finalization target in revision 0.4 are withdrawn as design requirements. There is no strategy recovery-completion SLA. Financial acceptance and exit deadlines belong to the separate portfolio risk-manager design.

Canonical persisted terminal results remain immutable/idempotent. Diagnose late/conflicting results best effort rather than overwriting a committed result. This is normal recording integrity, not a new distributed recovery/ownership protocol for strategy execution.

### 14.3 Realtime strategy ordering and opportunity facts

Update observed wave/crossing facts in original source order and capture each live signal's immutable view without waiting for an earlier financial action. Keep one normal Morning Bull evaluation route and avoid duplicate live dispatch. The strategy can use existing live/session facts and committed result references to recognize a consumed opportunity, but does not create a durable queue to serialize and recover every missed evaluation.

Trade Selection owns the Morning Bull guard and entry-consumption decision. Preserve the current one-shot wave/crossing behavior in normal operation; a later signal is not permission to retroactively enter a rejected/expired crossing. Record consumption evidence with the decision through ordinary event sourcing when available. Objective prior crossing facts come from the snapshot; any additional predecessor-result input must be immutable and included with its decision evidence. No mutable latest value may silently alter the original snapshot.

Failure can interrupt nonfinancial strategy state/reporting, and this best-effort design does not guarantee recovery of a missed entry. Existing financial authority must still prevent unsafe submission under its current contract. The new authoritative submission identity, atomic capacity claim, reservation release, broker timeout/acceptance races, duplicate effects and financial reconciliation protocol are deferred to the portfolio risk-manager design. Normal same-observation arbitration is defined in §21.2/§23.1; durable financial arbitration remains deferred. No new resilience behavior is implemented or promised here.

## 15. Best-effort scope and evidence requirements retained from revision 0.5

The previous review's stronger strategy recovery requirements are superseded by the user's best-effort realtime boundary:

| Earlier concern | Revision 0.5 disposition |
|---|---|
| Pre-commit snapshot loss | Accepted operational failure for the strategy. Use existing event sourcing; do not add a pre-commit snapshot journal or require durable reconstruction |
| Atomic generated-signal/snapshot/outbox | Removed as a strategy requirement. A missed entry is acceptable; no extra acknowledgment/transaction protocol is introduced |
| Five-stage recovery completion | Removed. Normal healthy runs record five decisions; interrupted runs may remain incomplete without replay or fabricated completion |
| Missing business configuration/data | Still capture absence without an eligibility gate; reporting operators explain it while the system is operational |
| Original snapshot identity/times | Retained for actual captures and persisted events. Never replace them with later observations |
| Broker handoff and actual exposure | Financial resilience boundary deferred to the portfolio risk-manager design; preserve existing behavior meanwhile |
| Exit conditions/protection | Must not be silently lost for an actual position; concrete ownership/protection/recovery design is explicitly pending in portfolio risk management |

For healthy, bounded realtime runs, verify each received distinct trigger is attempted without eligibility filtering, its snapshot is immutable, and all five operators record truthful decisions/explanations. Verify the normal persisted event contains the snapshot and projects into the parent/detail PostgreSQL tables. Duplicate delivery does not create an additional entry opportunity.

For failure cases, verify best-effort diagnostics when available, no false NoTrade/success claim, no fabricated missing stage results, no unbounded executable backlog, and **no strategy replay or late entry after restart**. Missing snapshots/records during an outage are possible; this is disclosed rather than hidden behind a completeness guarantee. Account for observed gaps where evidence exists without claiming an exact census of events never persisted or received.

Read-model reconciliation uses the committed event-source cut: parent rows correspond to distinct evaluation identities having at least one committed snapshot-bearing initial/operator event; detail rows correspond to committed canonical operator decisions. A missing initial event remains explicitly identifiable, even when an operator event supplied the original snapshot. Finalized healthy evaluations have exactly five canonical terminal decisions. Incomplete evaluations may have zero through five recorded decisions and no finalization. Projection lag is reported separately from strategy incompleteness. Rebuilding projections must produce the same committed audit state without invoking strategy operators or broker APIs.

Distinguish operational state rehydration and projection replay from business execution. Replaying committed events for audit/state reconstruction is allowed; replaying old ITI signals or unfinished workflow stages for trading is not. Explicit isolated application backtests remain supported and are not operational recovery.

Morning Bull acceptance covers its normal applicability/guard/pressure/entry behavior, immutable snapshots, all five reporting stages, ordinary event-source persistence, PostgreSQL query/rebuild, and healthy-path full-lifecycle backtesting against existing financial execution. Financial handoff/exposure/exit failure-recovery guarantees are not acceptance claims of this strategy document; they require a separate concrete portfolio risk-manager design and qualification.

These are design decisions, not verified implementation behavior. No application code, schema migration, database table, financial state or service has been changed and no tests have been run under this revision. The later specification must preserve this best-effort/no-strategy-replay boundary.

## 16. Revision 0.6: Morning Bull template decisions

This section resolves the five review gaps before extending the outline to Morning Bear or either afternoon strategy. It specifies proposed behavior; it does not claim the current implementation already follows this ownership or reporting contract. It adds no strategy replay, durable execution queue, recovery-completion requirement, broker recovery mechanism or guaranteed-exit design.

### 16.1 Gap 1 — exact minimal Morning Bull input contract

The snapshot has `TargetStrategy=MorningBull`, `Horizon=Daily`. Every business field is a captured value/status; none is required to be populated for snapshot creation. The table defines **inputs needed to complete the indicated decision path**, not constructors, capture-time validators or per-trigger database lookups. Scalar measurements are supplied by the accumulator/preparation services with versioned evidence; pipeline operators do not recalculate them from raw history.

| Input block and explicit values | Required on which path / consumer | Units and evidence |
|---|---|---|
| `EvaluationScopeId`, `TriggerId`, original publication ID/kind, `SnapshotId`, schema/hash, `TargetStrategy`, `Horizon` | Technical trace identity for every capture/result | Technical IDs; derive available identity even when business sections are absent |
| `OriginalItiSignalCreatedAtUtc`, `SignalEventNs`, `ReceivedAtUtc`, `CapturedAtUtc`, source epoch/ordinal, session revision/knowledge cut | All operators' trigger binding; applicability first in Regime Discovery | UTC plus original integer nanoseconds; retain original CreatedOn separately under §12.3 |
| `ContractId`, `ValueDate`, `CalendarVersion`, trading-day/session status, `RthOpenUtc`, Morning Bull entry start/end, `FlattenUtc` | Regime time/session applicability; Composition needs exact contract | Original session/calendar receipt; normal Morning Bull window [09:30,11:00) ET |
| `MorningBullEnabled`, bundle/policy ID/version/hash and effective interval; relevant per-operator policy sections or explicit unavailable status | Owning operator only when its rule is needed | Prepared immutable policy content/receipt; absence is not a capture failure |
| Original `ItiMode`, `ItiDirection`, `SignalPrice`, source identity; `BullDetectorPolicyVersion`, detector checkpoint/state reference | Regime wave classification; Selection crossing interpretation | Price in ES points, source ordinal, original native event facts |
| `BullWaveId`, `WaveDirection`, `DcId`, `DcNs`, `DcOrdinal`, `DcPrice`, `DcThresholdT`, `DcWasRth` | Regime and Selection after in-window applicability | Bull clock only; T from the original DC, not today's latest ATR; known absence uses NotObserved |
| `DcEma20`, `DcEma50`, `DcEma200`, DC cohort bar end, completion/availability times, warm/valid producer flags, original observation IDs/receipts | Regime only when an upward RTH DC exists | Five-minute completed EMA values at the DC; §16.4 owns their temporal checks |
| `HasPrecedingDownDc`, `DcAtrRatio`, `DcReversalEfficiency`, `DcVwapDistanceT`, `DcRthReturnT`, feature-formula/source receipt | Selection guard, after Regime qualifies the upward wave | Ratios normalized by original T; four scalar features. No raw six-month/session tick scan |
| `First15Crossing` and `First25Crossing`: observed flag, original ordinal/time/price; `First15DownsideT`; `FirstExtension`: observed flag, ordinal/time | Selection waiting/crossing/expiry and one-shot decisions | Crossing facts come from ordered original observations using that wave's T. Downside is required only at a known 0.15 crossing when the early-entry rule needs it |
| Guard `AtrQ40`, `EfficiencyQ40`, `VwapQ80`, `RthReturnQ80`, `DownsideQ60`, calibration month/hash/history completeness receipt | Selection only for a qualified upward Morning Bull wave | Prepared five cutoffs; no history recomputation. DownsideQ60 is consulted only if f initially equals 0.15 |
| Pressure `Activity`, `Efficiency`, `FailureSeverity`; PV/history qualification and declared fallback/completeness receipts, contributing time bounds | Selection only when an entry crossing could be selected | Ratios and source bounds; require the applicable measurements or an explicit permitted fallback under §3.4 |
| ES bid/ask or evidenced spread, quote/trade times/sequences; captured feed generation/continuity/health; event-risk status and coverage validity | Market Condition on an applicable path | Spread in ticks; quotes in ES points; explicit producer/calendar evidence. Raw quote history is not required |
| Current five-minute `Atr14` and cohort/source receipt | Market Condition **only if** its pinned profile requires current ATR (the inspected Daily futures profile does) | ES points; readiness only. Morning Bull does not impose Morning Bear's signal ATR >= 10 rule |
| Prior Morning Bull decision/consumption receipt IDs and original wave key where known | Selection opportunity-use explanation | Frozen snapshot facts or explicitly bound immutable predecessor results; §16.5 defines normal live claim |
| Exact tick size/multiplier/currency; authorized long-futures catalog/deployment and assignment facts; composition/pricing/rounding/protection policy | Composition, only after Selected | Prepared instrument/policy values; selected f, T and geometry are in the Selection result |
| Pinned risk/funding/quantity policy, captured financial observation/revision and account/assignment facts | Risk Management, only after Composed | Existing risk assessment inputs; no new durable broker/exit authority is created |

**Excluded from mandatory Morning Bull inputs:** Bear detector state, Morning Bear ATR10/drawdown policy, afternoon definitions, VX curves, options/Greeks/IV, Weekly/Monthly data, RSI/ADX/forecast models and a separate trigger-time EMA stack. Session VWAP sums, raw path lows/variation and historical waves are derivation/audit sources for the listed scalar features, not additional per-operator hot-path calculations. The prior downward DC belongs to the **Bull clock's** reversal history; it does not require the separate fixed-15 Bear clock.

No operator demands its whole block before determining whether that decision path is applicable. Example: a known out-of-window signal does not require a guard, quote, EMA or financial observation to explain that Morning Bull is not applicable. Each later operator still records its own applicable disposition in the normal healthy path.

### 16.2 Gap 2 — normal waiting, unavailable data and final explanation

`NotObserved` is a legitimate measured state: the source has established that no relevant DC/crossing/extension has yet occurred through its watermark. `NotAvailableAtCapture`, `NotCaptured` and `SourceFault` mean the fact is not known. Never infer NotObserved merely from a null value or broken source. A known first-0.15-crossing absence is not a missing-indicator failure.

Use path-dependent decisions with stable reasons and actual values:

| Condition / decision owner | Normal business explanation and effect |
|---|---|
| Regime can establish original time/session and it is outside [09:30,11:00), or known nontrading/closed session | `NotApplicable / MB.OUTSIDE_ENTRY_WINDOW` or `MB.SESSION_NOT_APPLICABLE`; remaining stages record NotApplicable/BlockedByUpstream without demanding unused inputs |
| Original time/calendar needed to establish applicability is unknown | `InputUnavailable` or `ConfigurationUnavailable / MB.APPLICABILITY_UNAVAILABLE`; no guessed window |
| In-window, but no relevant upward RTH DC yet or no preceding-down-DC context yet | `NotEligible / MB.WAIT_BULL_DC` or `MB.WAIT_PRECEDING_DOWN_DC`; final strategy state Waiting, not a technical data error |
| Relevant upward DC exists, but its required EMA evidence is unknown/unusable | Regime `InputUnavailable / MB.DC_EMA_UNAVAILABLE` with the precise missing/stale/cohort reason |
| Required EMA facts are known and fail bullish ordering | Regime `NotEligible / MB.REGIME_NOT_BULLISH`; final NoTrade with actual EMA comparisons |
| Market policy has known unsuitable spread/event/feed conditions | Market `NotEligible / MB.MARKET_UNSUITABLE` with the exact rule/value; unknown required observations use InputUnavailable instead |
| Regime qualifies; mandatory guard inputs/calibration needed for this path are unavailable | Selection `InputUnavailable / MB.GUARD_UNAVAILABLE`; do not silently turn this into the 0.25 rule |
| Joint VWAP/RTH guard excludes the wave | Selection `NotEligible / MB.GUARD_EXCLUDED`; final NoTrade for this wave |
| Guard chooses f, but first crossing of DC + fT is known not to have occurred | Selection `NotEligible / MB.WAIT_ENTRY_CROSSING`; final Waiting with chosen fraction, entry level and signal price |
| Known first extension, missed original entry crossing, or consumed wave | Selection `NotEligible / MB.FIRST_EXTENSION_REACHED`, `MB.ENTRY_CROSSING_MISSED` or `MB.OPPORTUNITY_CONSUMED`; no late entry |
| Actual crossing is current, pressure rejects continuation | Selection `NotEligible / MB.PRESSURE_REJECTED`; record the severity/activity/efficiency and one-shot consumption outcome |
| All strategy prerequisites pass | Selection Selected; Composition then Composed or its own explanation; Risk then RiskApproved or its own explanation |

The final projection carries separate dimensions: `applicability`, `strategy_state`, `input_readiness` and `operational_recording_state`, with per-stage reasons retained. Primary strategy explanation follows the dependency path: determine applicability; then relevant wave/regime; market suitability; guard/crossing/opportunity; and downstream composition/risk. Optional, not-yet-needed or downstream-blocked data does not override an already decisive NotApplicable/Waiting/NoTrade explanation. If a required fact on the active path is unknown, that path is InputUnavailable rather than an economic rejection. Do not infer a business result if the operator that must establish it failed operationally.

Example: an 11:05 signal with absent guard data is NotApplicable; record the guard check as NotPerformed, not an error. An in-window signal awaiting its known first crossing can be Waiting without evaluating pressure. If an operator/reporting append actually fails, expose the incomplete/failed recording state separately, without pretending all five decisions exist. Financial side-effect evidence remains separately linked and cannot be inferred from these dimensions.

### 16.3 Gap 3 — concrete trigger mapping and observation precedence

The initial live mapping uses each received `FuturesItiSignalGeneratedCompleteEvent` for an ES contract with `EntityId.TimePeriod=Daily`, through one reporting route. `OriginalTriggerId=completed.CommandId` follows the existing completion bridge; retain `completed.Id`/event-log identity as publication evidence. Missing/conflicting transport identity is a best-effort technical incident, not a manufactured second trigger. Do not require a prior accepted ES/Daily entry decision. Include all native ITI modes/trends represented by that completion and attach the Bull-clock context through the matching original observation ordinal.

The original completion's general ITI threshold is not automatically the Morning Bull threshold. Preserve its original signal facts and separately bind the ordered Bull detector/DC checkpoint using `max(ATR14,10)` policy. The source integration must prove the correspondence; otherwise the snapshot records the context as unavailable and the operator explains it. Reuse the existing source publication contract initially; this revision does not authorize adding synthetic crossing signals or running all operators on every raw trade. If existing event coverage misses an early crossing, report it as a missed entry and raise the source-contract compatibility issue before claiming parity. No backdated signal or later catch-up entry is generated.

The accumulator records facts in source order, including first crossings from raw observations even if not every observation publishes an ITI event. For one trigger observation, use this explicit Selection precedence:

1. Consume the recorded applicability/regime prerequisites and establish exact wave/source identity. A newly observed upward DC cannot also enter at that same ordinal; entry requires `SignalOrdinal > DcOrdinal`.
2. A downward/new replacement DC ends the old upward opportunity. No entry uses the old wave at that observation.
3. A first upward extension at or before the trigger ordinal closes Morning Bull's entry opportunity **before** testing 0.15T/0.25T entry, matching the inspected session calculation. A jump that first crosses both entry levels and produces extension at the same observation results in no Morning Bull entry. Do not interpolate earlier prices.
4. Without extension, capture the first 0.15 crossing's actual downside at that same observation before applying the downside Q60 adjustment. If the observation also crosses 0.25, evaluate the final chosen f against that actual price/ordinal. It can qualify only when that chosen fraction's first crossing is this observation.
5. Equality qualifies at the entry boundary (`price >= DC + fT`). If the chosen fraction's first crossing happened at an earlier ordinal with no executable evaluation, the current trigger explains EntryCrossingMissed and does not recover the entry. The other fraction's earlier crossing does not itself prevent a still-future valid crossing of the chosen fraction.
6. 09:30 is inclusive, 11:00 exclusive for original signal applicability. Existing live work expiry still prevents delayed execution; the recorded historical signal time does not authorize an entry after its valid execution deadline.

These are explicit proposed pipeline semantics, preserving inspected DC/extension/guard ordering while making first-crossing/no-catch-up behavior unambiguous. Qualify gap jumps, equal prices, changing ATR, a 0.15-to-0.25 guard adjustment, all morning boundaries and source-publication coverage before acceptance. Missed-entry behavior is permitted; incorrect claims that a later entry occurred at the original crossing are not.

### 16.4 Gap 4 — freshness ownership and reference times

Producer services validate raw identities, numeric integrity and completed observations once. Capture copies values/statuses and original times without validation. Each operator below consumes those receipts and performs only its named contextual checks. Trade Selection does not repeat the Regime EMA comparison or independently recapture Market Condition's quote/ATR.

| Evidence / owner | Reference cut and contextual decision |
|---|---|
| Original signal/session applicability — Regime Discovery | Use OriginalItiSignalCreatedAtUtc and its calendar/session. Distinguish source timestamp conflict from outside-window. Later stages reuse this result |
| DC-time EMA cohort — Regime Discovery | Compare completed-bar/cohort identity and availability to **DcNs**. Then compare the three EMAs. Once this historical DC classification is established, its increasing age at later triggers is not itself a stale-EMA failure; do not demand that the DC EMA bar be the latest bar at trigger time |
| Bull detector/DC ATR and normalized DC features — producer preparation, consumed by Selection | Preserve original threshold and feature receipts through that DC; no revalidation against latest ATR or current VWAP. The published guard calibration must cover the session's forecast month and its declared prior-history fence |
| Quote/trade and feed status — Market Condition | Compare their captured observed/available times and feed generation/watermark to the trigger's declared event/knowledge cut using the pinned source-specific maximum ages and permitted clock skew |
| Current ATR when required — Market Condition | Check the captured completed five-minute cohort at the trigger cut under the pinned current-cohort policy; positive/warm/valid ATR required, not ATR >= 10. Do not change entry T from it |
| Economic calendar — Market Condition | Check captured event intervals and authoritative coverage valid at the trigger cut, using its configured event blackout/coverage policy. No download per signal |
| Pressure window/history — Selection | Use scalar qualifications/source bounds for `(signal−30s,signal]` and the prior baseline/history fence. Apply only the explicitly declared fallback in §3.4; missing expected history is not an insufficient-history fallback |
| Reference quote and protection geometry — Composition | Reuse the snapshot quote and Market result under the pinned pricing/protection policy; do not silently refresh market inputs. A later executable-quote/authority check belongs to the existing execution boundary and future portfolio risk-manager design |

The Morning Bull configuration projection explicitly carries `SignalMaximumAge`, `QuoteMaximumAge`, `LastTradeMaximumAge`, `FeedStatusMaximumAge`, `FutureClockSkew`, `CompletedCohortPolicy`, `CalendarCoveragePolicy` and the relevant coverage validity limits. Resolve these from the existing effective market/execution profiles once; do not invent replacement values or silently default absent values. If a required policy value is unavailable on an active decision path, its owning operator records ConfigurationUnavailable. Applicability outside the window does not require these unused limits.

The completed-cohort policy names its five-minute interval and any boundary publication allowance. The inspected implementation permits the preceding cohort during the first one second of a new boundary; preserve that as an explicit versioned policy choice rather than an unlabelled general freshness tolerance. Original producer completion/availability evidence must establish causality. The known defect where a physical calculation timestamp precedes exchange bar end by milliseconds must not be reintroduced as a naked `CalculatedAt >= BarEnd` strategy gate; retain the original times and have the producer's versioned completion/clock-skew contract explain their validity. This is data-contract qualification, not permission for old or future cohorts to authorize an entry.

Per-stage operational deadlines may expire live work as currently supported; record processing times separately from immutable market evidence. No new wait for an indicator, raw-data rescan or repeated per-operator source validation is introduced.

### 16.5 Gap 5 — normal live opportunity consumption

Trade Selection owns a lightweight **live** one-shot record per `(EvaluationScopeId, contract, value date, Bull DC/wave identity, MorningBull)`. The selected policy/version is evidence, not a new opportunity key: a changed configuration must not allow another entry for the same wave. The snapshot captures opportunity facts known at its cut; later predecessor/consumption facts, if needed, are explicit immutable decision inputs and are persisted with the decision. They do not alter original market inputs.

Within normal running processes, prepare candidate assessments without marking Selected, then perform applicability-aware group resolution (§23.1). Only after that resolution, serialize the short live consumption compare-and-mark operation for the relevant wave key using existing actor/single-writer ownership or a bounded in-process critical section. Do not hold it while waiting for peer assessments, all pipeline stages or financial I/O. Apply the appropriate Selected/rejected/missed one-shot outcome and include the immutable receipt in the canonical Selection result. Concurrent requests consult the same live receipt: a request finding a consumed opportunity returns OpportunityConsumed rather than a provisional Selected. No committed Selected is undone. This is ordinary best-effort live consistency, not distributed financial recovery.

| Event/decision | Effect on Morning Bull's live opportunity |
|---|---|
| Outside window, no relevant upward DC or entry crossing not yet observed | Record NotApplicable/Waiting; no selected crossing is consumed merely because a workflow ran |
| Joint VWAP/RTH guard excludes the wave | Close that wave as GuardExcluded when the trusted guard can be evaluated; subsequent signals report the same exclusion |
| First extension, replacement DC or entry window ends | Close the old wave's opportunity; no entry at that same extension/replacement ordinal |
| Guard chooses 0.25 and only 0.15 has crossed | Keep waiting for the first 0.25 crossing; the downside adjustment is not itself a missed 0.25 entry |
| Chosen fraction's original first crossing is this trigger and pressure rejects | Mark the crossing consumed with PressureRejected; do not retry it on later favorable pressure |
| Chosen fraction's first crossing is this trigger but an upstream prerequisite is unsuitable/unavailable | Do not select. If the trusted chosen fraction/crossing is known, record Missed/RejectedAtCrossing. Regardless of whether that record persists, later signals see the objective earlier crossing ordinal and cannot claim a new first crossing |
| Guard/fraction cannot be established at a crossing | Record the actual unavailability, not a guessed f. Later evaluation may use only an actual still-future/current first crossing of its established f; it cannot execute an already passed crossing |
| Current first crossing and target checks pass | Produce a candidate assessment; resolve the peer group first. A sole group winner then compare-and-marks the live wave and returns canonical Selected with its consumption receipt. Conflict/unavailable/consumed outcomes are recorded directly; no provisional terminal Selected is emitted |
| Composition, risk, dispatch or persistence subsequently fails | The entry may be missed; do not reopen the selected wave for a later entry. Best-effort diagnosis does not imply replay or financial outcome knowledge |

Normal persisted decisions can rehydrate known consumption state through existing event sourcing, without reevaluating old signals. A crash may lose uncommitted strategy state; this design does not add stronger durability or claim a financial duplicate guarantee. Existing execution protections remain authoritative, and broker/exit resilience is still deferred. A new genuine wave with a new DC identity can create a new opportunity normally.

### 16.6 Five-gap closure and qualification examples

| Review gap | Design resolution |
|---|---|
| Minimal Morning Bull fields | §16.1: named fields, consumers, conditional requirements, units/receipts and excluded other-strategy inputs |
| Waiting versus unavailable data | §16.2: NotObserved status, specific waiting/rejection reasons and dependency-path aggregation; no false missing-guard error for 11:05 |
| Crossing/event precedence | §16.3: completion-event mapping, separate Bull context, equality/jump/DC/extension ordering, exact original crossing and no interpolation/catch-up |
| Freshness ownership | §16.4: each evidence type has one contextual owner/reference cut; DC history is not re-aged as live data; named pinned policy fields |
| Normal live consumption | §16.5: per-wave single-writer comparison, explicit close/wait/select outcomes, no reopening after a missed entry and no durable strategy recovery |

Later qualification must demonstrate these cases through the same operators: out-of-window with missing guard; in-window with known no DC; known no crossing versus missing source context; correct historical DC EMAs with newer current bars; unavailable current market evidence; guard f=0.15/0.25 and downside adjustment; equality at each boundary; one-observation jumps to extension; an earlier missed chosen crossing; pressure reject then improve; concurrent same-wave requests; selection followed by composition/risk/reporting failure; configuration change within a wave; and a new wave after an old one closes. For healthy runs, each trigger retains its snapshot and five explained operator outcomes; fault cases remain best effort and incomplete records are allowed. All financial-resilience and guaranteed-exit requirements remain outside this acceptance scope.

No source changes, strategy parameter changes, database migrations, service actions or tests accompany this revision. Operator/status names are draft contract names for the later specification, not claims of implemented enums. Sections 17–21 now extend this outline without making other strategies’ inputs mandatory for Morning Bull.

### 16.7 Training, calibration and history preparation — Morning Bull

**Learned model training: not required for the selected policy. Historical calibration: required.** `ES.Daily.MorningBull.GuardedEntry.v1` uses five deterministic quantile cutoffs, not a fitted logistic classifier, HMM, model probability or learned weights. See [four-strategy construction guide, monthly calibration](ES-Daily-Four-Strategy-Construction-Guide-v1.0.md#33-monthly-calibration-and-decision-order), [guard calculation](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/History/CalculateEsDailyGuard.cs) and [history formulas](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/History/EsDailyHistoryCalculations.cs).

For forecast month M, prepare the five cutoffs from eligible DC feature rows in [M−6 calendar months, M), with the complete expected session roster and no outcomes/data from month M or later. Preserve ATR-ratio/reversal-efficiency Q40, VWAP-distance/RTH-return Q80 and first-0.15-crossing downside Q60, the exact linear quantile convention and source lineage. Each required feature distribution, including the downside sample subset, needs actual samples; do not invent a zero cutoff when empty. Further statistical minimum-sample policy requires explicit versioning rather than a guessed gate.

The existing history/calibration preparation owns computation and publication before use in a new month/session. Reuse an unchanged immutable calibration by month, source fence and calculator identity; no fitting/recalibration in ITI handling or an operator. Capture forecast month, window, cutoffs, per-feature sample counts, expected/eligible roster, maximum source timestamp, source/history hash, calculation event and policy/calculator version in the preparation manifest. Any bar/native hybrid initialization lineage must remain explicit and qualified; no silent substitution of another source resolution.

Morning Bull also prepares H2 failure severity from the exact five prior eligible-session roster for the Bull/upward clock; freeze it for the current session. This is deterministic rolling context, not model training. Expected missing sessions are unavailable evidence; genuine insufficient history/no resolved denominator follows the declared fallback. Producer indicator seeding/warmup is a third, distinct preparation task. If guard/preparation is absent, expired for the target month or inconsistent, still create the snapshot and let Selection explain the active-path limitation. Do not use it to block other strategy snapshots or replay a missed entry after preparation completes.

### 16.8 P&L skewness and general risk implications — Morning Bull

Skewness describes asymmetry of the **realized net trade-P&L distribution**, not whether the strategy buys or sells. No skewness sign or numerical value is claimed for this policy without measuring the preserved results under declared costs/execution assumptions (§25).

Morning Bull benefits when a bullish wave continues after early entry, but the first-native-extension profit exit can limit participation in a much longer rally. The initial full-T trailing distance can exceed the remaining signal-to-extension profit distance, so a frequent sequence of relatively small winners can still be offset by less frequent larger losses. Conversely, some source paths can produce larger favorable excursions before native exit. Neither bullish direction nor use of a trailing stop proves positive skew.

General risk interpretation: inspect loss magnitude relative to typical win, adverse movement after entry, gap/slippage beyond the planned stop, and how much profit is given back before exit. An entry guard can change both tails and trade frequency; it must be assessed on unseen periods rather than treated as proof that large losses disappeared. Record initial risk/protection assumptions with the snapshot/decision; compute realized skew and tail diagnostics after actual/simulated closes as separate research/result data. Do not add skewness as an unapproved realtime eligibility gate.

## 17. Revision 0.7: common outline for four strategy-specific evaluations

### 17.1 Shared inputs and router-selected capture

Apply the Morning Bull pattern to four explicit `StrategyCode` values: `MorningBull`, `MorningBear`, `AfternoonBullFade`, `AfternoonBearExtension`. `Horizon=Daily` for each. Under revision 1.8, the shared Strategy Router (§33) selects at most one target before workflow dispatch. It owns time/horizon, enablement, matching native-clock/wave, EMA and the classified strategy-selection filters. Valid nonmatches are logged without workflow rows; missing required selection facts or ambiguous matches produce a routing error. A selected snapshot captures available target inputs without performing another eligibility gate.

All targets share the technical envelope and relevant producer facts: scope/trigger/snapshot identity; original creation/event/receive/capture times; contract/session/calendar and source ordinal/revision; captured market quote/trade/feed/event-calendar observations; instrument tick/multiplier/currency; target configuration/assignment; and captured composition/risk context when available. The strategy sections below list the **additional exact inputs and exclusions**. Required means needed for an operator's active decision path, not required to construct the snapshot.

Use one immutable source view through the trigger ordinal and target-specific projections. Common immutable values/references can be captured/prepared once and reused without mutable aliases. Each target's content identity includes its StrategyCode and declared projection. Missing Morning Bull guard data does not make the other targets unavailable; missing a common source is explained only on paths that require it. No target validates data on behalf of another or loads a different latest market/session value.

The common `Present`/`NotObserved`/unavailable/source-fault representation and conditional decision aggregation in §16.2 apply to each target. Producers validate original raw data once. Each operator owns contextual interpretation/freshness for its inputs. Basic historical DC facts remain historical; a DC at 10:00 is not invalid merely because an afternoon extension arrives hours later.

### 17.2 Common operator and persistence responsibilities

| Operator | Shared responsibility; each target uses its own rules |
|---|---|
| Regime Discovery | Consume the selected route and explicit selection evidence; perform only its remaining assigned assessment without repeating router-owned time/wave/EMA selection |
| Market Condition | Assess captured market suitability/readiness, spread/event/session/feed context and required current indicator availability; no strategy-specific ATR minimum here |
| Trade Selection | Apply the routed target's remaining entry/action geometry, threshold/guard, one-shot rules and trade direction; no four-target arbitration or peer wait |
| Order Composition | Build the target's one-leg futures candidate from a Selected intent and pinned pricing/protection rules, or record why it cannot compose |
| Risk Management | Assess the composed candidate against the captured/pinned risk inputs and existing execution boundary, or record why it cannot assess; no new financial-resilience guarantee |

Every selected evaluation records only the operators actually processed, through and including its terminal decision (§32–33). Do not manufacture NotPerformed/BlockedByUpstream decision events to fill five slots. Independent diagnostic results may still be calculated, but irrelevant missing data cannot override a decisive time/normal-waiting outcome. Each result includes StrategyCode, snapshot identity/hash, actual/required/missing values, dependency results and a plain-language explanation. Controller/process/storage failures remain best effort; do not replay or fabricate missing decisions after restart.

The generic `EsDailyStrategy*` draft events contain the target-specific original snapshot and StrategyCode. The existing proposed parent/detail PostgreSQL table keys already include strategy identity. A trigger has zero or one selected strategy evaluation, or one routing-error record. Counts come from actual routing and processed decisions, never four-times-trigger/twenty-record assumptions. Reconcile committed events without replaying strategies or manufacturing missing records.

### 17.3 Trigger and freshness reuse

Use the completion-event trigger mapping in §16.3, regardless of mode or direction. The general ITI signal's own threshold is not a substitute for either required detector clock: bind the ordered **Bull clock** for Morning Bull/Bull Fade and **Bear clock** for Morning Bear/Bear Extension through the original observation. If a corresponding original wave/crossing/extension fact is unknown, capture that and explain it in the pipeline; never synthesize the fact from later prices.

Common policy fields remain SignalMaximumAge, source-specific quote/trade/feed maximum ages, FutureClockSkew, CompletedCohortPolicy and calendar/event coverage settings. Use the effective versioned values, not new per-strategy invented defaults. Regime validates the relevant DC EMA receipt at DC time; Market validates current captured market/ATR availability at the trigger cut; Selection consumes those results and its own feature/filter receipts; Composition never silently refreshes the snapshot. Broker-time authority/exit resilience remains deferred under §8.

## 18. Morning Bear — complete strategy outline

### 18.1 Identity, availability and minimal read-only inputs

Policy: `ES.Daily.MorningBear.ATR10.Drawdown2000.v1`. Time availability: [09:30,11:00) ET under the captured calendar. Wave: downward RTH DC on the fixed-15 Bear clock, with EMA20 < EMA50 < EMA200 at that DC. Trade: short. Entry: first subsequent price observation at or below `DcPrice − 7.5`, before first downward extension, with **signal-time completed five-minute ATR14 >= 10**.

| Specific input | Why / consumer |
|---|---|
| `BearDetectorPolicyVersion`, original checkpoint reference, `BearWaveId`, direction, DC ID/time/ordinal/price, threshold 15 and DC RTH fact | Identify the correct original downward wave; Regime and Selection |
| DC-time EMA20/50/200, exact cohort/source receipt and producer status | Classify strong bearish DC once; Regime |
| Original signal price/time/ordinal and `FirstHalfThresholdCrossing` observed flag/time/ordinal/price | Identify the real first 7.5-point decline; Selection |
| First downward extension observed flag/time/ordinal; replacement DC facts | Determine whether the entry opportunity has passed; Selection |
| Signal-time ATR14, five-minute bar identity, source/availability receipt; policy minimum 10 | Market establishes usable evidence, Selection performs the single strategy cutoff comparison |
| Morning Bear policy identity and `$2,000` drawdown setting; captured target configuration and prior same-wave consumption facts | Select the correct researched policy and explain reuse; Selection |
| Short-futures construction policy, tick/multiplier, actual order-pricing/cost policy, drawdown protection instructions and risk/funding settings | Composition/Risk; future actual fill is not opening snapshot data |

Do **not** require Morning Bull's preceding-down-DC path, VWAP/RTH normalized guard features, first-0.15 downside, monthly quantiles, six-month guard history, pressure baseline or five-session failure severity. The current shared builder computes pressure/history before Morning Bear replaces its eligibility result with the ATR gate; the proposed Morning Bear projection removes that incidental dependency. Its economic eligibility remains ATR-based; adding a pressure veto would be a separately approved policy change.

### 18.2 Five operator decisions and explanations

1. **Regime Discovery:** determine applicability; return WaitingForBearishDc when a qualifying downward RTH DC is known not to exist yet; explain unavailable DC EMA evidence; otherwise classify EMA20 < EMA50 < EMA200. Preserve DC evidence, not a replacement latest EMA stack.
2. **Market Condition:** assess common market context and the captured current ATR cohort under the current market profile. Report ATR value/readiness; do not also impose the strategy's numeric minimum of 10.
3. **Trade Selection:** consume upstream results; require a subsequent ordinal, first half-threshold crossing, no prior extension/replacement/consumption, and ATR14 >= 10 at that original crossing. Equal to 10 passes. ATR below 10 is an economic NoTrade, not a missing-data error. Missing required ATR is InputUnavailable. Select the short intent only when the actual crossing is this trigger and all prerequisites pass.
4. **Order Composition:** construct the short one-leg candidate with the $2,000 cash-drawdown policy and no fixed profit-price target; record BlockedByUpstream if no intent. Do not reinterpret the 7.5-point entry distance as a profit target.
5. **Risk Management:** apply the exact assigned loss/funding/quantity policy to the composed candidate. The $2,000 drawdown is not automatically permission under every risk budget. Actual durable broker handoff remains outside this strategy design.

Reason examples: `MBE.OUTSIDE_ENTRY_WINDOW`, `MBE.WAIT_BEAR_DC`, `MBE.DC_EMA_UNAVAILABLE`, `MBE.REGIME_NOT_BEARISH`, `MBE.WAIT_HALF_THRESHOLD`, `MBE.ATR_UNAVAILABLE`, `MBE.ATR_BELOW_10`, `MBE.FIRST_EXTENSION_REACHED`, `MBE.ENTRY_CROSSING_MISSED`, `MBE.OPPORTUNITY_CONSUMED`, and Selected/Composed/RiskApproved. Each carries actual values and the appropriate NotApplicable/Waiting/NoTrade/unavailable state, not only a caption.

### 18.3 Trigger precedence and freshness

No entry on the DC's own ordinal. A replacement DC or first downward extension closes the early-entry opportunity before entry testing, matching the current clock calculation. If one observation both reaches DC−7.5 and produces the first extension, Morning Bear does not retrospectively enter before extension. A non-extension jump below DC−7.5 qualifies geometrically at its actual observed price; do not interpolate a 7.5-point fill.

The chosen crossing must be the original first half-threshold crossing. If the first trigger arrives later, explain MissedCrossing; no catch-up entry. Signal-time ATR is the ATR captured for that crossing, not ATR at the earlier DC and not a more favorable later value. Missing/low ATR at the crossing cannot be cured by a later ATR observation for the same wave. Market owns current-cohort usability; Selection owns `>= 10`. DC EMA historical age is handled under §17.3. Boundaries use original signal time, with actual live work expiry still preventing delayed entries.

### 18.4 Live one-shot consumption and lifecycle context

Use a live wave key `(scope, contract, value date, Bear DC/wave, MorningBear)`, with the same lightweight compare-and-mark ownership as Morning Bull. Waiting for the half crossing does not consume it. The first crossing is consumed whether ATR passes, falls below 10, upstream readiness fails or later composition/risk fails; future signals explain the passed/consumed opportunity. Missing evidence cannot be converted into guessed ATR approval. A new genuine downward DC/wave supplies a new opportunity. Event persistence remains best effort and no recovery queue is introduced.

Keep the current one-contract policy in this design. At $50/point, $2,000 is 40 points before opening-cost adjustment. The existing monitor anchors to the actual fill and cash profit high-water mark net of opening costs, exits on drawdown or a subsequent downward Bear extension, and supports session/protective exits. Store the rule and cost assumptions, not future fill/peak values, in the opening snapshot. Multi-contract drawdown scaling and guaranteed exit delivery/financial recovery remain deferred to the portfolio risk-manager design.

### 18.5 Training, calibration and history preparation — Morning Bear

**Learned model training: not required. Monthly quantile guard: not required. H2 history: not an entry dependency.** This selected Morning Bear policy is a fixed-rule strategy with a 15-point detector, half-threshold entry, signal-time ATR14 >= 10 and the researched one-contract $2,000 drawdown rule. Those values are versioned policy inputs, not outputs of an automatic training job. See [four-strategy construction guide](ES-Daily-Four-Strategy-Construction-Guide-v1.0.md) and [Morning Bear implementation verification](ES-Daily-MorningBear-Implementation-Verification-2026-12-11.md).

Prepare genuine indicator seed/checkpoint history for completed five-minute DC EMAs and signal ATR, plus calendar/instrument/policy/market context. Record indicator calculation/seed versions, source lineage, warm/valid receipts and policy identity; do not require Morning Bull quantiles, logistic artifacts or a rolling failure denominator. The shared current code's incidental H2 construction must not become a false Morning Bear training/readiness gate in the proposed projection. Insufficient required indicator history is an operator input-readiness issue, not a demand to train a model. Missing unrelated model artifacts must not affect Morning Bear evaluation.

The older morning candidate plan documents a different bearish trailing policy and older bullish logistic filter. It is historical research/implementation context, not the governing specification for this selected ATR10/Drawdown2000 identity. Parameter retuning, model introduction or multi-contract drawdown scaling needs a separately reviewed policy/version.

### 18.6 P&L skewness and general risk implications — Morning Bear

A short futures position profits from a downward move, but that direction alone does not determine the skewness of completed trade P&L. This policy's first downward-extension profit exit may take a relatively modest continuation gain, while the $2,000 cash drawdown allowance can permit a substantially larger adverse outcome than a typical extension winner. That is a mechanism for left-tail/negative-skew risk, not a measured claim about the legacy sample.

The $2,000 drawdown is measured from a marked-P&L high-water level, including the policy's opening-cost treatment; it is **not** a guarantee of an exactly $2,000 maximum realized loss or a constant loss from entry. An abrupt upward move, poor closing fill or giveback after a profitable excursion can alter the outcome. General risk review should compare typical extension gains, actual losing trades, peak-to-close giveback and realized stop overrun. Reporting must distinguish the fixed policy allowance from actual realized loss, with quantity/cost assumptions explicit. Resilient exit delivery remains a separate portfolio risk-manager problem; no sign or magnitude of empirical skew is assumed here.

## 19. Afternoon Bull Fade — complete strategy outline

### 19.1 Identity, availability and minimal read-only inputs

Policy: `ES.Daily.AfternoonBull.ExtensionFade.v1`. Time availability: [13:30,15:00) ET, subject to the calendar/flatten. Required context: upward RTH DC on the Bull clock with bullish EMA20 > EMA50 > EMA200 at that DC. Entry is the **first upward extension** in the entry window. Trade direction is **short**, fading that upward wave. The DC itself need not occur after 13:30; it must be the original qualifying RTH DC of this wave.

| Specific input | Why / consumer |
|---|---|
| Bull detector policy/checkpoint, upward wave/DC identity, DC time/ordinal/price, original threshold T and RTH fact | Identify the original upward wave without using the general ITI threshold; Regime/Selection |
| DC EMA20/50/200, completed cohort and causal source receipt | Classify bullish wave at DC; Regime |
| `FirstUpwardExtension` observed flag/time/ordinal/actual price, current trigger ordinal; replacement DC facts | Distinguish waiting, the real entry event and missed extension; Selection |
| Qualified pressure Activity/Efficiency, five-prior-eligible-session **Bull/upward** FailureSeverity, PV/history/fallback receipts and source bounds | Apply fade-specific failure-conditioned pressure at extension; Selection |
| Captured first-extension window/end/flatten configuration, target policy/version and consumption facts | Establish time applicability and one-shot validity; Regime/Selection |
| DC price and actual extension price, tick size, T, midpoint/rounding and short-futures construction policy | Derive target/protection without actual future fill; Selection/Composition |

No Morning Bull quantile guard, first-0.15 downside or Morning Bear ATR10 threshold is required. Common Market Condition current ATR readiness may still apply under its pinned profile, but it does not impose a new ATR minimum or replace the original Bull T.

### 19.2 Five operator decisions and explanations

1. **Regime Discovery:** establish time applicability and original upward RTH wave; classify the bullish DC stack. WaitingForBullishDc is normal; unknown DC evidence is unavailable. The regime is **Up** even though the eventual trade is short.
2. **Market Condition:** assess captured market suitability/readiness using the common policy and source cut; no guard or pressure veto here.
3. **Trade Selection:** require this trigger to be the original first upward extension, inside the window and unconsumed. Apply the fade pressure rule: baseline kept under its declared fallback/low severity/activity paths; when qualified severity >=0.5 and activity >=1, reject fade when efficiency >=0.50. Otherwise select a short intent with logical target `(DcPrice + ExtensionPrice)/2` and trail distance equal to original T rounded upward to a tick. A generic rule requiring short trades to have a downward regime must not reject this strategy.
4. **Order Composition:** construct the short future with explicitly distinct `WaveDirection=Up` and `TradeDirection=Short`; retain logical midpoint and executable target translation, pricing/fees and trailing policy. Explain invalid/passed protection geometry instead of silently selecting another trade.
5. **Risk Management:** assess the target-specific short candidate under its assigned loss/funding policy, with the original snapshot and prior results. No inference of durable submission or guaranteed exits is made.

Reason examples: `AFBF.OUTSIDE_ENTRY_WINDOW`, `AFBF.WAIT_BULL_DC`, `AFBF.WAIT_FIRST_EXTENSION`, `AFBF.DC_EMA_UNAVAILABLE`, `AFBF.REGIME_NOT_BULLISH`, `AFBF.PRESSURE_REJECT_FADE`, `AFBF.EXTENSION_MISSED`, `AFBF.OPPORTUNITY_CONSUMED`. Missing pressure context uses the declared fallback only; a missing expected history session is not silently reclassified as insufficient history. Explain activity/efficiency/severity or the exact fallback.

### 19.3 Event precedence, freshness and target precision

A first upward extension **opens** this strategy's opportunity at its actual ordinal, unlike Morning Bull where that extension closes the early-entry opportunity. Replacement DC takes precedence over old-wave entry. Entry requires a later ordinal than the DC; a known earlier first extension cannot become a new entry because the window later opened. If the first extension was at 13:29, 13:30 does not reset the wave. At 15:00, Bull Fade is NotApplicable for a new entry. Window/flatten also bounds actual validity.

Validate the DC EMA cohort at its original DC time, not as a latest afternoon observation. Market owns current feed/quote/calendar/ATR-readiness checks. Selection owns pressure qualification and its 30-second/five-session input fences at the extension. No data is refreshed in flight.

The raw midpoint can be between ES ticks. Preserve it exactly as the logical trigger. For an ES short price exit, `current price <= logical midpoint` first becomes true at `floor(midpoint / tick) × tick`. The proposed explicit executable target translation therefore rounds the midpoint **down** to that tick, retaining raw midpoint and rule/version as evidence. Example: raw 7363.625 maps to 7363.50 at a 0.25 tick. This translation preserves the first tradable tick satisfying the logical comparison; it is not permission to round entry prices or invent a fill. Composition must pin this translation in its supported policy and qualify it against the existing execution path before claiming parity. Failure to express it is an explicit composition incompatibility, not a hidden harness override.

### 19.4 Live consumption and lifecycle context

Use `(scope, contract, value date, Bull DC/wave, AfternoonBullFade)` as the live key. Waiting before extension does not consume it. Its original first extension is one-shot: pressure rejection, required-input failure, selection or subsequent pipeline failure cannot be retried at a later ordinal. A window boundary cannot reopen it. Morning Bull's consumed early-entry opportunity is a separate strategy key and is not, by itself, evidence that Bull Fade's first-extension event is consumed; existing shared position/financial capacity still applies downstream.

The opening snapshot contains target/trail **rules and signal geometry**. Actual-fill anchored stop, target already passed at fill, costs, flatten/protection and later position monitoring retain their existing behavior. No future prices/fills or resilient exit mechanism are added here; portfolio risk management must define that separate guarantee.

### 19.5 Training, calibration and history preparation — Afternoon Bull Fade

**Learned model training: not required. Monthly Morning Bull guard: not required. Deterministic H2 history preparation: required or explicit declared fallback.** Prepare the five prior eligible-session roster and resolved/failed waves for the **Bull/upward** clock. Failure severity is failed/resolved, qualified only under §3.4; do not fit a probability model or include current-session extension outcomes. Preserve roster/completion receipts, counts, maximum source time, source lineage and calculation/policy version. The history preparation owns this work once for the new session; Selection reads frozen statistics.

The live 30-second price/volume window and prior baseline update incrementally from source observations. Activity/efficiency/coverage are measurements, not learned parameters. The H2 severity/activity/fade-efficiency thresholds remain fixed by the effective versioned policy; no per-signal optimization, automatic refit or hidden cutoff change. Missing expected history is not a genuine cold-start fallback, and allowed fallback behavior is recorded with its reason. A missing Morning Bull six-month calibration must not block this target. See [construction guide, shared filter](ES-Daily-Four-Strategy-Construction-Guide-v1.0.md#7-shared-failure-conditioned-pressure-filter) and [five-session history calculation](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/History/EsDailyHistoryCalculations.cs).

### 19.6 P&L skewness and general risk implications — Afternoon Bull Fade

This is a short fade of an upward wave with bullish DC EMA context. The midpoint target realizes a partial reversal, while the full-T trailing protection allows an adverse continuation distance that can be larger than that midpoint profit opportunity. Successful reversals may therefore coexist with occasional comparatively large continuation losses: a plausible negative-skew mechanism that must be tested, not an assertion of measured performance or win rate.

Strong continuing rallies, event-driven jumps and execution gaps are relevant adverse scenarios. The pressure filter can reject strong upward-wave conditions, but its presence does not establish protection against all such tails. General risk reporting should show midpoint reward relative to actual-fill stop exposure, failure of mean reversion, adverse excursion and actual gap/slippage loss. A high proportion of winners alone is insufficient evidence of attractive net P&L. Keep raw midpoint, executable tick translation, actual fills and costs distinct when attributing skew or comparing legacy and redesigned results.

## 20. Afternoon Bear Extension — complete strategy outline

### 20.1 Identity, availability and minimal read-only inputs

Policy: `ES.Daily.AfternoonBear.ExtensionShort.v1`. New-entry availability: [13:30,15:45) ET continuously under the calendar, as adopted in revision 2.2. This overlaps Bull Fade until 15:00 without introducing a priority. Required context: downward RTH DC on the fixed-15 Bear clock with EMA20 < EMA50 < EMA200 at that DC. Enter **short** on the original first downward extension in an applicable window. The downward DC can precede the afternoon window.

| Specific input | Why / consumer |
|---|---|
| Bear detector/checkpoint, wave/downward DC ID/time/ordinal/price, fixed threshold 15 and RTH fact | Identify the correct continuation wave; Regime/Selection |
| DC EMA20/50/200 with original completed cohort/source receipt | Classify strong bearish DC; Regime |
| `FirstDownwardExtension` observed flag/time/ordinal/actual price, trigger ordinal and replacement DC facts | Distinguish waiting, current first extension and missed opportunity; Selection |
| Qualified pressure Activity/Efficiency, five-prior-eligible-session **Bear/downward** FailureSeverity, PV/history/fallback receipts and source bounds | Apply continuation pressure rather than fade pressure; Selection |
| Both window boundaries, original extension's window identifier/end, effective flatten and strategy/configuration identity | Explain correct entry validity, especially the 15:00 boundary; Regime/Selection/Composition |
| Fixed 15-point trail and `TargetRule=ActualShortFillMinus7.5Points`, short-futures pricing/cost and risk/funding policy | Compose the protection instructions; actual fill-dependent target value is not available at signal time |

No Morning Bull guard/quantiles, early-0.15/0.25 features, VWAP-distance guard, Bull detector state or Morning Bear signal ATR>=10 filter is required. Any current ATR readiness in the common Market profile remains a market observation requirement, not a threshold change for the fixed-15 Bear detector.

### 20.2 Five operator decisions and explanations

1. **Regime Discovery:** establish captured window/session applicability, downward RTH DC and bearish DC EMA classification; explain WaitingForBearishDc, unsuitable EMA or unknown inputs distinctly.
2. **Market Condition:** assess the common captured market/indicator/calendar context. Do not apply the Bear Extension pressure or redefine its entry event.
3. **Trade Selection:** require this exact first downward extension and an unconsumed wave, in the appropriate original window. Apply continuation pressure: when qualified severity >=0.5 and activity >=1, reject when efficiency <=0.10. Otherwise follow the declared baseline/fallback behavior. Select the short intent with fixed trail 15 and actual-fill-minus-7.5 target rule.
4. **Order Composition:** create the short future, fixed-distance protection and fill-bound target instructions. Do not set target to signal price minus 7.5 as a substitute for actual-fill anchoring. If the existing composition contract cannot represent a fill-bound target, report the incompatibility; do not fabricate a fill or silently weaken protection.
5. **Risk Management:** assess this candidate under its target-specific assigned funding/loss/quantity policy. Current executable authority and resilient broker/exit behavior remain under the existing boundary and future portfolio risk-manager design.

Reason examples: `AFBE.OUTSIDE_ENTRY_WINDOW`, `AFBE.WAIT_BEAR_DC`, `AFBE.WAIT_FIRST_EXTENSION`, `AFBE.DC_EMA_UNAVAILABLE`, `AFBE.REGIME_NOT_BEARISH`, `AFBE.PRESSURE_REJECT_CONTINUATION`, `AFBE.EXTENSION_MISSED`, `AFBE.WINDOW_EXPIRED`, `AFBE.OPPORTUNITY_CONSUMED`. Include the relevant window ID/end and actual pressure/fallback evidence in the explanation.

### 20.3 Event precedence, windows and freshness

A first downward extension opens the continuation opportunity; a replacement DC ends the old wave first. The extension must occur after the DC ordinal and at the current trigger, not an earlier original event that a later workflow tries to recover. No interpolation or inferred crossing is allowed.

For new Bear Extension entries, the genuine first extension must meet the [15:00,15:45) window and existing first-event rules. The 15:00 boundary does not reset a wave or turn an earlier extension into a new opportunity. Earlier extensions fail the applicable routing/setup filters; None is logged without a workflow where routing does not select a target. Existing-position continuation follows §33 and cannot authorize another entry.

Regime checks DC EMA evidence against DC time. Market checks trigger-cut current market/feed/calendar/cohort requirements. Selection checks Bear/downward history and recent pressure at the extension, with exact fallback rules. Do not import Bull/upward severity merely because it is already cached for Bull Fade. No strategy-stage recapture of latest values occurs.

### 20.4 Live consumption and lifecycle context

Use `(scope, contract, value date, Bear DC/wave, AfternoonBearExtension)` as the live one-shot key. The window number is evidence, not a new opportunity identity; changing from the first to second window does not permit the same wave to trade twice. The original first extension is consumed by rejection, unavailability, selection or later pipeline failure; later favorable pressure/data cannot reopen it. A genuinely new downward DC/wave can provide a new opportunity.

After an actual short fill, the current target is fill−7.5 and the trailing distance is 15 points. These rules, costs and flatten/protective requirements are snapshot-bound instructions; actual fill/monitoring state is recorded separately. This section does not implement or guarantee delivery of exits during failure.

### 20.5 Training, calibration and history preparation — Afternoon Bear Extension

**Learned model training: not required. Monthly Morning Bull guard: not required. Deterministic H2 history preparation: required or explicit declared fallback.** Use exactly the prior-session **Bear/downward** wave summaries, not the cached Bull/upward context from Bull Fade. Prepare/freeze eligible roster, resolved/failed counts and severity before the session, with original completion receipts, maximum source time and lineage. Current-session outcomes never enter the prior-session denominator. An eligible zero-wave session is retained in the roster; a missing expected session is not removed to obtain a convenient fallback.

Completed one-second pressure measurements are maintained incrementally; Selection reads activity/efficiency and qualification evidence. The continuation-efficiency cutoff, activity/severity cutoffs and fixed 15-point detector are versioned deterministic rules, not trained weights. Indicator warmup and source-history preparation remain separate from training. Record permitted insufficient-history fallback explicitly; missing an unrelated logistic/HMM/quantile artifact cannot block this strategy. See the [construction guide](ES-Daily-Four-Strategy-Construction-Guide-v1.0.md) and [history calculation](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/History/EsDailyHistoryCalculations.cs).

### 20.6 P&L skewness and general risk implications — Afternoon Bear Extension

This policy follows a downward extension, but its fixed 7.5-point profit target and 15-point initial trail create an unequal gross reward/protection geometry. The profit target limits individual normal target gains while a stopped or gapped trade can lose more. This can produce left-tail risk even when many trades win; it does not prove the empirical skew sign, expectancy or required future win rate under actual execution.

A sharp rebound after a downward extension is the principal directional adverse scenario; trailing can reduce later risk after favorable movement, but does not eliminate rebound/gap/slippage exposure. Review realized win/loss sizes, how often the target versus stop/flatten occurs, peak-to-close giveback and losses beyond planned protection. The target is anchored to **actual fill**, so legacy signal-price fills and application bid/ask fills can produce different outcomes/skew. Do not subtract modeled slippage again when already included in actual fills. Measure this policy's two entry windows separately as well as combined; a later window is not another strategy or an independent diversification source.

## 21. Four-strategy integration and qualification

### 21.1 Snapshot independence and normal reporting

For one received realtime trigger, the four targets share the same original trigger/source cut while maintaining different snapshot IDs, conditional dependencies and results. Use scalar/content-addressed reuse for expensive prepared facts; do not recalculate history or revalidate raw market data four times. A target outside its window produces NotApplicable/BlockedByUpstream records without forcing guard, pressure or risk inputs. Independent input failures do not overwrite another target's valid regime decision or force its snapshot creation to fail.

Reason prefixes in this draft are `MB.*` for the existing Morning Bull template, `MBE.*` for Morning Bear, `AFBF.*` for Bull Fade and `AFBE.*` for Bear Extension. Every event/query also carries the full StrategyCode; UI labels must not rely on ambiguous abbreviations. Target status dimensions and committed-data/incomplete handling remain as in §16.2 and §13–15.

### 21.2 Normal-path simultaneous intents and existing financial boundary

The inspected session owner rejects simultaneous eligible decisions rather than choosing whichever completes first. Preserve that conservative default, but move ownership into the **Trade Selection operator**, not another upstream session/group eligibility actor. Group the four target assessments by technical scope, contract/session and original source observation/publication identity. Trade Selection computes each target's candidate assessment, then resolves the same-observation set before returning canonical terminal Selection results: zero eligible candidates means no selection; exactly one can be Selected; more than one returns explained NoTrade with `ES_DAILY.SIMULTANEOUS_CONFLICT` for the affected candidates. No invented priority silently favors a long, short, morning or afternoon policy.

The candidate assessments and group-resolution evidence are immutable inputs/details within the third operator's output. Each canonical Selection result contains its target assessment plus group identity/hash, peer assessment identities and the selected/conflicting set. Do not publish a terminal Selected and later overwrite it with conflict; do not add a sixth pipeline operator. The controller only coordinates these live assessments and records failures; it does not make the economic choice. Composition and Risk still record their own dispositions for every target; conflict produces BlockedByUpstream rather than placeholder orders. A consumed Morning Bull key does not itself mean a Bull Fade key is consumed, while shared financial position/capacity remains enforced by the existing downstream boundary.

This is a bounded live coordination step, not a durable recovery queue. Do not block snapshot capture waiting for another target. Use §23.1 to identify which peer assessments are required. A target proven non-contending does not require its unrelated Selection/reporting result before another target can proceed. If a potentially contending peer remains unknown/missing or expires during failure, abandon the entry group best effort and report group-unavailable status when possible; never guess NotSelected or later execute a recovered old group. The exact finite live work budget is qualified with the existing strategy expiry; no new unmeasured timing guarantee is asserted. Durable financial arbitration, concurrent submissions across different observations, account authority and exit recovery remain deferred to portfolio risk management.

### 21.3 Extension-specific acceptance matrix

| Target | Cases required in addition to common snapshot/reporting checks |
|---|---|
| Morning Bear | Signal-time ATR 9.99/10/>10; ATR-at-DC differs from signal; half-crossing equality/gap; extension on crossing observation; missing current ATR; low ATR then improves on same wave; pressure/history unavailable without accidental pressure veto; actual-fill cash-drawdown instructions |
| Afternoon Bull Fade | Upward/bullish regime with short intent; DC before afternoon window; first extension before/at/inside/after window; fade efficiency just below/equal/above 0.50 with applicable severity/activity; explicit fallback; raw midpoint off tick and exact first qualifying short-exit tick; first extension missed then later favorable pressure |
| Afternoon Bear Extension | Fixed-15 Bear clock and downward regime; continuation efficiency just below/equal/above 0.10; correct Bear/downward historical severity; first extension at 14:59/15:00/15:45; early-window validity ending at 15:00; no boundary reset/reuse; actual-fill-minus-7.5 target representation |
| All four | Per-trigger distinct snapshots and five explanations each; no outside-window capture filtering; source/clock/context absent; target configuration disabled/missing; same-wave duplicates/concurrency; simultaneous selected intents; one target failure; state/projection rebuild without strategy replay; no false submission/exit-resilience claims |

Healthy-path lifecycle expansion covers profit and loss for each target through the same operators and existing single actor, fresh trading state and reused prepared history. Prior results remain evidence of their earlier build/scope. Compare original signal/selection/composition/fill/financial evidence and queryable snapshots/results; do not count analysis-only green rows as submitted orders. This document expands design only; no backtest/lifecycle execution is restarted.

### 21.4 Boundaries retained

Best-effort realtime evaluation, no eligibility validation during capture, immutable per-target snapshots, normal five-operator reporting, existing event-source persistence and explicit PostgreSQL projections remain mandatory design principles. Missing entries/partial records during failure remain allowed. No strategy replay or durable stale-intent backlog is added. Protection/exit rules are captured for compatibility, while guaranteed exit handling, resilient broker handoff and financial failure recovery remain unresolved responsibilities of the separate portfolio risk-manager design. No existing development code, strategy parameters, data stores or running services change through this revision.

## 22. Training/calibration inventory and legacy research boundary

| Target | Fitted/learned model used by this policy | Prepared historical input | Timing |
|---|---|---|---|
| Morning Bull | None | Monthly five-quantile guard over six preceding completed calendar months; prior-five-session Bull/upward H2 context; indicator warmup | Guard once per effective month/source identity; H2 per session; live pressure incrementally |
| Morning Bear | None | Indicator warmup/source checkpoints; no quantile guard or H2 entry veto | Per applicable indicator/source initialization; no training schedule |
| Afternoon Bull Fade | None | Prior-five-session Bull/upward H2 context; indicator warmup | Frozen prior-session context for each new session; live pressure incrementally |
| Afternoon Bear Extension | None | Prior-five-session Bear/downward H2 context; indicator warmup | Frozen prior-session context for each new session; live pressure incrementally |

Capture a per-target `PreparationManifest` in the immutable snapshot: preparation kind (QuantileCalibration/RollingStatistics/IndicatorWarmup/FixedPolicy), applicable month/session, artifact/policy/calculator identity/hash, source lineage and cutoff, sample/count/roster evidence where relevant, publication receipt, and captured availability. `LearnedModelRequired=false` for all four selected policies; this declaration does not make required calibration/indicator evidence automatically ready. Absence remains a captured fact for operator-owned decisions. History correction produces a new preparation revision for future snapshots; it never mutates a past decision or authorizes a missed entry.

Authoritative local documentation found:

- [ES Daily Four-Strategy Construction Guide v1.0](ES-Daily-Four-Strategy-Construction-Guide-v1.0.md): selected policies, monthly guard, deterministic H2 and explicit statement that HMM/older logistic entry filters are not used.
- [ES Daily Three-Strategy Actor Implementation Plan](ES-Daily-Three-Strategy-Actor-Implementation-Plan-v0.1.md): historical guard/history authority, source fences and explicit isolation from the older logistic scorer. Its upstream-acceptance/recovery architecture is historical context, superseded by this design's operator ownership and best-effort boundary.
- [ES Morning Candidate Strategies Implementation Plan](ES-Morning-Candidate-Strategies-Implementation-Plan-v0.1.md): older bullish path/VWAP **trained logistic** candidate and different bearish candidate. Do not carry those model/trailing requirements into the four selected policy identities.
- [Export-EsMorningModels.py](../../scripts/Research/Export-EsMorningModels.py): exports already fitted older logistic pipelines and reference decisions; records training window, features, preprocessing, coefficients, cutoff and hashes. The exporter explicitly does not refit. Its existence is not evidence of a current training requirement or a complete automatic training service.
- [Futures ITI HMM Research Specification](Futures-ITI-Signal-HMM-Research-Specification-v0.3-Extended-Scope.md): separate proposed probability-model research, with trading integration outside its scope. It is not an active input contract for these four strategies.

If a future strategy actually requires a learned model, its own heading must name the selected model/policy, training owner and dataset/window/labels, anti-lookahead protocol, fitting/validation procedure, artifact/schema/version/hash, refresh/effectivity and runtime dependencies/fallback. Adding one is a separate strategy change; this revision does not enable an older logistic or HMM path.

## 23. Four-strategy review closure and revision 1.0 consistency rules

The following are concrete design decisions for the later specification. They supersede the broader “wait for all four Selection results” wording and any older scope statements. They do not establish implementation compatibility, runtime performance or completed qualification.

### 23.1 Gap 1 — applicability-aware participation inside Trade Selection

Every healthy trigger still creates **four** snapshots and attempts **five decisions per target**. Arbitration participation is a Trade Selection decision over captured facts and operator results; it is never a snapshot-creation or dispatch filter. Classify each peer for the original observation as follows:

| Peer evidence at the same trigger/source cut | Participation in contention | Consequence for another otherwise eligible target |
|---|---|---|
| A recorded applicability result proves the target is outside its window/nontrading session, or captured authoritative target configuration explicitly disables it | `ExcludedKnownNotApplicable` / `ExcludedKnownDisabled`, retaining proof identity and reason | Do not wait for that target's guard, pressure, catalog, composition or failed later reporting stage. Its own pipeline still records best effort dispositions |
| A completed target assessment proves a known no-DC/no-crossing/non-bullish-or-bearish/guard/pressure rejection | `ExcludedKnownNoCandidate`, retaining the assessment | It does not contend; the target's waiting/rejection explanation remains unchanged |
| Original applicability and prerequisites are known and a completed assessment passes all relevant target entry rules | `EligibleCandidate` | Include its candidate intent in the eligible set |
| Applicability, enabled status or a necessary assessment cannot be established and the target could still contend | `PotentialContenderUnknown` | Do not infer rejection or disabled status. Complete the otherwise eligible target's Selection with an explicit group-unavailable/non-executable reason if the peer does not resolve within the live work deadline |

A missing guard is irrelevant to a target already proven out of window, but cannot exclude an in-window potential Morning Bull contender. Shared missing calendar/time is not proof that a peer is out of window. Conversely, do not require the entire pipeline or whole data block of a demonstrably non-contending peer just to establish that it cannot contend. An actual operational failure of that peer remains visible in its own recording state; it does not rewrite a proven applicability fact.

The canonical group key is `(GroupingKeyVersion=EsDailySelectionGroup.v1, environment/run namespace, EvaluationScopeId, OriginalTriggerId)`. Derive GroupId deterministically from the versioned canonical encoding of **only** that tuple. StrategyCode is omitted because the group contains the four strategy-specific evaluations of that trigger. Contract, value date/session, source epoch/ordinal, preparation/configuration identity and capture/processing timestamps are contextual evidence, not key components. Missing versus populated business metadata therefore cannot split a trigger into multiple groups; a restart or duplicate delivery uses the same key. Require participating assessments to bind the same original trigger and consistent available source context. A known conflict yields group input unavailability under the existing GroupId, not a new identity or silently ignored candidate. Unknown context remains explicit; it is never guessed into the key.

Trade Selection owns one bounded normal live resolution: no eligible candidates yields no selection; one eligible candidate and no unknown potential contender yields Selected; two or more eligible candidates yields `ES_DAILY.SIMULTANEOUS_CONFLICT`, with all eligible candidates rejected for that observation; an unknown potential contender that could change the result yields `ES_DAILY.SELECTION_GROUP_UNAVAILABLE`. Non-applicable/non-candidate targets retain their own dispositions. There is no hidden priority, controller economic decision, extra eligibility actor or sixth operator.

The existing effective workflow/source expiry bounds the live wait; do not invent a durable barrier or wait for failed services/storage to recover. At expiry, record best effort unavailable/expired decisions, abandon the entry, and process later genuine live triggers normally. The peer's eventual late result cannot overwrite a canonical result or submit the old group. Financial admission across different observations, positions and broker outcomes remains outside this arbitration contract.

Canonical Selection results follow the revision 1.0 sequence in §23.6: candidate assessment, group resolution, live one-shot consumption outcome, then terminal Selection emission. An earlier immutable candidate assessment/group candidate set is not a final Selected result. Conflict/unavailability closes an actual observed first-crossing/extension opportunity under its target rule without first recording Selected. No provisional terminal result, rollback or later same-wave retry is created.

### 23.2 Gap 2 — candidate/group evidence in events and PostgreSQL

Define these immutable values within Trade Selection:

- `SelectionCandidateAssessment`: schema/version, assessment ID/hash, target EvaluationId/StrategyCode, original trigger and source cut, snapshot ID/hash, target policy/binding identity, actual Regime/Market input results or their self-contained decision summaries and hashes, performed rule comparisons, candidate intent/direction/protection if any, applicability/participation proof, outcome/reasons and evaluation time. Include the scalar facts and actual/required/missing values needed to explain the chosen branch, not just a mutable cache key.
- `SelectionGroupEvidence`: schema/version, GroupId, technical group key/GroupingKeyVersion/hash, separately labelled contextual evidence, fixed four-target roster, each peer assessment or exclusion proof, participation state, unknown set, eligible set, resolution/selected set, policy `RejectSimultaneous.v1`, source context and live deadline/expiry explanation. An excluded peer may carry only its decisive applicability/configuration proof, not unrelated missing strategy data.

Each `EsDailyStrategyPipelineDecisionRecorded` for Trade Selection embeds the full original **own-target snapshot** as already required, its target assessment and a complete immutable `SelectionGroupEvidence` value containing the peer decision/exclusion summaries. Thus a retained canonical result explains peer inclusion/exclusion/conflict without querying a live group cache. Full original peer snapshots remain in their own snapshot-bearing events when those persist; their absence under failure is disclosed rather than falsely claimed reconstructible. The common group hash covers canonical group content, not event IDs assigned later or PostgreSQL JSON formatting.

A supporting `EsDailyStrategySelectionGroupResolved` event may record that same group value once through ordinary event sourcing. It is supporting audit evidence, not a sixth operator decision or a persistence prerequisite for returning the live result. If its append fails but a canonical Selection event commits, that event's embedded group value is sufficient to project the resolution. If nothing commits, strategy evidence can be lost under the accepted best-effort boundary. No atomic group/strategy outbox, stronger acknowledgment or recovery queue is introduced.

Extend the proposed projections:

| Read model | Revision 0.9 additions |
|---|---|
| `trade.es_daily_strategy_signal_state` | Nullable `selection_group_id`, `selection_group_sha256`, `selection_participation`, `selection_group_outcome`, `selected_in_group` and source evidence link. These are result columns; original snapshot columns remain immutable |
| `trade.es_daily_strategy_operator_decision` | For Selection, `candidate_assessment_id/hash`, `selection_group_id/hash`, participation and embedded `selection_group_evidence jsonb` or an exact immutable group-row join plus the self-contained original event reference. Checks/inputs distinguish target rules from peer/group reasons |
| **`trade.es_daily_strategy_selection_group`** | GroupId primary key; `grouping_key_version`, namespace, EvaluationScopeId and OriginalTriggerId as the unique technical group key; nullable contract/session/epoch/ordinal/source cut as **non-key evidence**; canonical hash/schema; immutable `group_evidence jsonb`; peer participation/assessments; candidate/selected sets, consumption outcomes and reasons; time/origin-event links |

Use a unique constraint on `(grouping_key_version, environment_namespace, evaluation_scope_id, original_trigger_id)` and chronological namespace/scope/trigger indexes. Nullable business metadata is never part of that unique constraint or a fallback identity. Project the group row from the first committed supporting or canonical Selection event that contains it. Within an ordinary projection transaction, insert/verify immutable group content and link the applicable operator/parent result; repeated identical evidence is idempotent, mismatching evidence is an incident and cannot overwrite the group. Actual event-stream identities/checkpoints are retained for each origin; financial-receipt projection uses its own source checkpoint rather than pretending one event ID orders unrelated streams.

A partial group/peer projection is visibly partial: nullable source-event links do not imply that absent peer stages completed. Rebuild only from committed events and embedded evidence, never by rerunning Selection or reading latest session/group state. Four parent evaluations/twenty operator records remain the normal healthy-path counts; supporting group events/rows are counted separately. Finalization requires each target's actual five records, not a fabricated extra record for group arbitration.

### 23.3 Gap 3 — explicit regime, trade, catalog and protection bindings

The following matrix is authoritative for the target-specific binding. `WaveRegimeDirection` and `TradeDirection` are distinct typed fields. Regime determines the former; Trade Selection maps the exact policy to the latter. Neither is inferred solely from the strategy name, original general ITI trend, a caller-authored Accepted flag or a generic short=Down rule.

| Target / exact selected policy | Required wave regime / clock | Trade side and signed quantity direction | Required construction/protection forms |
|---|---|---|---|
| MorningBull / ES.Daily.MorningBull.GuardedEntry.v1 | Up, bullish DC EMA stack / Bull | Buy-to-open; +quantity; Bullish trade bias | One ES future; chosen 0.15/0.25 entry; tick-rounded full-T trail anchored to actual fill; native upward-extension normal profit exit. The strictly-above-DC+T signal protection reference is separately labelled, not substituted as a fixed exit |
| MorningBear / ES.Daily.MorningBear.ATR10.Drawdown2000.v1 | Down, bearish DC EMA stack / Bear | Sell-to-open; −quantity; Bearish trade bias | One ES future; DC−7.5 crossing; signal ATR >=10; $2,000 actual-fill/cash-high-water drawdown including declared costs; no fixed profit-price target; native downward-extension normal exit |
| AfternoonBullFade / ES.Daily.AfternoonBull.ExtensionFade.v1 | **Up**, bullish DC EMA stack / Bull | **Sell-to-open; −quantity; Bearish trade bias** | One ES future; first upward extension; logical midpoint target plus explicit downward tick translation for the short comparison (§19.3); full-T actual-fill trail |
| AfternoonBearExtension / ES.Daily.AfternoonBear.ExtensionShort.v1 | Down, bearish DC EMA stack / Bear | Sell-to-open; −quantity; Bearish trade bias | One ES future; first downward extension; fixed 15-point trail; `ActualShortFillMinus7.5Points` target rule, with target value absent until actual fill |

The pinned strategy bundle supplies exact strategy/deployment/variant/product/composition/risk identities, content hashes and capability versions. Preserve the current `ts-direction-es-daily-v1` mapping identity only if its qualified content actually supports this matrix; changing semantic content requires an explicit new version, never reuse of a hash/version with changed meaning. Each catalog variant declares its allowed **wave regime** independently of its order bias. Fund permissions still independently authorize the resulting Buy/Sell direction, underlying ES, Futures asset type, scope and maximum quantity. Supporting Bull Fade does not grant all bearish variants permission to trade every upward regime.

Trade Selection consumes the Regime result and exact policy mapping once; it does not need a previously accepted session decision to override generic direction logic. Generic old quarter-threshold continuation rules, the old logistic scorer and unrelated option/VX policy checks cannot be applied to these exact policy identities. Unknown/mismatched bindings result in an explained ConfigurationUnavailable/incompatible-capability result on the active path, with no fallback to an older strategy or default direction.

Composition must explicitly support the form declared above, preserve raw versus executable prices, and reject unsupported forms with `OC.PROTECTION_POLICY_UNSUPPORTED` or a precise versioned equivalent. It cannot invent a fill for Bear Extension, convert a native-extension rule to a fixed target, or round a midpoint under an unrecorded default. All four remain at the current one-contract maximum; quantity/risk policy cannot be widened implicitly by these mappings.

Require compatibility evidence from the actual effective catalog payloads/builders and current execution path, not only a hardcoded table or mocked successful intent. The specification will provide the concrete schema field names, publication/migration rules and acceptance fixtures. Durable broker handoff and exit-condition survival remain deferred to portfolio risk management; this matrix defines strategy intent/compatibility only.

### 23.4 Gap 4 — concrete preparation owners, scheduling and first use

Introduce a **logical application preparation coordinator**, proposed name `EsDailyStrategyPreparationCoordinator`, hosted by normal application startup/session scheduling independently of strategy entry activation and account/broker readiness. This is a future design role, not a claim that the class or its timer exists today. It orchestrates existing source-owning services; it does not calculate eligibility or run ITI workflows.

| Preparation / concrete owner boundary | Normal invocation and output |
|---|---|
| Contract/calendar/policy | Existing instrument/calendar owners and reference parameter publication; coordinator resolves authorized target policy recipes/effective assignment into immutable prepared views on startup and publication/session changes |
| Ordered historical session summaries | Existing archive/history preparation and `EsDailyStrategyHistoryCommandActor` acceptance/completion path; after a session's genuine source completion, publish an eligible/excluded/zero-wave summary with its original source/lineage fence |
| Monthly Morning Bull quantiles | `EsDailyStrategyHistoryCommandActor` through `CalculateEsDailyGuardCommand`/`CalculateEsDailyGuard`; coordinator requests the exact forecast month and expected prior-six-month calendar roster, then existing reference publication owners publish the immutable calibration manifest |
| Daily H2 context | Existing history calculations/`EsDailyPressureHistoryContext` over committed summaries; coordinator selects the exact five prior eligible-session roster and publishes separate Bull/upward and Bear/downward manifests for the next session |
| Indicator seeds and live observations | Existing market-data/indicator source owners; coordinator requests/observes readiness and source checkpoints. Indicator production remains independent of successful strategy selection |
| Four-target prepared-data cache | Coordinator publishes immutable target-specific views/manifests/statuses for local snapshot capture; snapshot builder copies available values without waiting or invoking preparation |

Current `EsDailySessionCoordinator`/`EsDailyDeploymentEffects` contain useful month-renewal, guard calculation and reference-publication integration. Reuse their normal owner commands and authority checks, but move preparation orchestration out of any inline ITI-dependent eligibility/activation path. Their existing enabled-assignment/guard readiness gates cannot become a prerequisite for the reporting pipeline or the other three strategies. This seam is a planned compatibility change for the specification, not a permission bypass or an implemented fix.

**Invocation schedule:** on normal startup, establish the technical reporting scopes/four-target roster immediately and capture preparation status as Unprepared/Preparing/Ready/Unavailable; start preparation asynchronously. On each calendar-derived next-session transition, request that session's exact history/context and calendar/instrument views. After source completion for the preceding session, update history and prepare the next H2 context. At a forecast-month transition, when the complete expected preceding-six-calendar-month roster is available, calculate/publish that month's guard. Prepare ahead of the first relevant entry window where sources permit; starting late or missing preparation never prevents snapshots or causes trading to wait for a missed signal.

Use deterministic preparation operation identity `(scope/root, source lineage, target month/session, calculator/schema version, expected roster/fence)` and reuse matching immutable content. Do not rebuild six months for each start/test, fit on every ITI signal or download history from an operator. Explicit preparation may materialize historical facts without creating trades; that is distinct from prohibited realtime strategy replay. Its ordinary command idempotency does not create an executable old-signal queue.

**Publication/first-use boundary:** the prepared recipe/policy binding identifies authorized source lineage, algorithm and required month/session/roster. A Ready manifest carries its immutable ID/hash, calculation/publication receipt, source maximum time, sample/count/roster evidence and target effectivity. A snapshot can use it only after that normal publication is available, copying its actual identity/time; all contextual validation remains with the owning operator. The cache may carry an incomplete/unavailable manifest, which is copied just as honestly.

Freeze the first complete eligible H2 roster/statistics for a session against its prior-session cutoff; current-session outcomes cannot enter it. If complete preparation arrives late, later **new live** triggers may use that first Ready manifest for the originally declared roster/month, while earlier snapshots retain their absence and are not reevaluated. Once Ready/pinned, a corrected history or recalculated calibration is a new immutable revision effective for a future qualified session by default, never an in-place replacement of current/past evidence. A policy/assignment change requires the existing explicit publication/activation rules; preparation completion alone cannot silently repin an active trading assignment.

The specification must separate immutable policy/recipe binding from its authorized prepared-data manifest where the current bundle couples them. This permits a late original preparation result without inventing policy values or replacing a session assignment. If the existing publication contract cannot express that distinction, make the seam an explicit implementation dependency; do not weaken authority or block snapshot reporting. Morning Bear has no guard/H2 entry dependency; each target reads only its own preparation manifests. No old calibration from the wrong month or convenient shortened H2 roster is substituted for missing expected data.

### 23.5 Closure and required evidence

| Remaining review gap | Revision 0.9 resolution | Required later proof |
|---|---|---|
| Irrelevant versus unknown peer participation | §23.1: decisive applicability/exclusion proof removes unrelated dependencies; unknown potential contender is explicit | Valid target with an out-of-window peer's missing guard/reporting fault; unknown applicability; zero/one/multiple eligible candidates |
| Group/peer persistence | §23.2: self-contained assessment/evidence in canonical Selection events, generic supporting event and explicit group projection/links | Query/rebuild reasons without mutable caches; missing supporting append but committed Selection; duplicate/conflicting evidence; no extra canonical operator counted |
| Direction/catalog compatibility | §23.3: exact four-policy wave/side/protection matrix with independent permissions and versioned capabilities | Up-wave/short Bull Fade accepted only by its exact binding; unsupported fill-bound target/midpoint/native-exit forms rejected explicitly; no legacy fallback |
| Preparation ownership/refresh/first use | §23.4: background coordinator and source owners, month/session schedule, immutable publication and late-ready/correction rules | Startup mid-session, month/contract roll, missing/zero-wave history, late manifest, correction after Ready, cache reuse and no replay of earlier triggers |

All four gaps now have design dispositions. They remain **unimplemented and unverified**; source-schema compatibility, actual DDL/migration, publication integration, timing and acceptance tests belong to the next specification/implementation work. None introduces stronger strategy recovery, financial resilience or exit guarantees.

### 23.6 Revision 1.0: definitive selection sequence and group identity

Apply the following sequence to all four targets, including the Morning Bull worked example:

1. **Candidate assessment:** evaluate the target rules over the original snapshot/prerequisite results. Record candidate eligibility or exclusion/waiting/unavailability as immutable assessment evidence. Passing this step is not Selected, does not return an executable intent and does not mark the wave Selected.
2. **Group resolution:** Trade Selection applies §23.1 to the fixed technical group. Produce the eligible/unknown/excluded sets and a proposed sole winner, conflict, no-candidate or unavailable outcome. A proposed winner is not yet a terminal Selection decision. The controller does not choose the winner and the live wave section is not held while waiting for peers.
3. **Live consumption outcome:** apply each target's one-shot rules in the short existing single-writer/compare-and-mark section. A sole group winner whose wave remains free records Selected consumption. A conflict, unavailable group, pressure/guard rejection or missed actual crossing records the corresponding closed/rejected/missed outcome where that target's rules require consumption. Known waiting/non-applicable paths do not consume merely because evaluation occurred. If another live evaluation already consumed the proposed winner's wave, record OpportunityConsumed and return no selected intent; do not undo any earlier result, promote another candidate or rerun the old crossing.
4. **Canonical result:** finalize immutable group evidence with the assessment/resolution and actual consumption outcomes, compute its content hash, and emit each target's terminal Selection decision/explanation. Only a surviving sole winner returns Selected and a snapshot-bound intent. Persist results/receipts through ordinary event sourcing as available; this step adds no new durable commit gate, outbox or recovery promise. Composition receives only canonical outcomes and never a provisional winner.

The supporting group event and projected group row use this finalized evidence, not an earlier proposed set that would need overwriting. Keep `eligible_candidate_set`, `proposed_winner`, `consumption_outcomes` and final `selected_set` explicitly distinguishable. Live race/failure may cause a missed entry or missing audit append under best effort; it must not produce a rewritten canonical Selected, replayed entry or claimed financial outcome. A known closed crossing remains one-shot under the existing per-target rules.

Group identity and group content identity are different:

- **GroupId/key:** deterministic from `EsDailySelectionGroup.v1`, environment/run namespace, technical EvaluationScopeId and original trigger UUID only. It is stable with absent metadata, duplicate delivery, restart and later preparation/configuration changes. All four target evaluations of that trigger use this same GroupId.
- **Context evidence:** exact captured contract/session/source epoch/ordinal, snapshot hashes and timing facts, each with available/missing/conflicting status. These are compared inside Selection where needed; they are never appended to the identity tuple or used to allocate another group when they become known.
- **Group content hash:** canonical versioned encoding of the finalized immutable evidence, including participation and consumption outcomes. It is independent of PostgreSQL JSON formatting and event IDs assigned later. A different payload under the same GroupId is a best-effort recorded conflict, not a second valid group or permission to overwrite original evidence.

For a conflicting/unknown source context, preserve the stable GroupId and explain unavailability using §23.1. Do not mutate a committed group's metadata if some later observation supplies a missing field; future genuine triggers have their own identities. Audit/SQL joins use the technical key/GroupId, while business columns remain nullable query filters.

Required specification fixtures: two otherwise eligible peers produce conflict without any earlier canonical Selected; an unknown potential contender produces group-unavailable while applying the correct one-shot outcome; two live groups compete for the same wave and only a successful compare-and-mark returns Selected; late/duplicate results do not overwrite terminal evidence; the same technical trigger with absent versus populated/conflicting contract/session/ordinal still resolves to one GroupId; distinct original triggers and distinct namespaces/scopes resolve to different groups. Validate these in later isolated qualification only; no tests have been run by this revision.

Both final review clarifications now have explicit design dispositions. The implementation/schema/serialization/performance work and its evidence remain pending for the specification and implementation phases. Best-effort realtime processing, immutable captured snapshots, no strategy replay and deferred broker/exit resilience remain unchanged.

## 24. Future research TODO — ML-assisted calibration

**TODO ML-CAL-01 — research only; not a prerequisite for the four-strategy specification, baseline backtesting or realtime startup.** Keep the current deterministic policy/calibration baseline unchanged while completing the application harness. No model is trained, fitted, selected or enabled by this document.

After the baseline harness is qualified, compare Morning Bull's existing six-month quantile guard with simple statistical calibration refinements and a small interpretable learned candidate, using the same available-at-decision snapshot features. A first research question is whether a candidate improves the choice between Skip, 0.15T and 0.25T. Reuse the older logistic research as a candidate/reference only; its existence is not evidence of superiority or current applicability. HMM exploration remains separate and is not the default first step.

Research requirements:

- Define the candidate's features, opportunity universe, labels and counterfactual exit/cost protocol before measuring results. Account for rejected/missed opportunities and overlapping wave outcomes; do not train only on the live trades the baseline happened to accept.
- Train on earlier periods, validate/tune on later separate periods, and reserve untouched forward test periods. Exclude overlapping outcomes across boundaries and all future information; keep data coverage and limited sample counts explicit.
- Compare against the unchanged guard under identical execution/cost assumptions using net results, drawdown, missed profitable trades, stability across months/regimes and prediction quality where appropriate. A few passing happy lifecycles do not establish economic improvement.
- Distinguish strategy-cutoff calibration from probability calibration. If a model emits probabilities, any probability calibrator uses data separate from model fitting and is evaluated on unseen periods.
- Retain experiment/version/dataset/feature/label hashes, training windows, all tried candidates, validation/test separation and artifact provenance. Avoid selecting a result by repeatedly inspecting the same test period.
- Adoption requires a separate reviewed policy/configuration version and independently qualified out-of-sample evidence. Train offline and publish a frozen artifact; any future runtime inference input/version/output must appear in snapshot/decision evidence. No training or adaptive refit inside the ITI pipeline and no strategy replay dependency.

Research deliverable: a reproducible comparison report and an explicit adopt/reject/defer recommendation. “No reliable improvement” is a valid result. Until adoption is separately approved, all four strategies continue to declare `LearnedModelRequired=false`; missing ML artifacts cannot block capture or evaluation. Future adoption does not transfer broker/exit resilience into the strategy.

## 25. P&L skewness: shared interpretation and reporting

Skewness measures distribution asymmetry; a longer left tail is negative skew and a longer right tail is positive skew. It is not the same as market direction, win rate, expected return, volatility or a maximum-loss guarantee. See [NIST: skewness and kurtosis](https://www.itl.nist.gov/div898/handbook/eda/section3/eda35b.htm) and [CFA Institute: describing return distributions](https://www.cfainstitute.org/sites/default/files/-/media/documents/book/curriculum-update/2021-member-guide-refresher-readings.PDF). The four strategy headings describe plausible mechanisms from their entry/exit geometry, not measured skewness or forecasts.

Research/Application result reporting must distinguish realized **net trade P&L**, daily marked-to-market returns/P&L, and intermediate excursions. State the distribution, units, one-contract versus risk-normalized basis, source mode, fees/slippage convention, dates, sample count and estimator. Report skewness only with adequate observations and nonzero variance; undefined/too-small samples are NotEstimable, not zero. A controlled profit/loss happy-case matrix cannot establish an empirical strategy P&L distribution.

Alongside skew, report gross/net P&L, average/median win and loss, win rate, worst trades, loss quantiles, a defined tail-loss/expected-shortfall statistic, maximum equity drawdown, adverse/favorable excursion, peak giveback, stop overrun and exit reasons. Pin estimator/tail-level/marking conventions in the later specification; retain legacy definitions rather than silently recomputing expected research aggregates with new formulas. Separate costs embedded in fills from costs subtracted separately. Zero-trade days belong in a declared daily-series analysis, not as fabricated zero-P&L trades.

Compare by target, data resolution/lineage, period and declared parameter/execution variant. The four strategies all trade ES and share capacity; adding their independent one-contract simulations does not establish the performance or diversification of the shared-capacity portfolio. Skew and tail diagnostics inform the later portfolio risk-manager design; this revision changes no sizing, entry filter, stop or exit-resilience contract. Historical skew available only after an interval closes must not enter an earlier decision snapshot as future knowledge.

## 26. Research Backtesting — preserve legacy evidence and compare the redesign

### 26.1 Goal, legacy status and inventory

Preserve the current research datasets, code/configuration identities, detector/indicator/calibration conventions and saved outcomes as **Legacy Research**. Reproduce their results as closely as their source coverage and frozen semantics permit; never overwrite expected research output to make the redesigned implementation pass. New outputs belong to a new run/version namespace, with explicit comparison to the selected legacy reference.

Existing relevant components:

- [Prepare-EsDailyResearchInputs.py](../../scripts/Research/Prepare-EsDailyResearchInputs.py): declared calibration/scored dates, source resolution/lineage and historical execution/cost inputs.
- [EsDailyParity.Runner](../../research/EsDailyParity.Runner/Program.cs) and [Archive.cs](../../research/EsDailyParity.Runner/Archive.cs): existing offline actor-calculation compatibility path and source/history/calibration reader. This runs calculation/monitoring replay; it is not proof of emulator orders or new snapshot workflow parity.
- [Verify-EsDailyResearchParity.py](../../scripts/Research/Verify-EsDailyResearchParity.py) and [Verify-EsDailyCSharpParity.py](../../scripts/Research/Verify-EsDailyCSharpParity.py): saved trade/aggregate comparison and original-source provenance.
- [Three-strategy implementation verification](ES-Daily-Three-Strategy-Implementation-Verification-2026-12-05.md): historical report of 530 bar trades, 355 raw-tick trades and 756 partitions. Those are prior reported results, not tests rerun for this design and not four-strategy application acceptance.
- [Morning Bear verification](ES-Daily-MorningBear-Implementation-Verification-2026-12-11.md): separate fourth-policy evidence, including twelve saved drawdown examples; that does not establish complete all-period four-strategy research parity.

This documentation update captured a [partial legacy reference inventory](backtesting-inventories/es-daily-legacy-research-reference-inventory-v1.json) with hashes for the existing saved three-family trade/monthly/annual references, source plans/folds and comparison/export scripts. Original files were read only. This is **not** a complete immutable archive: all referenced raw/bar files, calendars, warmups, fitted/calibration inputs, binaries and transitive dependencies still require inventory/preservation. Morning Bear's complete historical reference coverage is not certified by this inventory. Do not equate a successful partial hash inventory with a fully recoverable legacy baseline.

### 26.2 Required implementation changes

1. **Create a named legacy baseline manifest** before modifying research execution: exact available source files/hashes, contract/session/calendar definitions, raw versus bar coverage, warmup and hybrid source lineage, original policy/guard/filter versions, research code/binaries, calibration windows and allowed tolerances. Preserve absent/unavailable inputs as known gaps; do not purchase, regenerate or replace them implicitly.
2. **Separate compatibility and redesigned runs.** Keep the old research calculation route/results identifiable. A `LegacyResearchCompatibility` run uses the pinned old assumptions; a new `SnapshotWorkflowResearchComparison` run supplies causally prepared inputs to the redesigned shared C# workflow. A necessary difference in trigger coverage or policy semantics is a declared comparison difference, not quietly normalized away.
3. **Generate source-backed decision inputs independently of expected results.** Historical market/reference/preparation data builds snapshot sequences through the same snapshot assembly contract or a qualified deterministic historical adapter. Expected trades/P&L are assertions only; never import them as Accepted flags, selected winners, actual fills or source-validity proofs.
4. **Preserve chronological and source semantics.** Keep original nanosecond order, detector initialization/asymmetry/locked thresholds, first crossings/extensions, bar availability, RTH/shortened sessions, guard training cutoffs, H2 prior-session fences, one-contract capacity and simultaneous-candidate rules. Do not compare bar-derived and raw-tick results as if they were identical observations.
5. **Use the shared C# decision implementation for the new comparison.** Snapshot-driven evaluation owns classification/market/selection/composition/risk decisions. Research-specific simulated execution remains an explicit adapter with its pinned assumptions; the harness must not maintain a second hidden eligibility algorithm to obtain a match. Existing research calculations can remain as the frozen independent reference, not the new production implementation.
6. **Compare at the earliest meaningful divergence:** source/trigger identity → snapshot inputs → per-operator decisions → selected opportunity → simulated entry/exit → cost/accounting convention → monthly/annual and distribution metrics. Emit missing/extra trades and exact field differences with their source and rule identities, rather than only a matching total P&L.
7. **Retain a difference ledger.** Exact equality is the goal for discrete signal/trade identities, source times and tick prices under identical inputs/semantics. Numerical indicator/aggregate tolerances must be explicitly justified and pinned, never widened to conceal a changed trade. Separately identify unavoidable coverage differences, corrected defects, intentionally changed workflow semantics and execution/cost differences. “As close as possible” means explained residual differences, not an arbitrary success percentage.
8. **Extend independent coverage for Morning Bear.** Inventory its actual datasets/trades/labels before claiming full parity. An absent baseline yields NotQualifiedForThatScope; twelve matching drawdown examples or a synthetic happy test cannot substitute for a full historical corpus.

Research data preservation does not freeze the future strategy architecture forever. It freezes what was observed and the assumptions producing it. A deliberate redesign difference may be accepted through review, but creates a new baseline identity and retains the original evidence/delta report. Offline historical replay here is an explicit research/test activity, not operational replay of missed live entries.

### 26.3 Research acceptance and outputs

Produce a legacy-input/reference inventory; a coverage matrix by strategy/mode/period; new snapshot/decision/trade results; first-divergence reports; matched and unmatched trade counts; original versus new gross/cost/net and period aggregates; skew/tail diagnostics under declared definitions; and a signed-off difference ledger in the ordinary review sense, without claiming approval automatically. Preserve source hashes, code/configuration identities and actual tolerances with every report. Do not overwrite or delete the original research artifacts. No research run or reference export is executed by this document.

### 26.4 Legacy input coverage and modeled evidence

Before a research comparison is qualified, map every required snapshot field to retained source evidence, a causally derived value, an explicitly modeled input, or an explicit absence. Record field-level lineage, source coverage, derivation/model version and policy relevance. In particular, raw trades or second bars do not by themselves prove historical bid/ask/depth, feed-health status, event-calendar coverage or financial-account authority.

Unavailable evidence stays unavailable in the immutable snapshot; it does not block capture or become a fabricated Ready/Clear/Accepted value. The owning operator records its normal decision. A known historical-data limitation is reported as such, rather than presented as proof that the legacy strategy rejected that opportunity. Synthetic/model assumptions must be independently specified before comparison, never derived from expected trades or P&L.

A modeled research run has a named assumption profile and separately reports affected decisions/trades. It may qualify the stated model scope, but cannot establish observed-market or production-policy parity for missing evidence. A legacy-policy variant is explicitly named and cannot be reported as the current Development policy. Report coverage and comparison qualification separately: a legitimate NoTrade on available inputs is not the same as an unqualified comparison caused by missing inputs. Preserve the untouched legacy reproduction alongside every redesigned or modeled comparison.

### 26.5 Opportunity matching and comparison verdicts

Use a versioned canonical economic opportunity key independent of new run IDs, workflow/transport IDs, actual fill times and execution prices. Its specified encoding binds the source dataset/lineage, contract/session, strategy policy, detector clock and wave/DC identity, and original trigger or first-crossing/extension observation at its original precision. Preserve separate technical evaluation/group keys. Match redesigned records to retained legacy identities through an auditable mapping; do not assume a new workflow ID equals an old OfferId or use a changed fill time as the opportunity identity. Missing source identity makes the match ambiguous/unqualified; do not guess a nearest trade. Detect duplicate keys rather than silently overwriting records.

Compare in layers: source/input coverage; opportunity and five-operator decisions; order/protection instructions; execution/fills; costs/accounting; aggregate P&L/distribution. Exact strategy parity requires identical economic inputs and policy semantics. A matched decision with a different emulator bid/ask fill remains a matched opportunity, with an execution difference; matching final P&L cannot erase a decision difference. Different detector/trigger semantics remain a declared source/decision difference, not a forced key match.

For each layer report ExactMatch, WithinPinnedNumericalTolerance, ExplainedDifference, UnexplainedMismatch, or NotQualifiedForScope, with reason and evidence. ExplainedDifference is not an exact-parity pass. A modeled/policy-different or incomplete scope cannot receive an unqualified production-parity verdict. Scope qualification and accepted differences require explicit review; preserve the original expected results and never widen tolerances or regenerate expectations to obtain a pass.

## 27. Application Backtesting — direct immutable-snapshot workflow execution

### 27.1 Objective and common C# execution contract

The primary application strategy-test path becomes:

`Immutable case inputs → strategy snapshot(s) → same five C# workflow operators → ordinary decision events/PostgreSQL results`

Live market feeds are **not dependencies of strategy decisions**. The snapshot contains every required economic observation, calibrated context and resolved strategy setting. The operators may use their explicit prior result chain, group evidence and versioned live/test opportunity-consumption context as already designed; those inputs are captured/recorded, never hidden latest reads. Source/context production remains separate. Shared state-coordination and financial effects are explicit runtime responsibilities, not secret market-data inputs.

Proposed shared entry contract: `EvaluateEsDailyStrategySnapshotCommand` (draft name) carries the complete immutable target snapshot, evaluation/trigger identity, source provenance, logical/physical time metadata and explicit result/group context. Live routing calls it after snapshot capture; an isolated backtest calls the **same entry** with a recorded or authored snapshot. Do not route the backtest through an already Accepted session decision, inject a completed stage result, or call only an isolated calculator while claiming five-operator application coverage.

The shared C# implementation must support this entry and snapshot-read interface in Development before its backtest results count as implementation parity. The current C# session eligibility/preparation/read paths need the changes already identified in this design; a harness-only alternate strategy is not sufficient. Preserve the current accepted binaries/DR1 as frozen evidence and qualify a new candidate/reference for the shared redesign. This document makes no source change.

### 27.2 Snapshot-only economic data and parameter-set treatment

| Dependency | Proposed decision-path contract |
|---|---|
| Regime/Market inputs | Read the captured target snapshot only; no live cache, provider subscription, “latest quote/ATR,” hidden calendar download or session-head lookup |
| Guard/H2/history | Snapshot scalars plus exact retained immutable prepared-data manifests. No per-case six-month rebuild or operator-triggered history preparation |
| Operator settings | `ResolvedStrategyConfiguration` within the snapshot: target rules, market/readiness/freshness settings, guard/filter settings/applicability, direction/catalog/construction/protection forms, pricing/cost and risk policy inputs with exact versions/content hashes |
| Catalog/assignment | Complete resolved immutable definitions/capabilities and relevant authority observations in the case/snapshot, plus separately qualified real financial authority for actual effects |
| Opportunity/group coordination | Explicit same-trigger snapshot group and recorded per-wave consumption context; same shared rules in live and backtest; no hidden historical session admission |
| Runtime orchestration | Scheduling, resource isolation, event sourcing, cancellation and observation are harness/runtime concerns; they cannot change economic eligibility |

**Decision:** separate per-operator parameter dataset lookups are unnecessary at evaluation time when their required values are fully captured. Existing parameter datasets/publication services may remain as authoring, validation and versioned preparation authorities outside the workflow. The live snapshot builder and case preparation resolve them once into the same data shape. Removing storage/publication infrastructure is not required to simplify the decision path.

Audit every operator's transitive dependencies. If a field/profile is not in the snapshot or an explicitly declared result/context input, add it to the input contract or remove the unsupported rule through review; do not silently satisfy it with a live service. Financial authority/ownership cannot be granted merely by a snapshot boolean or authored permission value. Existing broker/account/grant owners still establish actual isolated execution authority and may reject mismatches.

### 27.3 Required changes to the existing application harness

1. **Add a strategy-workflow snapshot profile** to the existing controller/worker/run host, retaining run identity, cancellation, fresh-state isolation, originals collection, prepared-data reuse and cleanup. Do not build another independent backtest control system.
2. **Remove market-source startup as a prerequisite for this profile.** Do not require the native market-data host, ES/VX subscription recovery, all unrelated analytics, six-month history bootstrap or live calendar/provider readiness just to invoke a supplied strategy snapshot. Register the same shared workflow actors/evaluators and the event/persistence/financial services actually exercised by the selected test scope.
3. **Bind each operator to the common snapshot interface**, replacing current stage-time reads such as Market Condition's latest snapshot capture and opening preparation's accepted-decision requirement. Refactor shared C# boundaries and qualify their Development path; do not introduce test-only approvals, policy relaxations or fake readiness.
4. **Supply immutable cases:** snapshot(s), initial coordination state, resolved configuration, provenance, expected outcomes/assertions, execution scenario if needed, deterministic time/order, exact source/manifests and supported dependency versions. A case may intentionally include absent/stale/invalid inputs and must get the same operator explanations as Development.
5. **Author or capture data without impersonating live authority.** Label Recorded versus SyntheticControlled, preserve genuine source references, and use explicit backtest-owned provenance/adapters. Do not invent positive event-log IDs or producer receipts to bypass the old verifier. The new shared input/owner contracts must support qualified supplied snapshots with clearly identified origin, while keeping real broker/financial scope isolated.
6. **Invoke the real workflow entry for each case/trigger**, all four strategy projections when testing the portfolio target set, and record actual five-stage outcomes plus group evidence. Use the shared sequence/consumption logic. Expected results never choose the strategy or force an outcome.
7. **Separate case preparation from timed execution.** Reuse content-addressed calibration/definitions/snapshot fixtures; instantiate fresh mutable trading/coordination/financial identities per lifecycle run. Do not copy a prior run's positions, consumed opportunities or journals into a purported fresh test.
8. **Keep infrastructure observable.** Persist the actual snapshot-bearing decision events and PostgreSQL projections through their normal shared code. Batch only within existing event-order/commit guarantees; no direct insertion of expected trade/fill/ledger rows. Measure actual source/SQL/message/timer activity to prove unused services are absent rather than merely quiet.
9. **Reuse the same UI/result publication semantics** for workflow rows, explanatory states and appended status messages. Optional ES/VX charts/Market Outlook need separately supplied display observations if the case claims that UI coverage. Snapshot workflow success alone is not proof of full market-feed/analytics/UI parity.
10. **Keep a separate feed-integration profile** for source/indicator/clock/snapshot-builder/MarketOutlook qualification. The lightweight supplied-snapshot profile isolates workflow correctness; it does not eliminate the need to test that Development builds correct snapshots from genuine feeds. Neither profile replaces financial resilience/exit-recovery qualification.

The existing [backtesting parity design](Application-Backtesting-Data-Driven-Development-Parity-Design-v1.md), specification and work-package plan describe broader full-application startup/adapter coverage. Before implementation, reconcile those documents to this named snapshot profile and its separate integration coverage. Preserve completed infrastructure/source evidence and unfinished qualifications honestly; do not relabel a lightweight profile as a completed full-application acceptance run or silently discard the prior work.

### 27.4 Direct workflow cases versus full open/close lifecycles

| Test scope | Supplied data and actual execution | What it proves |
|---|---|---|
| Snapshot workflow decision case | One same-trigger group of immutable target snapshots, explicit context/time and assertions; execute the actual five operators and event/projection path | Applicability, readiness/guard/filter decisions, grouping, candidate construction and risk assessment under those inputs |
| Stateful strategy sequence | Ordered immutable snapshot groups plus prior recorded decisions/consumption, logical time and fresh run identity | Crossing/extension precedence, same-wave suppression, inter-trigger state coordination and correct explanations |
| Application trade lifecycle | The same opening workflow plus fresh real isolated financial authority, emulator execution inputs, actual fills and subsequent position-observation snapshots/clock events through shared monitoring/exit code | Real application open/close orders, fills, positions, fees, journals and reconciliation under the controlled scenario |
| Feed-to-snapshot integration | Genuine/historical/authored source streams through the qualified source/indicator/builder path, then the same workflow entry | Correct source-derived snapshots and boundary/clock behavior, separately from supplied-snapshot operator correctness |

A single opening snapshot cannot contain future market prices, actual fills, future native extensions or profit/loss. Full lifecycle cases therefore supply an independent scenario sequence: executable bid/ask/depth and timestamps, broker fill/latency/fee/slippage behavior, later prices, native extension facts generated/qualified under the declared detector policy, session-clock/flatten observations and actual fill-bound position/protection context. A shared snapshot/observation adapter feeds the existing execution/monitoring interfaces; no live data feed is needed. Do not directly declare an exit reason, realized P&L or desired closing fill as a strategy result.

Logical time advances causally through supplied observations and actual completed workflow/financial effects. Freeze the historical input meaning, not wall-clock elapsed duration. The lifecycle runner must not advance past an opening/fill handoff before the normal owners establish the required position/protection evidence. The approved one-contract funding/strategy risk policies remain explicit case data; actual isolated ledger/grant/broker state must agree with their authority references. A case cannot authorize a live account or create a second financial implementation.

Run namespace, broker route and credentials remain isolated from Development/production; no public market or paid provider access is necessary for the snapshot profile. Credentials/secrets do not belong in a snapshot or collected case artifact. The financial single actor and emulator perform real application effects in that namespace, not fabricated database state. Stop/reset behavior retains the existing owned-resource safeguards.

### 27.5 Performance objectives and required evidence

Expected savings come from removing unnecessary feed/analytics startup, repeated data/configuration resolution, repeated history/bootstrap work and physical replay pacing for workflow-only cases. This is a hypothesis to benchmark, not a promised time improvement. Preserve genuinely required event persistence, canonical result ordering and financial checks.

Report separate timings for fixture/preparation lookup, isolated mutable-state setup, workflow execution per trigger/operator, group resolution, event/SQL projection, emulator/fill/monitoring steps, reconciliation, UI publication and shutdown. Report SQL/query/transaction/message counts, snapshot bytes/retained manifests, calculations performed, prepared-data hits/misses and idle waits. A fast supplied-snapshot case does not prove fast historical tick ingestion or live feed startup.

Acceptance requires unchanged shared C# operator identities between Development and the snapshot profile; no strategy-economic live data or per-operator parameter fetches; five real explained decisions per target on healthy cases; exact immutable input identity; repeated runs with reused preparation/fresh state; correct deliberately missing-data/NoTrade outcomes; normal persisted events/query projections; complete profit/loss lifecycles for all four under controlled execution; and independent source-to-snapshot integration coverage. No measured run time or full-lifecycle pass is claimed by this revision.

### 27.6 Evidence and enforcement for the same C# workflow

Capture a qualification manifest for Development and the snapshot profile: shared entry contract, all five operator/evaluator implementation types and assembly content hashes, relevant dependency/binding identities, resolved strategy-policy/configuration content hashes, and explicitly allowed infrastructure differences. The decision path and policies must match. A matching DLL alone is insufficient when environment flags, alternate dependency registrations or test configuration can select different economic behavior. Explicitly named legacy/model profiles are comparisons, not evidence of unchanged Development policy.

Define the allowed dependency boundary by role. Economic decision inputs come only from the immutable target snapshot and declared prior-result/group/consumption context. Event persistence, result projections, orchestration and actual financial authority/emulator access remain available through their existing contracts; a snapshot cannot substitute for authoritative financial state. Identify and qualify monitoring/exit dependencies separately for lifecycle scope.

The snapshot profile must deny and record attempted undeclared strategy-economic reads, including live providers, mutable latest caches, session-head lookups and operator parameter/history fetches. Use restricted dependency bindings and access auditing; an attempted forbidden read fails qualification even if cached data happens to equal the fixture. Qualification evidence includes missing-input cases proving there is no fallback fetch, shared-binding/policy identity checks, and ordinary persisted five-operator outcomes. Retain source-to-snapshot integration qualification separately. This defines future implementation and focused checks; none are executed by this revision.

### 27.7 Scenario and physical clock domains

Retain truthful original exchange/source, availability and receive/capture timestamps. A historical scenario uses an explicit versioned mapping to its isolated execution timeline; record both domains and the mapping. Never rewrite original evidence to look current. Strategy windows and source/cohort freshness use the declared causal scenario cut in historical execution; actual live evaluation continues to use real event/receive evidence and physical live expiry.

Define an owner/clock table in the specification for entry expiry, group/stage deadlines, financial grant/reservation lifetime, broker/fill timestamps, protection/monitoring/session flatten timers and projection/shutdown waits. Historical execution uses the shared clock abstraction and approved mapping for scenario-semantic deadlines, including financial owners that support that contract. Real elapsed watchdogs, cancellation and infrastructure I/O timeouts use a monotonic physical clock so a frozen scenario cannot hang the runner. Ordinary live financial expiry protections remain enabled. If an existing owner cannot support the declared isolated timeline, record a compatibility blocker; do not bypass validation, extend authority silently or use a backtest-only strategy branch.

Advance scenario time only after the declared causal handoff/barrier completes, including actual position/protection establishment where required. Specify deterministic ordering for equal-time source/timer events, terminal evidence/barriers for asynchronous effects, and bounded end-of-scenario draining. Emit a precise timeout/incomplete result when those conditions are not met; never manufacture a fill/close, advance until a desired result appears or report an incomplete lifecycle as passed. Persist scenario and physical timings separately for reproducibility and performance analysis.

These clock rules apply only to explicit isolated research/test execution. They introduce no production strategy replay, restart completion service or durable stale-entry queue. Broker handoff and guaranteed exit resilience remain deferred to the portfolio risk-manager design.

## 28. C# first, Rust later — implementation validation boundary

The present goal is to make the production-intended strategy contract data-complete and validate the **same redesigned C# workflow code** in Development and application backtesting first. A namespace named Backtesting is not permission for a different strategy evaluator, accepted-decision shortcut or alternate accounting path.

Keep language-neutral, versioned input/result contracts: original identities/times/units, snapshot/policy/preparation content hashes, explicit absence/status, regime versus trade direction, operator reasons/checks, group/consumption outcomes and execution/protection instructions. Retain exact named edge-case snapshots and independently derived expected outcomes plus full-lifecycle original evidence. These become later cross-language comparison fixtures; normalization may change incidental run IDs/times but never hide a trade/decision difference.

Rust implementation is a later separately specified port, with its own candidate identity and parity acceptance against accepted C# results, legacy research where applicable, and real application financial behavior. Sharing a decoder or matching a final P&L total is not enough. This revision performs no Rust port, C# refactor, replay, model training, deployment or migration. Broker handoff and exit resilience remain a separate portfolio risk-manager design.

## 29. Source and evidence references

- [Current session eligibility and wave calculation](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Session/EsDailySessionCalculation.cs).
- [Morning guard and pressure decisions](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyCalculations.cs).
- [Pressure measurements](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyPriceVolume.cs), [history and calibration](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/History/EsDailyHistoryCalculations.cs).
- [Current accepted-decision dispatch](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Session/EsDailyOpeningDispatch.cs), [opening preparation](../../TomasAI.IFM.Application.Api.Server.Core/Startup/ParameterSets/EsDailyOpeningPreparation.cs), [source verifier](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyDecisionSourceVerifier.cs).
- [Frozen DC regime](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyFrozenRegime.cs), [Market Condition calculator](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/MarketCondition/Model/DailyFuturesGateCalculator.cs), [stage-time market capture](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/MarketCondition/Model/MarketConditionAssessmentSnapshotProvider.DailyFutures.cs).
- [Selection evaluator](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/TradeSelection/Model/TradeSelectionEvaluator.cs), [entry revalidation](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyEntryRules.cs).
- [Fill-bound exits/protection](../../TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyMonitoring.cs), [Morning Bear policy](../../TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyMorningBearPolicy.cs).
- [Retained published four-strategy portfolio v5](../../.artifacts/dev-restore/es-rollover-20261218-v1/afternoon-inspection-v2/typed-a71748f16b99484abe1066fc076a3c1f-5.json); sibling typed strategy/filter/guard documents contain exact published values. These are retained December 18 observations, not a claim of future assignment identity.
- [Exact live rejection investigation](Development-Live-Entry-Rejection-Investigation-2026-12-18.md), [application backtesting parity design](Application-Backtesting-Data-Driven-Development-Parity-Design-v1.md).


## 30. Revision 1.5 — in-memory source and financial bridge

The [bridge design 2.6](ES-Daily-InMemory-Financial-Bridge-Design-v1.md) governs this correction together with specification 1.5 and implementation plan 2.6. It changes the adapter contract, not the selected four strategies, stop mathematics, costs, funding rules, matching or single-actor financial ownership. Bind the current user-selected code/policy/input versions from the accepted financial references before comparison; do not resurrect an older research exit variant from historical prose.

### 30.1 Default resident composition

Prepare/configure the selected source once and load its immutable data into RAM. Standard backtesting uses the actual host-owned `PreparedHistorical` producer directly. No native replay child, per-row actor source command, source journal or second source-qualification graph is required merely to certify the already resident input. Live `LiveNative` data comes from the actual current feed/cache owner; optional native replay remains an explicitly separate backend. Preserve source classifications and all declared trade/quote coverage, including SyntheticControlled labels and missing historical Book data.

All required source observations update factual caches and the independent position monitor in order. Only actual ITIs and defined price milestones trigger the same serialized five-operator C# workflow. Capture creates its immutable snapshot without eligibility/admission validation; missing source/protection facts are explicit operator/financial outcomes, not suppressed evaluations. Runtime snapshots/evaluation use typed readonly data, with no source/snapshot serialization, hashing, database calls or repeated history scans.

### 30.2 Observe, commit and acknowledge are different facts

An actual source lease proves owner/epoch, instrument/session, coordinate domain, as-of data and continuity in RAM. It does not prove a database commit. Keep a prepared Wave and its observation ordinal in the same domain, or a native Wave and its native coordinate in the same domain; never rebase only envelope fields. Preserve the original raw coordinates and clock mapping separately.

A source-consumption acknowledgement advances input ownership after required current work; a financial intent commit establishes recoverable financial responsibility; a broker acknowledgement/fill establishes its actual broker state. Do not manufacture a committed-source frame, event-log ID or broker receipt from a RAM observation. Introduce an explicit versioned alternate source/protection proof and qualified consumers. Legacy committed-frame readers remain available for their actual original records.

### 30.3 Financial boundary and independent exits

Use the existing financial protocol to commit recoverable entry/close/amend identity and required snapshot/decision/source/protection evidence before an external material action becomes ambiguous. Current authority, ownership, capacity, quote, duplicate, fill and accounting checks remain. RiskApproved is not Submitted. Unknown outcomes stay owned until actual reconciliation; recovery never turns an old ITI or missed entry into a new strategy execution.

Independent exits use the same incremental monitoring/stop policy and every relevant ordered price/extreme update plus cutoff timer. No ITI, new entry decision, audit flush, UI connection or Save is needed to observe a stop. Do not replace an exit path with a last-value cache or unordered extrema. UI Stop ends new strategy admission, while material ownership and required quote/price/exit work continue. A source fault or unsupported protection profile blocks entries and retains existing obligations under its explicit safety/recovery procedure.

Persist actual protection/order transitions and the state required for the selected recovery mechanism. Do not convert every price/extreme ratchet into synchronous SQL. Name how protection survives a lost volatile tracker; an older looser stop or current quote is not proof of exact recovery. Actual broker-held protection, qualified financial state/source reconstruction, or an existing qualified protective response is required at its declared scope. A missing mechanism is an activation blocker, not permission to fabricate coverage or add strategy replay. A detected-but-not-durably-recorded exit is not claimed crash-safe without that mechanism.

### 30.4 Audit, ordering and qualification

Strategy snapshot/operator audit and PostgreSQL read models remain asynchronous observers. Mandatory evidence for a material operation is durably committed for that operation, not supplied by best-effort audit or a global drain of unrelated NoTrade records. Do not advance away the triggering input/responsibility before required material transfer, or wait for a future fill/virtual-time task that needs the independent source pump to continue.

Qualification must remove both producer and consumer dependencies: journal-gated source wrappers, committed-source-only admission/catch-up, monitor SQL suffix scans, input/monitor MessagePack hashes and unconditional per-price reconciliation/coverage queries. Prove zero ordinary source-row SQL/proof I/O/serialization/hash, unchanged outcomes/stops and genuine financial durability on the new exact package. Keep preparation/load, fresh financial setup, source/strategy calculation, material commits, audit and UI/Save costs separate. Historical approximately 1.3 second source results and eight controlled financial passes retain only their original scopes. Development and financial execution remain stopped; documentation creates no runtime permission.


## 31. Late-fill protection handover — revision 1.6

[Bridge design 2.6](ES-Daily-InMemory-Financial-Bridge-Design-v1.md) section 11.2.1 and [implementation plan 2.6](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md) govern the narrow late-fill contract and focused tests. Observation coverage must be established before the first possible unreported execution. Initialize at the actual execution/source cut, not callback/commission-arrival time or the latest price. PreparedHistorical uses immutable source indices; LiveNative requires bounded retention or a qualified equivalent incremental tracker. Catch-up meets ongoing monitoring exactly once, without gaps, duplicate application or future-data exposure. Preserve current fill/fee facts and stop/matching/cost semantics.

Required source/exit progression does not wait for a future fill or commission. A stop discovered during catch-up remains latched to the same durable financial close, using normal actual executable inputs, never an invented historical fill. Missing/ambiguous cuts, coverage gaps or overflow retain financial ownership/protection, fence new entries and report the fault. UI Stop/Save cannot discard financially owned observations. This is financial-monitor catch-up, not entry-strategy replay; no per-tick SQL, encoding or hashing is introduced.

Qualification covers delayed fill and commission notification after an extension/stop touch, equivalent protection state at the same cut, once-only boundary/duplicate handling, insufficient retention/unknown cuts, cancellation and zero ordinary-source SQL. Delayed reporting does not justify claiming identical realized fills/PnL. Existing IN01/IN05 gates and 120-second case/memory limits apply; no package or broader recovery framework is added.

[Exact prior revision 1.5](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.5-archive.md) is preserved. Documentation only: no code/configuration/schema changes, builds, tests, services or financial execution. Development remains stopped; preserve DR1/SB1/V33/original V8 and current data. Integration qualification remains 1/8 (12.5%), IN00 build readiness only.

## 32. Persisted decision descriptions — revision 1.7

### 32.1 One saved description shared by every consumer

Every actually generated operator decision must contain a concise, nonempty description of its result, normally one or two sentences. This is decision data, not tooltip-only text. The current result contract's `Explanation` is the description string; this requirement does not authorize a second independently maintained `Description` field or a schema rename. Save that exact string with the decision event. The PostgreSQL projection, ordinary result archive/export, reload, workflow details, pipeline-state tooltip and brief status-console message use that same saved description. A console may prefix the workflow outcome and operator name, but must not substitute a different reason.

State the result, observed value/state, required value/state and decisive comparison. Use actual captured values and the actual branch that executed. Avoid implementation phrases such as “Evaluated/NotEligible,” “does not match the target,” “volatile compare-and-mark” and “protected handoff outcome” as the business explanation. Keep stable reason codes, technical execution status, detailed checks and exact source identities separately for expanded inspection. Do not print all checks in the tooltip or rerun the strategy to generate prose.

The approved example is: **“Target not eligible. Source EMA State: 'Rangebound' does not match required state: 'Strongly Bullish'.”** Derive the label from the captured source cohort actually evaluated: strict EMA20 > EMA50 > EMA200 is Strongly Bullish; strict EMA20 < EMA50 < EMA200 is Strongly Bearish; equal/mixed ordering is Rangebound. Missing/unusable values are Unavailable, never Rangebound. Do not substitute current/latest EMA values for a strategy's frozen DC cohort. Morning Bull and Afternoon Bull Fade require the bullish cohort; Morning Bear and Afternoon Bear Extension require the bearish cohort. Wave direction is separate from order direction, especially for a bullish-wave fade that places a short order.

### 32.2 Actual decisions and terminal outcomes

Retain one immutable snapshot plus **every actually processed operator decision, including all positive intermediate decisions and the terminal decision**, and one truthful terminal workflow outcome. Available stages are Regime Discovery, Market Condition, Trade Selection, Order Composition and Risk Management. Stop on the first terminal No Trade or Strategy Error. Do not execute or fabricate downstream stages to satisfy a five-decision count. Show reached positive stages green and the single terminal No Trade blue or Strategy Error red. An omitted stage can show “Not run. Workflow ended at {operator}: {saved terminal description}”; this presentation is not another saved operator decision.

Terminal workflow outcomes are No Trade, Order Submitted and Strategy Error. Pending is an explicitly transient asynchronous handoff state, not a successful submission or a fourth completed strategy outcome. Risk approval alone must never say Order Submitted. Subsequent financial admission, dispatch, fills and position changes append their own correlated descriptions; they do not overwrite an immutable earlier risk decision. Only correlated authoritative broker acceptance evidence, surfaced by OrderSubmissionAcceptedEvent under §33.13, supports Order Submitted; a local AcceptedForDispatch/enqueue receipt is insufficient, and acceptance must not imply a fill. Fills say what actually filled. Missing inputs/configuration and technical failures explain why evaluation could not complete rather than implying an ordinary market criterion was false. Changing any existing outcome classification requires its explicit implementation review and regression coverage; changing prose alone must not silently change financial or strategy behavior.

### 32.3 Required description catalogue

The following templates govern all four strategies and both typed and ordinary persisted result paths. Braced quantities are actual evaluated/recorded values, not new defaults. Expand a combined family to the exact item that caused the decision. Use the same wording rules for every missing-field or numeric-bound variant, not just the examples seen in the current morning.

| Operator / decision family | Saved description template |
|---|---|
| RD eligible | Target eligible. Signal time is within {strategy}'s entry window, wave direction is {direction}, and Source EMA State is '{state}'. |
| Session closed | Target not eligible. {date} is not an open trading session. |
| Outside target window | Target not eligible. Signal generated at {time ET}; {strategy} accepts entries from {start} inclusive to {end} exclusive. |
| Target disabled | Target not eligible. {strategy} is disabled in the selected configuration. |
| No native wave yet | Target not eligible. No {required direction} {clock} wave has been observed as of this signal. |
| Wrong wave direction | Target not eligible. Source wave direction is '{actual}'; {strategy} requires '{required}'. |
| Wrong EMA state | Target not eligible. Source EMA State: '{actual}' does not match required state: '{required}'. |
| MC eligible | Market conditions eligible. ES feed is healthy, prices are current, and completed five-minute ATR14 is {ATR points} as of {bar time}. |
| Feed unhealthy | Market conditions not eligible. ES feed reports 'Unhealthy'; new entries require a healthy feed. |
| Signal/quote/trade/feed/session/calendar freshness | {Source} is {actual age} old; the permitted maximum is {limit and inclusive/exclusive relation}. Current data is required to continue. |
| Future/unavailable source receipt | {Source} was not available at evaluation {time}, or its timestamp {actual} exceeds permitted clock lead {limit}. {Specific valid receipt} is required. |
| Invalid quote / trade price | {Specific price} is {actual}; trading requires {positive value / bid-ask ordering / tick-grid condition}. |
| Calendar coverage / version mismatch | Required calendar coverage is unavailable. Recorded {range or policy} does not meet {required range or policy}. |
| ATR warmup / invalid cohort | Required five-minute ATR14 is unavailable: {actual readiness}. Recorded bar ends at {actual}; this signal requires the completed bar ending at {required}. |
| TS selected | Trade selected. {strategy} is the only qualifying candidate, and this wave's entry opportunity was claimed successfully. |
| DC observation itself | No Trade. Entry requires a price observation after the directional-change event; this observation is the event itself. |
| Waiting for chosen crossing / extension | No Trade. The first {15% / 25% / 50% crossing / native extension} has not occurred; entry requires {actual selected price/event condition}. |
| Wave replaced / first extension closed opportunity | No Trade. {Event} occurred at {time}, closing this wave's entry opportunity. |
| First event already missed | No Trade. The first qualifying entry occurred at {event time}, before this signal at {signal time}; missed entries are not retried. |
| Morning Bull joint overextension | No Trade. VWAP distance {value} exceeds Q80 {cutoff}, and RTH return {value} exceeds Q80 {cutoff}; both overextension conditions are met. |
| Morning Bull selected fraction | {15% or 25%} entry crossing selected because {actual ATR/efficiency/downside comparisons that determined it}. Mention only predicates actually consulted. |
| Bull / Bear crossing geometry | No Trade. Observed crossing price is {actual}; {strategy} requires {computed threshold price} {or higher / or lower}, using {DC price, selected fraction and locked threshold}. |
| Morning Bear ATR filter | No Trade. Entry-signal ATR14 is {actual} points; Morning Bear requires at least 10 points. |
| Continuation pressure rejection | No Trade. Wave efficiency {value} is at or below 0.10, with failure severity {value} at or above 0.50 and activity {value} at or above 1. |
| Fade pressure rejection | No Trade. Upward-wave efficiency {value} is at or above 0.50, with failure severity {value} at or above 0.50 and activity {value} at or above 1; upward pressure is too strong for this fade. |
| Pressure allowed / baseline fallback | {Pressure compatible / baseline retained}. {Actual consulted comparison, or baseline fallback used because the named PV/history input is unqualified/unavailable}. Never claim unperformed pressure tests passed. |
| Opportunity consumed | No Trade. This wave's entry opportunity has already been consumed; another entry is not permitted. |
| Ambiguous strategy routing | Strategy Error — Routing. {Strategy names} match the same trigger; exactly one route is required. No strategy workflow was executed. |
| Selection unknown/context/capacity | Selection cannot complete. {Named strategy evidence / differing context field / opportunity identity / claim capacity} is {actual deficiency}; {specific requirement} is needed. |
| OC composed | Order composed. {Buy/Sell} {quantity} {contract} at {price}, with {protection summary}; submission has not yet occurred. |
| Unsupported capability / direction | Order cannot be composed. Candidate requires {contract or direction}; configuration permits {allowed values}. |
| Price / spread / depth / participation / delta | Order cannot be composed. {Measured item} is {actual}; the configured requirement is {comparison and limit}, supporting {quantity} contracts. |
| Quantity zero | Order cannot be composed. Configuration and displayed capacity support {quantity} contracts; at least one is required. |
| Invalid protection geometry | Order cannot be composed. Target {target} is not below short entry {entry}; a valid short profit target must be lower. Use the corresponding actual condition for another protection conflict. |
| Candidate validity exhausted / expired | No Trade. Candidate validity ended at {expiry}; evaluation occurred at {time}. Identify the limiting expiry when known. |
| RM approved | Risk assessment passed for {quantity} {contract}: capital ${capital}, loss charge ${loss}, margin ${margin}. Financial admission is pending; no submitted order has been confirmed. |
| Insufficient allocation capital | No Trade. Available cash is ${cash} and risk capital is ${risk capital}; the selected allocation requires ${required} per contract. |
| Published margin below policy minimum | No Trade. Published margin is ${actual} per contract; the selected policy requires at least ${required}. Never hardcode $25,000 or substitute allocation capital for broker margin. |
| Other capacity / risk limit | No Trade. {Specific account/portfolio/fund/deployment/underlying limit} allows {available}; this trade requires {required}. |
| Required input / configuration / policy binding unavailable (any stage) | {Operator} could not complete: {friendly field/policy} is {missing/invalid/unqualified status}. {Specific required value/readiness/version/scope} is needed to continue. |
| Technical timeout / cancellation / exception | Strategy Error. {Operator or boundary} failed because {specific observed fault}; {later stages were not run / financial handoff status actually known}. Do not claim no financial effect when outcome is unknown. |
| Handoff pending (in-progress status only; not a pipeline decision) | Awaiting broker acceptance. {Buy/Sell} {quantity} {contract}, operation {operation ID}, was handed to the financial owner at {time}; awaiting the broker acceptance ticket. The workflow has not reached a terminal outcome. |
| Entry already pending / open / closing | No Trade. Account state is '{state}' for {quantity} {contract}; another entry requires flat with no pending submission or adjustment. |
| Admission state changed / cancelled / owner stopping | No Trade. {Actual admission change or cancellation} prevented this request from being admitted; it was not queued for a later entry. |
| Recovery Pending / unresolved financial outcome | Strategy Error. {Actual financial admission state}; additional entries are blocked until position/order state is reconciled. Full crash recovery remains deferred. |
| Owner / cached financial state unavailable | Strategy Error. {Owner or specific cached state} is unavailable; entry submission cannot be confirmed. |
| Actual accepted opening receipt | Order Submitted. {Broker} accepted {Buy/Sell} {quantity} {contract} as ticket {broker order ID} at {acceptance time}, correlated to operation {operation ID}. This confirms submission acceptance, not a fill; report any separately confirmed fills from financial state. |
| Actual fill / close / reduction | Order {ID} filled {quantity} {contract} at {price}; position is now {actual state and remaining quantity}. {Actual fees/net result only when confirmed}. |
| Observer boundary failure | Strategy Error. {Operator}'s {Before/After} boundary failed: {specific fault}. Preserve any operator decision already returned and describe only the execution/handoff effects actually established. |

### 32.4 Performance, persistence and qualification

Create descriptions from the immutable snapshot, actual operator assessment and correlated receipt already in memory. Do not add SQL, parameter reloads, JSON/MessagePack encoding, snapshot hashing, history scans, reevaluation or a global audit drain to produce text. Where selection's values reside in economic/group-participation evidence, retain their actual assessment rather than recomputing them. If a decisive context mismatch is currently represented only as a generic code, retain that specific fact when detected; a renderer must not invent it. Formatting is bounded simple work; detailed projection/persistence remains asynchronous and off the strategy hot path.

Descriptions use stable English terms, explicit units, broker/currency scope for money and declared market timezone for times. Display precision may be rounded appropriately, but never round away the reason a boundary comparison failed; exact values remain available in checks. Distinguish signal generation time, event time, bar end and financial acceptance/fill time. Do not present unavailable data as zero or substitute expected results. Use the captured broker policy amount for margin, allocation, fees and risk rather than a hardcoded amount. A research-modeled receipt or publication timestamp must retain that provenance.

Qualification must cover every decision family and both positive and negative equality boundaries where applicable; all four target strategies; expected fallback versus missing required data; current and historical saved records; terminal short prefixes; positive decisions followed by an observer failure; Pending, blocked admission, actual accepted dispatch and actual fill. Verify exact description preservation from generated event through PostgreSQL, save/export, reload, tooltip/details and console. Historical records retain their original descriptions; do not backfill invented decision-time facts. Newly generated descriptions must not claim a check was run when the pipeline stopped earlier. These are requirements for a subsequent implementation, not tests executed by this documentation revision.

### 32.5 Genuine Morning Bull profitable-session demonstration

Select a session from the **latest month actually present in the two-year raw-tick research corpus**, with at least one Morning Bull position opening and closing profitably within the full 09:30–11:00 ET source window under the currently adopted strategy/stop policy. Use the research result only to select the date and form an independent expected-result oracle. Never supply an expected accepted entry, desired EMA classification, chosen fill or profitable exit as a workflow input. Preserve all observations and No Trade decisions in that morning, not just the winning wave or a few synthetic ticks.

Explicit preparation must produce or reuse causal pre-session seeds, completed five-minute EMA20/50/200 and ATR14, original DC cohorts, native ITIs and price milestones, prior-session pressure/history, guard/calibration configuration, contract definitions, trading-session/event-calendar coverage, quote/trade/feed receipts and required financial configuration/state. At each source cut use only inputs that were available by that cut. Prior history/warmup may precede 09:30; the executable demonstration is the selected morning. Reuse the same C# snapshot workflow, financial/risk owner, single actor and paper/emulator matching/protection path. Keep independent exits active for all delivered prices even when no ITI is generated.

Inventory actual historical versus modeled data explicitly: trades-only research does not prove recorded bid/ask depth, real publication latency, live feed-health messages, broker fills or a complete historical economic calendar. Use only already supported, declared historical adapters/models, and report any input/adapter gap before claiming Development/production equivalence. A profitable research trade is not proof that the current UI/financial harness has executed it. Source preparation, full-morning strategy replay, actual financial open/close, audit completion and saved readback are separate evidence gates. This revision records the requested demonstration; it does not start it or claim success.

**Selected research candidate (read-only verification, 29 December 2026):** 9 November 2026, ES20261218, latest-month November raw-tick data, full requested source window 09:30–11:00 ET. The `ExpSeed050` result appears in both the Morning Bull and capacity-recalculated combined-portfolio accepted lists at `D:\IFM\Backtesting\Research\morning-bull-exponential-tightening-v1`. One accepted Morning Bull long opens at 09:32:58.2908504 ET, 7469.50 (original row 192675), and closes at 09:45:42.4543801 ET, 7510.25 (row 229259). Gross is $2,037.50 for one ES, original modeled costs are $29.48, and research net is $2,008.02. These original research costs are not a new broker-specific fee assumption or a promised emulator net result. Policy is the adopted full-field exponential tightening with 0.50-point seed, entry-locked distance 10 points, first extension anchor 7477.25, final extreme 7515.25 and final stop 7510.25 at the five-point minimum width. These are research records, not new UI/financial receipts.

Existing source files are in `E:\IFM\.artifacts\es-iti-nov2026-shifted-study\inputs\2026-11-09`: `trades-all.csv`, `original-records.bin`, `warmup-bars.csv` and `historical-source-proof.json`. The proof records 635,302 preserved whole-source observations, unchanged original timestamps and 2,000 prior completed five-minute seed bars (last seed bar ends 6 November 2026 at 22:00 UTC). The full-source row count is not a claim that all those rows lie inside the selected 90-minute executable window. Retain source/calendar/availability provenance and the original coordinate mapping; do not relabel a modeled historical publication as a measured live timestamp.

**Preparation compatibility gap:** the existing SP16 compact preparer (`D:\IFM\Backtesting\SP16-Closure-v1\Prepare.cs`) accepts only a new output directory and hardcodes 3 November, its source/seed/template paths and exact row counts. It cannot prepare this candidate by selecting a different date. Reuse its normal causal native/indicator kernels through a date-configurable preparation recipe, with date-specific history/guard, definitions and calendar bindings. The current trades-only source view intentionally omits recorded bid/ask/depth, feed-health and economic-calendar inputs; a candidate that passes Regime Discovery will encounter the normal Market Condition requirements. Supply genuine historical inputs where available or explicitly declared supported historical models, and preserve model labels. Do not mark missing data healthy, carry over November 3 metadata or bypass Market Condition to force a profitable result. A completed date-specific prepared payload and actual full-morning financial run remain unqualified. This documentation revision implements neither preparation-tool changes nor application changes.

[Exact prior revision 1.6](ES-Daily-Strategy-Data-Snapshot-Draft-Design-revision-1.6-archive.md) is preserved byte-for-byte, SHA-256 `60773a01264aec83e9feda5f83ad3423b138d096963abd1ed5fa691b22d566b8`. Revision 1.7 changes documentation only. Best-effort realtime evaluation, immutable snapshots, no operational strategy replay, independent financial exits and deferred full crash-recovery design remain unchanged. Preserve DR1/SB1/V33/original V8 and research baselines; Development remains stopped.


## 33. Strategy Router

### 33.1 Purpose, status and ownership

This is the approved **design contract**, not a claim of implementation. The current candidate still has four-target fan-out. A later implementation must replace that behavior in both typed application backtesting and the intended Development/live entry route with the same shared routing function. Configuration enablement of four strategies means four are available to select; it does not mean four workflows run for each event.

Use one bounded volatile serialized entry dispatcher for ITI and supported strategy events. Serialize full strategy evaluations and material submission admission; invoke at most one selected strategy at a time and record actual source order. While a workflow awaits its broker ticket, the independent lightweight financial admission gate handles later entry triggers as blocked No Trade (§33.8); it never starts a second pipeline or queues executable intent. There is no four-command capture batch, peer barrier or simultaneous strategy evaluation. Best-effort realtime intent is not queued for recovery or replay. Research replay remains a separately controlled historical test mode.

The router selects the **trading horizon first**, then applies its strategy-selection filters. `Daily` remains the ES data/session horizon. Selection filters have one owner: move time, enablement, native-clock/wave and required EMA selection to the router; classify any further selection filters explicitly in the specification. Trade-event geometry, composition and financial risk checks remain with their assigned workflow/financial owners unless separately reassigned. Do not silently move unrelated strategy rules or repeat router filters in every operator.

### 33.2 One cached financial-state publication

Read the financial owner's latest immutable cached publication together with the trigger's readonly market/routing facts. The strategy thread performs no SQL, broker request, file access, serialization, hashing or global audit drain to route an event. Publish financial state as one coherent versioned tuple, not independent mutable flags. Required routing fields are:

| Field | Meaning |
|---|---|
| Account, exact contract and trading value date | Scope of the position and source event |
| Position/submission status | Flat, Entry Pending, Open, Exit Pending/adjustment pending, or Recovery Pending |
| Confirmed signed quantity | Quantity established by authoritative financial/broker fill reconciliation, including partial reductions |
| Position-owning strategy | Strategy that owns the actual remaining position; unchanged by another signal or routing nonmatch |
| Pending-submission strategy and operation/order references | Ownership of accepted handoff/working material intent before final fill/settlement; include originating workflow/source identity, stable operation ID, broker/account scope, submission phase, request time, response deadline and broker ticket when available |
| Financial publication identity | Bound financial owner generation, monotonic publication revision, broker revision and observation time; account/broker and runtime/Run identity; see §33.10 |
| Last evaluated strategy and evaluation reference | Historical strategy activity only; never proof that an account is open or flat |

The financial owner updates these facts asynchronously from handoff/submission and broker events. An accepted handoff atomically establishes Entry Pending before another entry can be admitted; this is an operational gate, not a fabricated fill or cash posting. Only confirmed financial facts establish position quantity. New-entry readiness requires confirmed zero quantity, no pending/unresolved material operation and no recovery gate. Last evaluated strategy can remain Morning Bull after the account becomes flat.

Never clear position ownership because routing returns None, a workflow returns No Trade, the entry window ends, or EMA state changes. Partial reductions retain the owning strategy while quantity remains. Confirmed flatness and resolved outstanding orders allow active ownership to clear; historical evaluation/financial records remain. Recovery Pending or inconsistent/unavailable required financial state blocks executable routing with a visible routing error. Full startup/crash reconciliation design remains deferred; this section defines the gate only.

### 33.3 Regular-session horizons and filters

Use **the trigger's generated time** and declared clock domain, not wave/DC start, UI rendering time or workflow completion time. Preserve exchange/event/receive times separately. All windows are America/New_York, start inclusive and end exclusive, clipped by the authoritative session calendar. The following are the approved new-entry windows; old published/source examples remain preserved as historical evidence.

| Horizon / new-entry window | Candidate | Matching native wave | Required DC-cohort EMA state | Trade direction |
|---|---|---|---|---|
| 09:30–11:00 | Morning Bull | Up on the Bull clock | Strongly Bullish: EMA20 > EMA50 > EMA200 | Long |
| 09:30–11:00 | Morning Bear | Down on the Bear clock | Strongly Bearish: EMA20 < EMA50 < EMA200 | Short |
| 11:00–13:30 | No new-entry strategy | — | — | — |
| 13:30–15:00 | Afternoon Bull Fade | Up on the Bull clock | Strongly Bullish | Short, fading the upward wave |
| 13:30–15:45 | Afternoon Bear Extension | Down on the Bear clock | Strongly Bearish | Short, following the downward extension |
| Before 09:30 / at or after 15:45 | No new-entry strategy | — | — | — |

Use each strategy's defined original DC cohort/native-clock lineage. Bull and Bear clocks have different contexts; opposite direction/EMA predicates alone are not a proof of unique selection. Preserve source/clock provenance, apply all classified selection filters in the router, and return Error if more than one candidate remains. Do not silently choose first or use an unapproved priority rule. A known nonmatch/disabled new-entry strategy/certified absent wave is None; missing required data or invalid configuration for the applicable branch is Error. Disabling new entries does not disable management of an existing position (§33.9).

Revision 2.2 restores Bear Extension throughout 13:30–15:45 as one continuous window, overlapping Bull Fade until 15:00. Prior split-window publications and qualification records remain historical; new versioned configuration and candidate routing parity must be qualified separately.

### 33.4 Cached financial state is part of the decision tree

```mermaid
flowchart TD
    E[ITI or supported strategy event] --> I{Event identity and session time usable?}
    I -- No --> ERR[Error: one Routing Strategy Error row]
    I -- Yes --> T{Inside session evaluation interval before flatten?}
    T -- No --> NONE[None: operational log only]
    T -- Yes --> C[Read bound cached financial publication and ES-wide entry blocker]
    C --> V{Required financial scope and generation valid?}
    V -- No --> ERR
    V -- Yes --> P{Financial branch}
    P -- Recovery Pending or inconsistent --> ERR
    P -- Pending entry or close or unresolved operation --> WAIT[Blocked No Trade: financial gate evidence; no operators or new order]
    P -- Open with no pending material operation --> OWNER[Only position-owning strategy: ManageExisting]
    OWNER --> F[Check only continuation routing inputs and filters]
    P -- Confirmed flat and no ES-wide pending or exposure --> H[Choose entry horizon from event generated time]
    H --> M[09:30-11:00: Morning Bull or Morning Bear]
    H --> G[11:00-13:30: no new entry]
    H --> A[13:30-15:00: Afternoon Bull Fade or Bear Extension]
    H --> B[15:00-15:45: Afternoon Bear Extension only]
    G --> NONE
    M --> K[Check only enabled horizon candidates and their selection inputs]
    A --> K
    B --> K
    K --> N{Matching strategies}
    F --> N
    N -- Zero known matches --> NONE
    N -- Missing required branch data or ambiguity --> ERR
    N -- Exactly one --> SEL[Selected: one strategy and Entry or ManageExisting purpose]
    SEL --> W[Capture selected immutable snapshot; execute applicable workflow stages]
    W --> Q{New ENTRY submission requested?}
    Q -- No --> D[Persist actual processed decisions and terminal outcome]
    Q -- Yes --> PEND[Final atomic admission; reserve Entry Pending]
    PEND --> BR[Submit once; original workflow Pending until broker response]
    BR --> ACK{Correlated broker response}
    ACK -- Accepted ticket --> SUB[Order Submitted on original workflow]
    ACK -- Rejected --> REJ[No Trade with exact rejection evidence]
    ACK -- Timeout or ambiguous --> UNK[Strategy Error; retain unresolved financial gate]
    SUB --> D
    REJ --> D
    UNK --> D
    R[Independent financial owner: orders, protection, reductions and mandatory flatten] -. Continues independently of routing .-> C
```

`ManageExisting` never authorizes another opening or switches the position's strategy. During 11:00–13:30 an open Morning position with no pending material operation may select its owning strategy when the explicit continuation filters in §33.9 pass; otherwise None is logged. Pending orders/adjustments take the financial blocking branch even if quantity is nonzero. The same continuation rule applies if a position remains open across an afternoon boundary. A Morning position still open at 13:30 takes precedence over both new afternoon candidates; a Bull Fade position still open at 15:00 does not switch to Bear Extension. Only confirmed flat/no-pending state re-enables normal new-entry horizon selection.

At 15:45 (or the earlier calendar flatten), entry/continuation routing ends. The financial owner independently handles outstanding orders and mandatory flatten under the existing qualified financial policy; real-broker out-of-order callback handling remains deferred. No router result, missing EMA, lack of ITI, expired entry window or filtered event may disable a stop, reduction or required exit. Raw financial observations/clock updates continue independently of entry dispatch.

### 33.5 Exact result and persistence contract

| Router result | Action | Strategy Updates / persistence |
|---|---|---|
| `Selected(strategy, purpose)` | Execute exactly that strategy using the captured context | Persist its immutable snapshot, routing evidence, cached financial revision/status and every operator decision actually processed through the terminal No Trade, Order Submitted or Strategy Error |
| `None(reason, evidence)` | Execute no strategy | Append an asynchronous operational routing log with source identity/time and observed/required selection evidence; no strategy-decision event, strategy snapshot parent/detail record or grid row; do not manufacture a workflow No Trade |
| `BlockedNoTrade(reason, financial evidence)` | Deny a later in-scope entry trigger while submission/unresolved order blocking applies; no operators or new order | Record one No Trade at the Financial Admission routing boundary, naming the owning operation/ticket and phase; all five operators remain unexecuted. This is the explicit pending-block exception to None/log-only behavior |
| `Error(code, explanation, evidence)` | Stop routing immediately; execute no strategy | Record one routing-error decision/context and show **Strategy Error — Routing: {specific cause}** in the grid and status console; this is the explicit pre-workflow error exception |

A routing error row identifies its boundary as Routing and uses the source event's generated date/time. All five pipeline operators are not evaluated; do not mark Regime Discovery as failed or fabricate five skipped decisions. Unknown strategy identity does not produce an “Unassigned” DateTime. Persist enough immutable routing context to explain the error without inventing a selected-strategy snapshot. Descriptions use §32's actual evidence / required evidence / outcome pattern.

Selected workflows may return a genuine No Trade after routing. Those processed decisions are saved. None, routing Error, financial-gate BlockedNoTrade and a selected workflow's No Trade are distinct routing/execution results. Pending is an intermediate workflow status, not a fourth terminal outcome. Market/ITI graph updates remain independent of whether a strategy was selected. Financial order/fill/accounting records remain durable independently of strategy decisions.

### 33.6 Last evaluated strategy versus financial ownership

- Update `LastEvaluatedStrategy` and its evaluation reference only for an actually evaluated workflow; None/routing errors do not pretend another strategy ran.
- Keep pending/position ownership under the financial owner, through asynchronous entry, partial fill, reduction and closing transitions.
- Capture the coherent financial publication and routing evidence in the selected event/snapshot. A later financial update never mutates an in-flight or saved snapshot; the next trigger sees the newer publication.
- Keep the existing atomic financial admission gate. A router's cached selection does not promise funds, order acceptance or a fill; the financial owner can block a request if state changed meanwhile.

Examples: Morning Bull can be the last evaluated strategy while flat; an open Morning Bull position can persist through repeated None routes; after its confirmed close the account can be flat while its name remains in evaluation history. None of those paths permits inferring flatness from the last strategy name or grid row.

### 33.7 Required future qualification

Before implementation acceptance, qualify the same router in live-adapter and application/research harness compositions:

1. Exact boundaries 09:30, 11:00, 13:30, 15:00 and 15:45, plus authoritative shortened sessions/timezone handling; no wave reset or fabricated event at a boundary.
2. Each of the four single selections and valid filter nonmatches; mixed asymmetric clock/DC evidence cannot select the wrong target; ambiguity/missing required inputs produce one visible routing error.
3. Flat midday/late/out-of-session None produces a log and no workflow/snapshot-decision/grid record. Preserve actual market graph data.
4. Each owning strategy continues beyond its entry window only when its remaining routing filters pass; failed filters produce None without clearing ownership or suppressing financial exits.
5. Entry Pending, Open, partial reduction, Exit Pending, zero quantity with unsettled orders and confirmed flat transitions; no competing/duplicate entry or strategy switch while owned.
6. Durable selected snapshots/actual decision prefixes and routing errors reload through the normal PostgreSQL/query/UI path with exact descriptions; no mandatory four-parent/twenty-record or five-skipped-decision assertions.
7. Same inputs/configuration yield the same routing result in Development and backtesting; no harness-only selection, hidden priority or new trading rule. Preserve research references and report any deliberate schedule/route differences.
8. Financial protection remains active when routing returns None/Error and when no ITI arrives; mandatory flatten remains effective. Full crash recovery implementation remains outside this approval.

No tests or runs are authorized/executed by this documentation revision. Preserve DR1/SB1/V33/original V8, existing research/case evidence and Development-stopped state.

### 33.8 Broker-ticket wait and pending-submission gate

#### Submission sequence and ownership

1. A selected workflow completes the applicable strategy, composition and risk checks. The financial owner atomically reserves the account/ES entry scope and publishes Entry Pending before issuing a broker request. Retain one stable operation ID and the original workflow/source identity. Preserve existing durable material-intent recording before external broker ambiguity; routing and cached checks add no per-trigger SQL.
2. Submit the order once. The originating workflow waits for the broker response; it must not return a terminal success merely because an internal queue, socket write, local order-number allocation or financial owner accepted a request. Display Awaiting broker acceptance and asynchronously append its in-progress status transition to the same workflow update. This is not an operator decision or a completed Pending outcome; do not finalize/recount the workflow while it waits.
3. The application trade-broker boundary delivers the designed `OrderSubmissionAcceptedEvent` notification (§33.13), derived from the existing acknowledged receipt/observation, to the financial owner and the originating workflow's completion coordinator. Its contract includes broker/account, stable operation correlation, actual broker order/ticket identity, acceptance status/time, contract, side and quantity. Do not invent a new competing broker order protocol. A bare locally assigned ID is not broker acceptance.
4. Validate correlation and scope against the pending operation, update the immutable cached financial publication, and complete the original workflow as Order Submitted only on actual accepted-ticket evidence. The ticket is not a fill: accepted-but-unfilled remains entry-blocking. Broker fills independently update actual signed quantity and position ownership.
5. An explicit broker rejection produces OrderSubmissionFailedEvent with definite rejection evidence and completes the original workflow as No Trade. A definite technical submission failure produces the same notification with technical classification and completes as Strategy Error. Release the entry reservation only after authoritative state establishes no filled quantity and no live/unresolved remainder. A rejection of an unfilled remainder does not erase earlier partial fills.
6. A configured response deadline, disconnect or caller cancellation after external submission can leave the result unknown. Publish OrderSubmissionFailedEvent with OutcomeUnknown certainty and complete the waiting evaluation as Strategy Error when its bounded wait ends; retain the unresolved financial gate and stable operation identity, and do not resubmit or infer flatness. A late authoritative ticket/fill updates the same operation asynchronously; append the correlated outcome without rerunning the strategy, rewriting prior evidence or creating another order. Full startup/crash reconciliation remains deferred.

#### Waiting without flooding or deadlocking

Synchronous here means **the workflow's submission step waits for its broker response before its terminal decision**. The transport may use asynchronous I/O and an awaited completion; it must not block the broker callback executor, the financial owner mailbox needed to consume that response, the raw market/quote pump, UI rendering, audit persistence or independent protection. Do not hold a source lock or require a later strategy trigger to deliver the response. Replay quotes/ticks must keep advancing when the emulator needs them to accept/fill the order.

While that wait is outstanding, later eligible-session entry triggers consult the cached financial gate and immediately record `BlockedNoTrade`, for example: **No Trade. Morning Bull operation {operation ID} has been awaiting {broker}'s submission ticket since {time}; another entry requires that operation to resolve and the account to be flat.** Use the later trigger's generated time and financial evidence. No downstream operators ran; their cells remain blank. This record is an explicit user-approved exception to ordinary None/log-only routing. Out-of-session ordinary events remain governed by the session routing boundary. Blocked triggers are consumed once and never saved as executable work for later replay.

The gate remains closed after a ticket arrives while an entry order is working, any quantity is open, a close/adjustment is outstanding or the result is unresolved. Open-position continuation remains limited to the owning strategy under §33.4; it never authorizes a competing opening. Financial protection acts independently even during Entry Pending or Exit Pending. When a later routed workflow discovers an admission-state change at the final atomic financial gate, it records No Trade rather than submitting against an obsolete snapshot.

#### Response and mixed-state rules

- Match responses by stable operation plus broker/account/owner context, not strategy name, latest workflow or event arrival order. Duplicate acceptance callbacks are idempotent. An unmatched/mismatched ticket is diagnosed and cannot complete an unrelated workflow or clear its block.
- **Current emulator ordering:** generate and publish the broker acceptance ticket before any fill notification for that order, and complete the correlated Order Submitted transition before delivering its fill to workflow observers. Qualify this ordering for the emulator; fills-before-ticket handling is not a current harness implementation or qualification requirement. Any real-broker adapter callback ordering, buffering or normalization is deferred to the complete trade-broker design. That later design must establish the actual broker contract rather than assume all external callbacks are ordered.
- A partially filled entry with a working remainder has both exposure and an unresolved order. Block all new openings, retain its strategy owner and protect filled quantity. Close/adjustment ownership must prevent duplicate or oversized closes while the remainder is resolved by the financial owner.
- No automatic retry, cancellation or resubmission is authorized merely by this wait design. Preserve existing qualified order expiry/handling policy and identify its configured response deadline separately from order expiry. Confirmed cancellation/expiry is not proof that no earlier fill occurred.
- The original immutable market/strategy snapshot and generated DateTime remain unchanged. Pending, acceptance/rejection, timeout and late updates append correlated events to the same workflow history, with their own timestamps. Persist every processed operator decision and exact explanation; do not re-evaluate operators to manufacture the broker response.

#### Focused qualification additions

Qualify accepted ticket before fill, explicit rejection, accepted-but-unfilled, partial fill with working remainder, duplicate/unmatched/late tickets, response timeout/disconnect and final admission races. Out-of-order real-broker fill/acceptance callback handling is explicitly deferred to full trade-broker integration and is not a blocker for the emulator harness. During a deliberately delayed broker response, send consecutive ITI/strategy triggers: exactly one broker submission is issued; each blocked in-scope entry trigger records its own financial-gate No Trade without another pipeline; the original workflow transitions Pending to Order Submitted only on its matching ticket. Demonstrate broker callback progress, continuing replay prices/quotes, independent exits and flatten throughout the wait. These are requirements, not tests run by this documentation revision.

### 33.9 Clarification 1 — Entry and ManageExisting are separate purposes

`Entry` uses the normal time-horizon candidate table. `ManageExisting` uses the financial position owner, never LastEvaluatedStrategy, and is available within the session evaluation interval until its effective flatten time even after that owner's entry window has ended. Financial pending/unresolved operation blocking has precedence over starting another workflow, including a management workflow that could duplicate an outstanding action. Existing filled quantity remains protected by the independent financial owner.

The following is the explicit routing-filter classification for continuation:

| Filter | New Entry | ManageExisting |
|---|---|---|
| Regular/shortened session evaluation interval | Required | Required; end at the effective flatten boundary |
| Strategy's new-entry window and new-entry enablement | Required | Do not apply; disabling entries or reaching 11:00/15:00 cannot disable position protection |
| Active strategy/configuration identity | Resolve enabled horizon candidate | Use the position's bound owner and policy/configuration version; missing owner binding is Error, not a switch to another strategy |
| Native clock and event lineage | Use candidate's specified native clock | Event must match the owner's native clock/lineage; a known unrelated event is None |
| Wave direction and DC EMA cohort | Apply candidate's defined predicates | Apply the owning strategy's directional predicate and its linked wave's frozen original DC cohort, as listed below; do not substitute another clock's/latest EMA cohort |
| First-entry opportunity, unconsumed wave, crossing, calibration/guard, entry ATR minimum and entry pressure qualification | Workflow entry checks under their assigned owners | Entry-only; never re-run as conditions for inspecting/managing an already open position |
| Financial admission | Flat/no pending throughout account ES scope, with final atomic gate | Bound position and remaining quantity; no new opening, reversal or owner switch; pending adjustment/close blocks duplicate workflow action |

| Owning strategy | Continuation event routing predicate | Expired entry window ignored |
|---|---|---|
| Morning Bull | Matching Bull-clock lineage, Up wave and original DC Strongly Bullish cohort | 11:00 |
| Morning Bear | Matching Bear-clock lineage, Down wave and original DC Strongly Bearish cohort | 11:00 |
| Afternoon Bull Fade | Matching Bull-clock lineage, Up wave and original DC Strongly Bullish cohort; position remains short | 15:00 |
| Afternoon Bear Extension | Matching Bear-clock lineage, Down wave and original DC Strongly Bearish cohort | Its entry eligibility cannot extend beyond the session flatten boundary |

A known wave/direction/cohort nonmatch returns None without clearing ownership. Missing a required matching-branch cohort is Error. A replacement wave is not silently attached to the open position; retain the position's recorded lineage. Neither case suppresses financial price/clock monitoring, stops, reductions or flatten. These continuation filters control workflow visibility, not whether a financial exit can occur.

Operator behavior is purpose-specific; the five operators are available stages, not five mandatory records:

| Operator | ManageExisting responsibility |
|---|---|
| Regime Discovery | Consume the selected owner/purpose and exact router evidence; do not reapply new-entry time or choose another target. Record only additional regime checks actually performed, without recomputing routing comparisons. |
| Market Condition | Inspect only market facts needed for the contemplated existing-position action; do not require another strategy's history or entry-only ATR/calibration. Missing action-required data is explained; independent urgent protection never waits for this operator. |
| Trade Selection | Consult the bound position and existing strategy management facts. Do not seek a new entry crossing or unconsumed opportunity. If there is no workflow-owned management action, return terminal No Trade explaining the position and that independent financial protection continues. |
| Order Composition | Reached only for an existing, supported management action: compose against the bound position/remaining quantity and retain the normal order/protection constraints. Never create another opening or manufacture a close to make continuation appear active. |
| Risk Manager | Apply the existing financial owner's relevant close/reduction rules and final atomic action ownership; never charge new-entry allocation as a prerequisite to reducing exposure. Record the actual correlated submission result if an action is submitted. |

This adds no new exit algorithm and moves no existing stop/target/margin/flatten code into the strategy pipeline. Existing independent financial owners continue to execute their actions even when no management workflow is selected. Any supported workflow-originated close/reduction must use the existing financial owner, its own stable operation and ticket correlation, and the broker-wait rules; the diagram's Entry Pending reservation applies only to openings. Save only the actual reached operator prefix and its explanations.

### 33.10 Clarification 2 — Financial publication binding, ordering and rollover

Use a single immutable publication reference for each routing evaluation. Its identity is `(runtime/Run, broker, account, financial owner generation, publication revision)` plus exact-contract position/operation identities and trading value date. The revision increases monotonically within the bound owner generation; broker revision is evidence and is not a substitute for this local publication order. Preserve historical Run/database callback isolation in resident backtesting.

- Bind the active publisher generation through the existing controlled owner/runtime binding. A callback cannot select a new generation merely by carrying a larger number. Reject/diagnose publications from another Run, account, broker or inactive generation; they cannot replace current state or complete a current workflow.
- Within the active generation accept only a strictly newer revision. An exact duplicate is idempotent. An older revision never overwrites newer quantity, pending state, owner or ticket. Conflicting content under the same identity is an inconsistency: block executable routing and diagnose it. Reading/checking this identity is in memory; do not hash/serialize the publication to compare it.
- Missing/unbound or explicitly unqualified financial state is not Flat. An idle, authoritative unchanged publication does not become invalid just because no fills occurred recently; do not invent a polling refresh or arbitrary age timeout per signal. Known owner/connection readiness changes must publish an explicit gate state. Establishing startup/recovery clearance remains the financial owner's deferred recovery responsibility, not a new router reconciliation implementation.
- A trigger captures the version actually used. Later accepted financial updates replace the current cache for subsequent triggers and append their own financial events; they never mutate the captured snapshot. Final atomic admission rechecks the live owner state before any material command, preventing stale cached Flat from admitting a duplicate order.

**Rollover and entry-blocking scope:** the current ES market-data contract does not define the only position that matters. The financial owner must publish an account/broker-wide ES entry-block summary covering all exact ES contracts, pending operations and existing exposure in that trading scope, together with their bound owner references. This is a maintained RAM summary, not a per-trigger database query or scan of historical orders. Any old-contract open/pending position blocks a new-contract entry. Confirmed flatness requires no remaining ES exposure and no unresolved ES operation across that scope.

For example, ES March signals cannot open a March trade while an ES December position or submission remains unresolved. Retain the December position's exact contract, owning strategy, policy and protection until it resolves. Do not remap that position to March or borrow March wave/EMA facts as December continuation evidence. An event without matching owner-contract inputs is a known nonmatch (None), while its independent financial owner keeps managing December. Unexpected multiple position owners/exposures violate the single-position assumption: block new strategy execution with a visible financial-state error while financial protection remains active. No cross-broker netting or automatic transfer of ownership is implied.

### 33.11 Clarification 3 — Evaluate only inputs required by the selected branch

The §33.4 tree is evaluated in this order, without a global all-strategy validation pass:

1. Read the event envelope needed to identify source/generated time, account scope and the authoritative session interval. If these indispensable fields are unusable, return one Routing Error with the exact deficiency. Otherwise, an ordinary event outside the evaluation interval returns None/log-only without requiring EMA, ATR, calibration or financial readiness. Financial callbacks and protection use their independent paths at all times.
2. For an in-session event, read the bound cached financial publication and ES-wide blocking summary. Missing/invalid required financial scope is Error. Recovery Pending remains Error; an accepted working/unresolved operation produces the documented financial-gate No Trade. Do not read strategy indicator/history sets just to explain that block.
3. If open with no pending material action, consider only the position-owning strategy's continuation predicate (§33.9). Do not inspect new-entry windows, rival strategies, or entry-only setup evidence. Known nonmatch is None; missing evidence required to decide this branch is Error.
4. If confirmed flat/no pending, determine the new-entry horizon from generated time. The 11:00–13:30 gap returns None without reading EMA/ATR/guard datasets. Apply configuration enablement first; if no candidate is enabled, return None. For each remaining candidate inspect only its own clock/wave/cohort selection facts. Certified absent wave or a known directional nonmatch can exclude a candidate without demanding its unrelated downstream inputs. When uniqueness depends on a potentially eligible candidate whose required routing facts are unavailable, return Error rather than guess the other candidate wins. More than one known match is also Error.
5. Only after exactly one selection, capture its immutable snapshot and execute the applicable workflow prefix. Snapshot construction copies readonly facts/statuses without adding a validation gate. Operators inspect their own required facts when reached; no redundant router validation, history reload, SQL, serialization, hashing or full-history loop is added.

Configuration/indicator faults for unused strategies can be diagnosed through asynchronous health reporting; they must not create fictional evaluated decisions or block an unrelated fully determined route. Source graphs remain independent of routing. The minimal existing control configuration/calendar is resident; this ordering does not authorize per-trigger preparation or data retrieval.

#### Qualification for the three clarifications

Add focused future checks for each owner's continuation after its entry window, a known continuation nonmatch with independent protection still active, entry-only rules not re-run, management No Trade with no action, and pending-close deduplication. Qualify cache revision/duplicate/conflict and owner-generation/Run isolation, a delayed old-contract update, old-contract exposure blocking current-contract entry, and the final atomic admission race. Qualify out-of-session events and flat midday events with unrelated indicators missing, pending gates with no strategy inputs consulted, a disabled candidate, and an unresolved competing morning candidate. Verify actual persisted explanations and blank unexecuted stages for each result.

These are documentation requirements, not executed tests or proof of current runtime compatibility. Preserve emulator acceptance-ticket-before-fill ordering. Out-of-order real-broker callback handling and full crash-recovery design remain deferred. Preserve DR1/SB1/V33/original V8 and all research/case evidence; keep Development stopped. No application code, test code, schema, configuration, package or runtime changes are authorized by this revision.

### 33.12 Inspected broker message inventory — existing source, not a runtime claim

Read-only inventory basis: candidate checkout `C:/repos/ifm-integration-v24`, inspected for this revision. This is source evidence, not confirmation that every event is active in a running package. No application was started and no broker request was issued.

| Existing contract/path | What is currently defined or published |
|---|---|
| [ITradeBroker](../../TomasAI.IFM.Application.TradeBroker/Contracts/ITradeBroker.cs), [BrokerObservationKind](../../TomasAI.IFM.Application.TradeBroker/Contracts/BrokerObservationKind.cs), [BrokerObservation](../../TomasAI.IFM.Application.TradeBroker/Contracts/BrokerObservation.cs) | Async order/account observation streams. Defined kinds are Acknowledged, Execution, Commission, Rejected, Cancelled, AccountSnapshot, GateChanged, ConnectionChanged and OrderCompleted, plus Unknown. A kind being defined does not prove every adapter emits it. |
| [BrokerOrderObservationBridge](../../TomasAI.IFM.Domain.Trade/Order/Broker/Realtime/BrokerOrderObservationBridge.cs) | The ordinary parseable broker-order route maps acknowledgement, execution, commission, rejection, cancellation and completion into BrokerOrderObservationReceivedEvent and sends it to the existing broker-order event mailbox. AccountSnapshot/GateChanged/ConnectionChanged are excluded from this order route. The retained ES `ESD/` identity branch verifies submission coverage instead of taking that ordinary publication route; do not assume the new workflow notifications already exist there. |
| [BrokerOrderObservationReceivedEvent](../../TomasAI.IFM.Application.Contracts.Trade/Order/Broker/BrokerOrderObservationReceivedEvent.cs), [BrokerOrderChangedEvent](../../TomasAI.IFM.Application.Contracts.Trade/Order/Broker/BrokerOrderChangedEvent.cs) | Existing broker observation event and broker-order aggregate change event. They are not dedicated accepted/failed workflow-submission notification contracts. BrokerOrderStateSnapshottedEvent is state snapshot infrastructure, not broker acceptance. |
| [BrokerAcknowledgedSubmissionReceipt](../../TomasAI.IFM.Application.TradeBroker/Contracts/BrokerAcknowledgedSubmissionReceipt.cs), [InteractiveBrokersEmulatorTradeBroker](../../TomasAI.IFM.Application.TradeBroker/InteractiveBrokersEmulatorTradeBroker.cs) | SubmitAcknowledgedAsync returns a definitive acceptance/refusal record: AcceptedForProcessing, OperationId, BrokerOrderId, OwnerEpoch, Category and AcknowledgedAtUtc. This is a method response, not a separate broadcast event. The adapter delegates to the existing framework broker. |
| [BrokerDispatchOutcome](../../TomasAI.IFM.Application.TradeBroker/Contracts/BrokerDispatchOutcome.cs) | RejectedLocally, AcceptedForDispatch and OutcomeUnknown describe dispatch results. AcceptedForDispatch alone must not be promoted to authoritative broker acceptance. |
| [EmulatorOrderSubmittedEvent](../../TomasAI.IFM.Application.Contracts.Portfolio/OrderComposition/Event/EmulatorOrderSubmittedEvent.cs) | Existing durable internal-emulator acknowledgement with operation/correlation and receipt. Its contract explicitly says it is not a live broker acknowledgement. Reuse its actual evidence where applicable; do not relabel it as a real broker fill. |
| Existing TradeOrderPlacedCompleteEvent/TradeOrderPlacedFailEvent and BrokerOrderOpened/Updated/Filled/Closed/CancelledEvent definitions | Other placement/lifecycle contract families exist. Their names/definitions alone are not proof of publication on the selected snapshot ES route and do not establish the dedicated notification semantics below. |

No C# definitions named `OrderSubmissionAcceptedEvent`, `OrderSubmissionFailedEvent` or `OrderSubmissionTicketReceived` were found in the inspected checkout. The earlier ticket-received name was a design placeholder; this revision replaces it with OrderSubmissionAcceptedEvent. Add the two normalized notifications in a later authorized implementation by adapting existing authoritative evidence. Do not duplicate execution, broker-order persistence, accounting or order protocols merely to create these notifications.

### 33.13 Designed order submission accepted/failed events

These are **design contracts only**, not implemented classes or currently qualified broadcasts. They belong at the application trade-broker notification boundary and refer to the existing material operation/order. They do not create another order command and cannot authorize an additional trade.

Common immutable fields: schema version, unique notification ID, runtime/Run context, broker/environment/account, bound owner generation, operation ID, original workflow/source correlation and causation, exact contract, side/requested quantity, broker order/ticket ID when known, originating broker observation/receipt identity, occurrence/receipt timestamps, and source/provenance. Use existing identities from the material operation; do not look up the latest workflow by strategy name. Include only actual facts; unavailable ticket data is absent rather than fabricated.

| Event | Required evidence and payload | Original workflow result | Financial entry gate |
|---|---|---|---|
| OrderSubmissionAcceptedEvent | Authoritative accepted acknowledgement/ticket with matching operation, broker/account/owner context and actual broker order identity; carry acceptance time and evidence identity | End the in-progress wait as Order Submitted; preserve original source time/snapshot and all processed decisions | Remains closed while an order is working, quantity is open, an adjustment is pending or outcome is unresolved |
| OrderSubmissionFailedEvent — broker rejection | Explicit broker refusal, actual rejection code/reason and source evidence; certainty DefiniteRejected | No Trade with exact broker reason | Release only after authoritative financial state confirms zero quantity and no live/unresolved remainder |
| OrderSubmissionFailedEvent — technical failure before external effect | Specific validation/transport/adapter failure with evidence establishing DefiniteNotSubmitted | Strategy Error with exact technical reason | Same confirmed-zero/no-unresolved release rule; a generic thrown exception alone does not establish this certainty |
| OrderSubmissionFailedEvent — uncertain result | Response deadline, disconnect, cancellation or other technical failure after possible external effect; certainty OutcomeUnknown and actual elapsed/deadline/error evidence | Strategy Error; never claim broker refusal or absence of an order | Retain pending/unresolved block; no automatic retry or new entry |

A failed notification means the submission attempt/wait failed to obtain its required result; certainty explicitly distinguishes that from a broker definitively refusing the order. Broker response deadline and working-order expiry remain separate existing policy values. No new hardcoded timeout is introduced by this document.

There is one normalized notification owner per pending operation, chosen within the existing financial/broker boundary. Both an acknowledged method response and an order observation can describe the same acceptance; correlate/deduplicate them before notifying the workflow. Broadcast means publish through the existing application messaging/notification infrastructure to interested financial and workflow consumers; it does not mean call the broker again. Update the pending cache/waiter through the existing in-memory owner/coordinator path; do not require a global audit drain, SQL read, result export or all subscribers to finish before notifying that waiter. Preserve mandatory financial recording before external ambiguity. Persist notification/history asynchronously through the existing financial event path, without adding serialization/hashing to strategy snapshot creation.

The workflow waiter must be independently runnable from the broker callback/financial command owner needed to deliver the response. Acceptance/failure messages are processed even while the full strategy dispatcher is waiting or stopped at its session boundary. An accepted ticket delivered after a recorded timeout appends late acceptance to the same material operation and workflow history; it does not rewrite the prior timeout decision, rerun the strategy or reopen admission. Late authoritative updates may follow a prior OutcomeUnknown failure; deduplication must not discard that newer evidence. Out-of-order real-broker fill/acceptance normalization remains outside current scope.

### 33.14 In-progress wait, blocked triggers and review/qualification

While awaiting acceptance, the original workflow has no terminal outcome: show **Awaiting broker acceptance** with operation/broker/request time and retain its real processed decision prefix. Pending is cached financial state and an append-only in-progress workflow status, never an extra completed decision or fourth terminal outcome. Broker response transitions append their own timestamps and exact explanations to that workflow.

During the wait:

- Continue ticks, quotes, indicators/ITI generation, charts/UI, asynchronous audit/financial persistence, broker acknowledgements/rejections/order updates, and existing independent financial stops/reductions/flatten.
- Do not start a second full strategy pipeline, send another entry, reserve the same capacity again, queue blocked triggers for later execution, or issue a duplicate close/adjustment. A later in-session entry trigger records one Financial Admission No Trade with the pending operation/evidence, and no fabricated operator decisions. Ordinary out-of-session triggers remain None/log-only.
- Do not freeze a replay source whose future quotes are needed by the emulator. Do not block the sole callback/mailbox that would complete the pending workflow. Protection actions use their own existing financial command ownership and correlation; they cannot be suppressed by the entry wait.
- After a broker ticket arrives, normal financial-state routing still blocks competing openings while working/open/closing. Confirmed flat with no outstanding ES operation restores entry eligibility for future triggers, never for previously blocked intent.

Focused future qualification must establish accepted/failed event mapping for the selected ES acknowledged-submission path as well as the ordinary observation path. Reuse existing material evidence and verify both sources cannot double-complete a workflow. Cover definite rejection, definite technical non-submission, uncertain timeout, late acceptance after timeout, response received at/after flatten, blocked-trigger No Trade rows, and continuing callback/price/protection progress. Verify that acceptance completes only the original waiter, does not post a fabricated fill, and does not release working/open-position blocking. Run emulator acceptance-ticket-before-fill checks; do not add out-of-order real-broker callback tests to current acceptance scope.

Review disposition for this revision: the Pending-versus-terminal ambiguity and missing named notification contracts are resolved at design level. Concrete producer/subscriber wiring, runtime ordering and cost remain implementation/qualification gates, not claims made by this inventory. Sections 33.9–33.11 remain governing for continuation, cache generation/rollover and branch-local inputs. Full crash recovery and real-broker callback normalization remain deferred. Preserve DR1/SB1/V33/original V8, accepted evidence and stopped Development; no application/test/configuration/schema/package changes or execution were performed.
