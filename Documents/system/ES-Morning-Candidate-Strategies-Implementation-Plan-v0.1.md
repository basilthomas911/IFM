# ES Morning Candidate Strategies Implementation Plan

Version 0.1 · 2026-11-30 · Planning complete; implementation not started

Implement two C# ES morning candidates: a bullish DC+25% strategy with the frozen path and VWAP large-loss filter, and a bearish fixed-15 DC−50% strategy without that filter. Completion requires each strategy to create its own opening order, receive confirmed fills, monitor the resulting position, create its own closing order, receive all closing fills, and reconcile the closed trade across the financial ledger, emulator and Rust UI.

Use existing local market data and models. No paid downloads, new subscriptions, automatic GitHub Actions triggers or live IBKR orders are included. This document changes no strategy code. The first execution target is an isolated instance of the existing emulator and normal backend actor pipeline. Live IBKR routing is a separate future scope: the current opening factory explicitly accepts only emulator routes.

## 1. Frozen strategy rules

DC means the native directional-change event from the candidate's own detector. A threshold is a price distance in ES index points. Both candidates use completed five-minute EMA20/50/200 values captured at DC. These are intraday strategies; the existing `Daily` assignment describes their holding horizon, not daily-bar indicators.

| Rule | Bullish candidate | Bearish candidate |
|---|---|---|
| Candidate policy identity, proposed | `ES.Morning.Bull.AtrFloor10.Dc25.PathVwap.v1` | `ES.Morning.Bear.Fixed15.Dc50.v1` |
| Native detector | Independent stream with threshold `max(completed 5m Wilder ATR14, 10)`, locked at DC | Independent stream with fixed 15-point threshold |
| DC qualification | Upward DC and EMA20 > EMA50 > EMA200 | Downward DC and EMA20 < EMA50 < EMA200 |
| Entry crossing | First price reaching or exceeding DC + 0.25 × locked threshold | First price reaching or falling below DC − 0.50 × 15 |
| Filter | Frozen path and VWAP large-loss logistic model evaluated once at the crossing | No learned filter |
| Admission window | 09:30 inclusive to 11:00 exclusive America/New_York | Same |
| Initial trail distance | Locked threshold, rounded upward to the nearest 0.25 point | Entry price minus the causal projected first downward-extension level, rounded upward to 0.25 point |
| Extreme tracked | Highest eligible observed price since actual fill | Lowest eligible observed price since actual fill |
| Stop update | Extreme minus fixed trail distance; never loosen | Extreme plus fixed trail distance; never loosen |
| Normal exit | First qualifying extension event from the originating detector, or stop hit, or session flatten | Same |

The bearish trail is the remaining entry-to-projected-extension distance, not automatically 7.5 or 15 points. Preserve the native first-extension semantics and initialization DC rules; do not replace the event with a generic DC±threshold limit order. A projected target is causal evidence, not knowledge of a future fill or outcome.

For simultaneous conditions in the historical policy, choose stop, then extension, then session cutoff. Stop touch counts as reached. There is no automatic half-threshold tightening. Later EMA, ATR or opposite-DC changes cannot alter the open position's frozen entry policy, detector identity or trail distance. Continue an open trade after 11:00 until its exit.

Normal-session flatten is 15:55 Eastern. The existing historical oracle uses explicitly pinned 12:45 cutoffs on its shortened sessions. Replay must preserve those pinned dates. Runtime scheduling must use the exchange calendar and a configured pre-close offset; where its cutoff differs from the research manifest, record the difference rather than silently changing the oracle. Daylight saving, holidays and shortened sessions are mandatory tests.

Only one first-crossing opportunity is evaluated per qualifying wave. A filter rejection ends that opportunity; do not keep rescoring the same wave until it becomes acceptable. Replayed source messages must return the original decision. An uncertain opening outcome continues through the existing reconciliation lifecycle rather than creating another opening attempt.

## 2. Bullish model and causal data contract

The model is the existing `path_vwap_large_loss_logit`, not an above-and-rising-VWAP rule, an HMM or a win-probability model. Its risk score is not claimed to be a calibrated loss probability. The original target was net loss <= −0.5 × locked threshold × $50, using the original research costs. Preserve those trained labels and fitted parameters when porting the model; the newer IBKR costs apply to economic replay results without silently retraining it.

The ordered model features are:

| Feature | Exact calculation through the crossing row |
|---|---|
| `log_duration` | `log1p(seconds from DC to crossing)` |
| `path_efficiency` | `(crossing price − DC price) / sum(abs(consecutive price changes))`; zero if variation is zero |
| `pullback_threshold` | Largest decline from the running DC-to-crossing high, divided by locked threshold |
| `downside_threshold` | `max(0, DC price − lowest price since DC) / locked threshold` |
| `vwap_distance` | `(crossing price − RTH VWAP) / locked threshold` |
| `vwap_slope_per_minute` | VWAP change from the most recent snapshot at or before crossing minus five minutes, divided by actual elapsed minutes and locked threshold |

RTH VWAP resets at 09:30 Eastern and uses actual same-contract `sum(price × size) / sum(size)`. Before five minutes of RTH history exist, use the first RTH VWAP snapshot as the lag; use zero slope for zero elapsed time. Do not substitute a bar close or invented volume. Preserve legitimate equal-price and equal-time rows; deduplicate transport redelivery by stable source identity. Reject invalid price, size, ordering or continuity evidence. The crossing row is included in features; subsequent rows and the opening fill are excluded.

Export each frozen Python pipeline to an immutable, portable artifact containing feature order, training-median imputation values, scaler means/scales, logistic coefficients/intercept, positive-class identity, cutoff, schema/calculation versions, training dates/IDs, effective dates and a content hash. C# inference must calculate `z = intercept + Σ coefficient[j] × ((imputed[j] − mean[j]) / scale[j])`, then a numerically stable sigmoid. Freeze scaler zero-variance behavior to the reference pipeline. Accept when risk score <= the saved training-score 80th-percentile cutoff; equality is accepted.

Use the historical monthly artifacts only in their valid forward months. The latest existing artifact, October 2026, was trained on 160 bullish entries ending September 30 and has cutoff `0.3968689260050385`; it can be pinned for isolated emulator qualification. Do not use it to score November 2025 as an out-of-sample result. A newly trained artifact and promotion procedure are separate from the inference port.

Every persisted opportunity must include candidate and detector versions, source sequence/row identity, contract, session date, DC identity/time/price, frozen regime and indicator evidence, raw ATR and effective threshold separately, first-crossing identity, feature vector and cutoff time, model hash/version, score/cutoff, acceptance or rejection reason, and opening reservation/consumption identity. A fixed-15 detector must not fabricate an ATR measurement to fit the old ATR-only contract. For bullish clamping, retain raw ATR separately from the effective threshold.

Persist the entry policy and actual fill-based risk geometry into the established trade and position. Append compatible MessagePack keys or introduce explicitly versioned contracts; never reinterpret old daily positions under the new exit rules. Missing, corrupt, incompatible or unavailable model/context evidence blocks a bullish opening with an observable reason. Historical training-phase pass-through belongs only to the explicitly labelled comparison runner, not runtime fallback.

## 3. Backend ownership and current differences

| Existing component | Current behavior or responsibility | Required change |
|---|---|---|
| Market-data ITI generation and ordered runtime | Emits native ITI events with durable source ordering | Versioned independent ATR-floor and fixed-15 detector streams, without collisions or changing unrelated horizons |
| `EmaStackRegimeCalculationModel` | Classifies EMA20/50/200; Daily horizon maps to five-minute observations | Reuse calculation; capture completed-bar evidence at DC and retain it through the wave |
| `DailyFuturesEntryRules` | Arms from ATR evidence; requires strict greater-than-25% progress using supplied regime direction | Separate candidate policies; inclusive 25%/50% crossing; frozen DC evidence; score once at first crossing |
| `DailyFuturesSession` | Entries currently allowed until 15:55 | Candidate-specific 11:00 cutoff and calendar-aware flatten scheduling |
| `IntrinsicTimeStrategyWorkflowOptions` | Assignments stored by timeframe | Allow both candidate identities/detector bindings within Daily while preserving one shared portfolio exposure owner |
| Workflow command actor and `SettleDailyFuturesEntry` | Durable transitions and opening-attempt settlement | Persist candidate decisions and reservation lifecycle; keep business calculations in their existing owners |
| Trade Selection | Chooses eligible trade intent | Own candidate eligibility and rejection explanations; Market Condition continues to own trustworthy data availability |
| Order Composer and Risk Manager | Compose authoritative orders; approve quantity and funding | Carry strategy evidence and correct stop distance into planned loss; preserve ES multiplier 50 and account/fund identity |
| `StrategyOpeningIntentFactory` and execution handoff | Dispatches committed emulator authorizations | Reuse normal broker route, fill reconciliation and trade/position creation; add no strategy-specific bypass |
| `FuturesTrailingStopModel` | Currently tightens to half threshold | Dispatch by persisted policy; use each candidate's fixed post-entry trail distance |
| `FuturesExitConditionModel` and trade-plan calculator | Daily branch currently uses tightening trail/session flatten | Add origin-detector extension exit and exact priority; freeze the first committed exit authority |
| `DailyFuturesExitIntents`, exit dispatch and exit workflow | Durable exit request/recovery | Reuse and verify through actual closing-order fills, residual quantity handling and accounting completion |
| Query projections and Rust UI | Present workflow, order, position and account state | Display candidate, filter evidence and lifecycle reasons from backend; do not duplicate trading decisions in Rust |

The shared exposure owner must include pending reservations, working opening orders, partially filled positions and positions closing but not yet flat. Distinct assignments cannot each assume the portfolio is free. If both candidates offer contradictory signals at the same source ordering point, preserve the research rule: skip both. Otherwise admit the first eligible source-ordered signal when flat. Detector recovery cannot retroactively create an entry from a stale crossing.

Source ordering and freshness must be applied consistently to raw trades, completed indicators, event processing and broker observations. Historical replay uses event time and a replay clock; a production quote cannot be made fresh by changing its receive timestamp.

## 4. Capital and execution policies

First qualification uses one ES per accepted trade with $50,000 starting capital, including permitted drawdowns below $50,000, matching the fixed-one reference. The proposed allocation ladder is one contract below $100,000 and a second only at $100,000 of closed equity, subject to current funding, margin, loss and reserve limits. A positive equity value does not itself authorize an opening. Insufficient authority, capital or margin yields zero contracts.

Configure the initial strategy deployment cap as one ES. Keep compounding above that cap disabled until separately configured and tested. Do not reintroduce `floor(equity / 50000)` as a hard minimum balance: it would stop this reference after its second trade at $49,966. Test capital boundaries independently from margin eligibility. The combined reservation must cover both candidates at portfolio/fund/account scope.

Historical compatibility mode retains next-original-trade fills and one 0.25-point ES tick of slippage per side. Cost per contract round trip is $29.50 before July 2026 and $29.48 from July, including $25 slippage. Keep these dated fee fixtures immutable. Runtime uses configured dated broker fees and executable quote evidence; fill prices already reflecting spread/slippage must not be charged that price movement again as a cash fee. Record broker costs separately from research slippage.

The current raw research archive contains trades, not a verified historical executable bid/ask book. Therefore maintain two different validations: exact historical signal/price-oracle replay, and isolated full-host lifecycle execution using explicitly labelled test quote books. Synthetic test quotes prove wiring and accounting, not historical execution quality. Use `EmulatorScenario` isolation, dedicated account aliases and dedicated stores; retain development quote-freshness protections. Inject market observations through supported test ingress, never production development accounts.

## 5. Phases and acceptance gates

| Phase | Depends on | Deliverable | Required acceptance evidence |
|---|---|---|---|
| P0 Freeze contracts and fixtures | None | Versioned candidate policies, model artifacts, replay manifests, accounting and sizing policy | Artifact hashes verified; model feature order and cutoff confirmed; immutable old-policy examples; both sides' stop/extension rules and exact crossing comparisons covered by hand-calculated fixtures |
| P1 Detector streams and causal features | P0 | Separate native streams, completed-bar DC snapshots, raw path/RTH VWAP accumulator and recovery state | Native DC/first-extension identity parity; 5m indicator seeding; volume-weighted VWAP; causal prefix invariance; source ordering/redelivery; contract roll and session-reset tests |
| P2 C# inference and candidate admission | P1 | Pure model evaluator, first-crossing entry policies, durable decision reasons | All 95 existing forward scores agree within absolute 1e-12 and all accept/reject decisions match exactly; cutoff equality and numerical extremes pass; 15 known rejections reproduced; bear never depends on bullish model |
| P3 Assignments and funded opening | P2 | Two Daily candidates sharing capacity, authoritative sizing, normal opening handoff | Concurrent reservation test permits one opening; insufficient funds/margin blocks; accepted intent reaches actual emulator fill and creates a position with full policy evidence; no direct trade/position seeding in this proof |
| P4 Candidate exits and full closure | P3 | Per-policy trail, native-extension exit, clock flatten and exact closing quantities | Six mandatory automatic scenarios: long/short × extension/stop/session; all reach confirmed closing fills and zero residual quantity; duplicate conditions produce one exit authority |
| P5 Persistent full-host integration | P3, P4 | Isolated API/actor host, actual configured messaging/storage, emulator execution and financial reconciliation | Full open/close chain through public ingress/query surfaces; restart and partial-fill matrix; durable accounting and reservations agree after replay |
| P6 Rust UI verification | P5 | Backend evidence displayed through normal query/subscription contracts | Headless UI projection tests plus an interactive desktop run show automatic long and short open-to-closed lifecycles; no manual Submit/Cancel/Close action; no UI strategy rules |
| P7 Historical parity and development qualification | P0–P6 | Reproducible local runner, reports and isolated development-emulator qualification | Unfiltered and filtered references match; no paid data; each required E2E case passes with evidence; startup/recovery healthy; on-demand execution documented |

Keep implementations focused on these candidates and existing owners. A failed phase gate requires fixing or documenting the concrete missing dependency; finishing a phase is not itself a reason to end authorized implementation. This request creates the plan only.

### P0 Freeze contracts and fixtures

Promote the necessary research artifacts and compact golden fixtures out of ignored `.test-results` into a versioned test-support location. Do not commit the full raw archive or the Python virtual environment. Export only the portable model parameters and pinned expected calculations; preserve source hashes and the original Python pipeline as the reference. Record exact executable commands and required local paths in the eventual runner manifest.

Create hand-calculated examples for threshold floor activation, fractional ATR rounding, bullish first crossing, bearish 7.5-point progress, actual-fill slippage, asymmetric bearish distance, favorable post-entry extremes, stop equality, simultaneous exits and first extension. State the detector's initialization DC treatment explicitly. Legacy policy fixtures must retain strict entry comparison and automatic tightening where those old policies used them.

**Gate:** every numeric policy decision can be reproduced without a live host or future information; model and detector versions cannot mix silently.

### P1 Detector streams and causal features

Integrate versioned detector streams at the market-data owner rather than calculating a bearish 15-point signal from the bullish ATR-floor stream. If existing entity keys cannot represent both streams, extend identity, subscription routing, query keys and recovery state before enabling candidates. Do not overload contract/timeframe alone. Test the same price sequence producing distinct valid DC and extension events for the two streams.

Drive progress checks from ordered price observations, not only selected ITI event notifications: the first 25%/50% crossing may occur between ITI events. Persist enough path and VWAP state, or restore it from a verified bounded source prefix, to resume after restart. Never silently start an accumulator mid-wave. Define behavior for known transport replay versus unseen delayed/out-of-order data: replay is idempotent; broken continuity blocks new entries until repaired. Existing positions retain their exit monitoring.

Test identical timestamps with ordered sequence numbers, legitimate equal-price trades, transport duplicates, source gaps, reconnects, unchanged-price ticks contributing volume, zero/negative volume, contract roll, overnight warmup, 09:30 VWAP reset, the first five RTH minutes and a lag observation exactly five minutes old. Appending or changing future rows must not change any prior feature vector or decision. EMA state changes after DC must leave wave membership unchanged.

**Gate:** all six model inputs and detector identities match saved causal examples and restart reconstruction.

### P2 C# inference and candidate admission

Export the complete imputation/scaling/classification pipeline; coefficients alone are insufficient. The C# scorer must require the expected hash, feature order and supported schema. Historical parity tests select the artifact effective for that forecast month; an artifact with training outcomes after a signal is rejected. Test missing artifact, corrupt hash, wrong feature order, NaN/infinity, zero scales, sigmoid extremes and exact cutoff ties. Set the numerical tolerance before examining C# differences. A mismatch must be investigated, not repaired by retuning cutoffs.

Persist one immutable entry decision per candidate/contract/DC/crossing generation. Reject missing or stale DC regime, unready ATR for bullish detection, incomplete VWAP/path history, already-passed extension, crossing outside the window, replayed crossing, pending/open exposure and incompatible detector. Bearish fixed threshold must remain usable without pretending its threshold is an ATR observation; any separately required data-health evidence remains honest and explicit.

**Gate:** 95/95 known forward model decisions match; rejected bullish decisions create no financial reservation or opening order; bearish decisions are unchanged when the bullish artifact is absent or replaced.

### P3 Assignments and funded opening

Carry a unique candidate/detector assignment through the workflow, order candidate, authorization, broker request, fills, established trade and position. Preserve `AssignedFundId`, canonical ES contract metadata, $50 cash multiplier and 0.25 tick size. A selected candidate with a rejected or expired risk authorization must never place an order.

Use existing workflow commands, financial authority, risk reservation and execution handoff. Test approval-to-dispatch races, simultaneous candidates, quote expiry, expiry at 11:00, cancelled-before-fill, fill during cancellation, partial opening fill, broker rejection, unknown broker outcome and restart before/after broker acceptance. Unknown outcomes retain their reservation until reconciled; fill consumption follows actual evidence. Definitive pre-order failure may release the reservation without creating a second logical crossing opportunity.

The historical next-row rule is a replay execution convention. Runtime submits only after the crossing decision and cannot guarantee the next historical price. Revalidate time, quote and extension-distance constraints at dispatch. Compute fill-based trail geometry from observed fills; if partial fills arrive, protect filled exposure immediately and define how remaining entry quantity is cancelled or settled when an exit becomes necessary. Freeze the resulting risk geometry by policy generation rather than recomputing it from later target movement.

**Gate:** an actual broker-emulator fill, received through the standard observation/reconciliation path, creates exactly the authorized trade and position with no manually inserted filled state.

### P4 Candidate exits and full closure

Implement policy dispatch in the existing trailing-stop and exit calculators. Link extension notifications to the opened position's candidate/detector/contract and originating policy generation. An opposite-stream extension must not close the trade. Preserve the reference behavior when later native DCs occur: post-entry monitoring continues under the originating detector stream's exit semantics; a new arm cannot overwrite open-position evidence.

The existing oracle recognizes the first subsequent native extension matching the detector stream, contract, session and trade direction. It does not require that event's wave ID to equal the entry DC's wave ID after intervening DCs. Keep the entry DC for audit and add an explicit intervening-DC fixture. Requiring the same wave ID would change the researched exit policy and must not be introduced silently.

On any chosen exit, the existing closing workflow submits the exact opposite quantity of the remaining filled position. A request acknowledgement, `RequiresExit`, `Closing` state, or cancelled entry remainder is not closure. If a close partially fills, persist residual quantity and reconcile/retry its close without reversing the position. Duplicate stop/extension/clock notifications and restart retries must not over-close it. Disable-new-entry flags must not disable monitoring or recovery for existing positions.

For the separately enabled multi-contract test configuration, the first confirmed opening fill establishes the trail distance using that fill and the target snapshot frozen at the crossing. Subsequent opening fills update quantities and accounting basis without resetting the running extreme, changing the distance or loosening the stop. Protect the filled portion immediately. An exit trigger cancels the unfilled entry remainder and closes every fill actually received, including a fill racing that cancellation; reconcile the final residual before declaring flat. The single-contract historical reference does not need a partial-fill price-basis approximation.

Session flatten must fire without a new trade tick and after host restart. If executable quotes are unavailable, retain a visible pending exit and resume when valid evidence returns. Never manufacture a fill to satisfy the flatten deadline; report any unfilled exposure honestly.

**Gate:** each of the six directional/exit scenarios reaches the final-state assertions in section 6.

### P5 Persistent full-host integration

Use the normal application composition with isolated PostgreSQL/event-log data, the configured actor messaging transport, quote ingress, broker emulator, query APIs and projection subscriptions. Reuse `TomasAI.IFM.IntegrationTesting` and existing infrastructure fixtures where possible. External market/provider services are replaced at their boundary with deterministic test observations; decisions, workflow transitions, orders, fill processing and financial posting use production implementations.

A test may initialize reference contracts, calendars, policy assignments, account/fund capital and market observations. It must not call internal trade-open/close commands as its success path, seed established positions, inject broker fill receipts directly into business actors, bypass risk approval, or click an execution button. The emulator itself generates fills from the test book. Clock advancement and quote timestamps share the test clock and preserve event/receive-time semantics.

Existing `DailyAtrFuturesTests`, `PostgresDailyAtrFuturesTests`, partial-close actor tests and `FrozenEmulatorOrderExecutionTests` are useful component coverage; none alone proves this complete strategy-to-ledger chain. Add a named `EsMorningStrategyEndToEndTests` suite in the full-host integration layer, rather than labelling an isolated calculator test as E2E.

Use two-contract partial-fill cases in a separately funded $100,000 test configuration with a cap of two. Keep the normal $50,000 qualification at one contract. Cover restart after reservation, after broker acceptance before acknowledgement, after opening fill before projection, after exit intent before dispatch, after partial close, and after final fill before financial projection. Re-deliver source and broker observations with stable identities and verify exactly-once financial effects.

**Gate:** restart/replay converges to the same final quantities, journal totals, reserves and query state as the uninterrupted run.

### P6 Rust UI verification

Show candidate identity, frozen DC regime, threshold, crossing, bullish model version/score/cutoff and decision reason, fill quantity, trail/target evidence, exit reason and final accounting through backend-owned query models. Preserve backend ownership of all action eligibility. UI refresh/reconnect must not submit or resubmit an order.

Add Rust projection/controller regression fixtures for accepted/rejected bullish entries, bearish entries, open, partial-close, closed and pending-exit recovery states. Add a running-backend verification that watches both automatic lifecycles in the isolated account and checks the fund/order/position/ledger views. The interactive desktop qualification needs a real UI observation; wire-format or controller tests alone cannot satisfy it. Assert absence of manual trade submission and close actions in the audit trace.

**Gate:** visible order and fund state agrees with backend quantities, realized P&L, fees, cash, margin and released reservations after both strategies close.

### P7 Historical parity and qualification runner

Provide one local command that provisions or selects isolated dependencies, verifies fixture hashes, runs the required backend/Rust suites, performs both automatic lifecycles, collects results and stops only its own test processes. Report process/namespace ownership so another development stack is not restarted or interrupted. Use bounded readiness checks and diagnostic deadlines; do not replace readiness with fixed sleeps. Capture commands, versions, durations, passed/failed/skipped counts, scenario results, broker orders/executions and reconciliation evidence.

Keep execution on demand. The existing GitHub workflows use `workflow_dispatch`; do not restore push/PR/scheduled triggers or provision a runner as part of this plan. If full raw archives or an interactive desktop are absent, report their qualification as unavailable and require the local gate before claiming completion. Missing prerequisites cannot silently turn a required acceptance test into a passing skipped test.

Historical checks use existing local archives only. Ported pure strategy calculations first match the Python/research event and price oracle. The full-host emulator run then verifies complete lifecycle behavior with its own quote-based execution, without forcing historical price-oracle P&L to match different fills.

## 6. Required end to end scenarios and assertions

| Scenario | Required observed path |
|---|---|
| Bullish extension | Genuine upward DC with bullish completed EMA stack; first 25% crossing; frozen model accepts; automatic buy fills; origin extension produces automatic sell; fully flat |
| Bullish stop | Same complete opening; post-fill high determines full-threshold stop; stop touch produces sell; fully flat |
| Bullish session flatten | Accepted long stays open; calendar clock produces sell without requiring a new trade tick; fully flat after valid quote/fill |
| Bearish extension | Genuine fixed-15 downward DC with bearish EMA stack; first 50% crossing; automatic short fills; origin extension produces buy-to-cover; fully flat |
| Bearish stop | Same opening; fixed entry-to-projected-extension trail follows post-fill low; stop touch buys-to-cover; fully flat |
| Bearish session flatten | Accepted short stays open; calendar clock produces buy-to-cover; fully flat after valid quote/fill |
| Bullish filter rejection | A genuine qualifying first crossing scores above cutoff; persisted rejection, no order, no fee and no held reserve; no later retry in that wave |
| Portfolio conflict | Simultaneous or overlapping candidate activity cannot exceed the shared position/reservation cap |
| Missing executable quote | Order/exit remains unfilled with reason; fresh authorized test quote later completes it; no stale/frozen/synthetic-development quote bypass |
| Partial fill and restart | Two-contract fixture opens/closes in parts through emulator observations; restart preserves residual quantity; final total close equals total opening fills |

For every successful automatic lifecycle, assert all of the following through normal public queries and persisted evidence:

1. Trace links source observations → DC → first crossing → candidate/model decision → Risk authorization → financial reservation → broker opening intent → broker execution → established trade/position → exit trigger/plan → broker closing intent → closing executions → journals and projections. Preserve candidate/model hashes and correlation IDs.
2. Opening and closing directions, ES contract and $50 multiplier are correct. Sum of closing filled quantity equals the opening filled quantity; remaining signed quantity is exactly zero, with no accidental opposite position.
3. Both opening and closing orders have authoritative terminal states. No working entry remainder, pending close, uncertain broker outcome or unresolved execution handoff remains. Positions and established trades are closed; monitoring routes are retired after final settlement.
4. Risk and financial reservations, margin holds and order reserves introduced by this trade are released. Held/working/position exposure returns to its pre-scenario baseline. Financial authority has no unresolved `NeedsRefresh` or reconciliation error.
5. Realized gross P&L is computed from actual opening/closing fill prices, signed quantities and multiplier. Net P&L deducts each actual fee once. Final cash minus initial cash equals net realized P&L, with no external flows; unrealized P&L is zero. Emulator, fund ledger and UI agree to the cent under the same fee/cash convention.
6. Replaying market/broker events and restarting the host cannot add an order, fill, commission or journal effect. Original journals remain preserved. No test account, order or journal appears in the user's development trading account.
7. The UI and backend expose the final exit reason and completed state. The first exit request is not accepted as evidence of a fully closed trade.

“100% opened and closed” means every required scenario passes and every filled contract is closed automatically. It does not mean a 100% trading win rate or guaranteed fills when the market is unavailable. One failing required long or short lifecycle leaves implementation incomplete.

## 7. Numerical and historical reference gates

| Existing reference | Required parity |
|---|---|
| Unfiltered fixed-one ES, Nov 2025–Oct 2026 | 243 trades; net $9,520.50; MTM maximum drawdown $2,886.50; return 19.041% on $50,000 |
| Training pass-through then filtered portfolio, same year | November–April unchanged; filter active May–October; 228 trades; net $12,575.30; annual maximum drawdown $2,886.50; return 25.1506% |
| Combined May–October forward period | Unfiltered net $3,317.00 and drawdown $2,497.40; filtered net $6,371.80 and drawdown $1,693.00 |
| Frozen bullish scoring | All 95 May–October scores and decisions reproduced; 15 bullish entries rejected, 11 losers avoided and four winners missed; 67 bearish trades unchanged across full year |

Cash and fee totals must match to the cent. Use the predeclared numerical tolerance for model scores, exact equality for accept/reject and source event identities, and 0.25-point price/tick validation. Match monthly totals and full raw marked-equity paths, not just annual profit. Retain per-trade differences with causes if any reference fails.

These references prove implementation consistency with previously inspected research, not a new independent year of economic validation. The earlier May–October 2025 raw data remains unavailable except August, and the user declined further data purchases. That limits additional historical training; it does not block deterministic execution and recovery tests or implementation using the existing frozen artifacts.

## 8. Completion checklist

- [ ] P0 policies, portable model and fixture provenance frozen.
- [ ] P1 independent detectors and causal features verified, including restart.
- [ ] P2 C# inference and first-crossing eligibility match reference decisions.
- [ ] P3 shared capacity and actual automatic opening fills verified.
- [ ] P4 all six direction/exit combinations fully closed automatically.
- [ ] P5 persistence, partial fills, duplicate delivery and recovery reconcile.
- [ ] P6 Rust UI and backend show matching completed long/short lifecycles.
- [ ] P7 on-demand runner and historical parity report pass; no required test silently skipped.
- [ ] No paid data, development-account contamination or live IBKR orders.

Completion evidence must name the executed tests and show their results. This planning document does not claim that those future tests have been implemented or passed.

## 9. Source map

Repository paths below identify inspected integration points. Test class and policy names introduced by this plan are proposed deliverables.

- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Command/Actor/IntrinsicTimeStrategyWorkflowCommandActor.cs`
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/TradeSelection/Model/DailyFuturesEntryRules.cs`
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/RegimeDiscovery/Model/EmaStackRegimeCalculationModel.cs`
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Realtime/Actor/IntrinsicTimeStrategyWorkflowOptions.cs`
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/RiskManager/Model/RiskSizingModel.cs`
- `TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/Execution/Model/StrategyOpeningIntentFactory.cs`
- `TomasAI.IFM.Application.Contracts.Trade/DailyFuturesEntryState.cs` and `DailyFuturesSession.cs`
- `TomasAI.IFM.Domain.Trade/Futures/Position/Plan/Model/FuturesTrailingStopModel.cs`, `FuturesExitConditionModel.cs` and `FuturesTradePlanAlgorithm.cs`
- `TomasAI.IFM.Domain.Trade/Futures/Position/Realtime/DailyFuturesExitIntents.cs` and `DailyFuturesExitDispatch.cs`
- `TomasAI.IFM.Domain.Trade/Futures/Position/Workflow/Command/StartFuturesExitPositionWorkflow.cs`
- `TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator/Engine/EmulatorScenario.cs`
- `TomasAI.IFM.Domain.Trade.UnitTests/TradeFlow/DailyAtrFuturesTests.cs`
- `TomasAI.IFM.Application.Storage.IntegrationTests/TradePlanDb/PostgresDailyAtrFuturesTests.cs`
- `TomasAI.IFM.Domain.Trade.IntegratedTests/Strategy/Workflow/IntrinsicTime/PartialCloseLifecycleRuntimeTests.cs`
- `TomasAI.IFM.LivePipeline.IntegrationTests/FrozenEmulatorOrderExecutionTests.cs`
- `.test-results/iti-mixed-threshold-annual-v1/protocol.json` and `runner/Program.cs`
- `.test-results/iti-bull-entry-filter-v1/features/extract.py` and `models/protocol.json`, `models/folds.json`, `models/fitted/`
- `.test-results/iti-mixed-path-vwap-50k-v1/protocol.json`, `summary.json`, `forward-periods.json` and `filter-verification.json`
- `.test-results/iti-mixed-es-50k-per-contract-v1/fixed-one-control/summary.json`
