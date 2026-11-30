# Futures ITI Signal HMM — C2–C4 verification

Version 0.1 · 2026-11-29 · Research only · Technical milestones complete

## Result

C2 causal replay, C3 outcome-head/baseline fitting and C4 locked exploratory evaluation are implemented and verified. The combined C0–C4 Release suite passed **92 tests, zero failures and zero skipped**. Both research runners built with **zero warnings and zero errors**. Two complete runs produced **27 byte-identical JSON files**, including every session replay, the fitted model, training/validation traces, test forecasts, metrics and independent verification report.

The statistical conclusion is **Insufficient evidence for the locked high-probability cohort; no demonstrated useful market advantage**. No forecast reached the predeclared 0.70 threshold. Small error improvements over the direct model do not establish predictive usefulness. This negative/insufficient finding does not prevent the technical milestones from closing.

Nothing is connected to production actors, services, Rust UI, orders or financial data. No CI workflow, production project, trading-data record, service restart, commit or push was changed/performed. The numerical library remains dependency-free; the separate replay adapter references existing data contracts and compiles the actual pure detector, trailing-stop, EMA and ATR source files. No production project references the research projects.

## Frozen data and partition provenance

The retained [manifest](../../research/pilots/november-2025/manifest.json) has SHA-256:

`dc0053cd66f04ccb5985b56c4e53b764fe49b250dae9c635f489c6520f845b3d`

It identifies original ES20251219 trades, instrument 294973, from the existing local archive under `E:/IFM/.artifacts/daily-iti-long-entry-full-year-2025-2026/inputs`. The archive files are not copied into the repository. Original nanosecond timestamps, receive times, source sequences, prices and stable file/row identities are retained; legitimate identical trades are not value-deduplicated. Every trade/warmup hash and original-export proof is checked before replay. The underlying original DBN archive was rehashed and matched its receipt: `eafc6203bf1ba518033ec1074f92532f3f1ea28db0ec6464e602426e95262134`.

| Partition | Sessions | Use |
|---|---|---|
| HMM training | November 3–6, 2025 | HMM population transforms and multiseed EM only |
| Head training | November 7, 10–13 | Both logistic models/transforms and historical-rate baseline |
| Validation | November 14, 17–21 | Same initial DC-anchor cohort for both lambda selections |
| Test | November 24–25 | Opened by evaluation only after artifact/selection freeze |

The final window contains all seventeen weekday sessions from November 3–25. Source sessions run 18:00 prior day–17:00 America/New_York; the research prediction window is [09:30,15:55). Earlier ticks and completed warmup OHLC provide indicators and sequence history. All partition/session UTC boundaries are validated using the timezone; each source session is an independent HMM segment. Terminal labels are known within their assigned session before later partitions begin.

Availability is explicitly **simulated bar close+1 second**, not recorded live indicator-publication timing. This pilot qualifies ordinary November equity-index sessions. The ordinary-hours reference is the [CME ES product page](https://www.cmegroup.com/markets/equities/sp/e-mini-sandp500.timeAndSales.html?videoId=6392288721112). The [2025 Veterans Day clearing advisory](https://www.cmegroup.com/tools-information/holiday-calendar/files/2025/2025-veterans-day-clearing-advisory.pdf) distinguishes clearing/banking processing from trading; banking closure was not substituted for a futures-market closure. The included original November 11 trade session is complete. Other holiday, roll and missing-interval profiles require corresponding qualification; unsupported flags/order/coverage fail the file-based run rather than inventing successful labels or complete bars.

An initial qualification command exposed label-count summaries for November 18–19. Those dates were explicitly reclassified as inspected validation data. November 20–21 were then reserved before head fitting. A later independent transform audit exposed two valid training snapshots incorrectly excluded solely because their timestamps matched later terminal ticks. Eligibility was corrected to use source row order, with a regression test. Because fitted inputs changed, November 20–21 became inspected validation data and the next chronological sessions, November 24–25, were frozen before corrected fitting. Original manifests and both correction records are retained in `research/pilots/november-2025/history` and `.test-results/hmm-c2`. November 11 was also included when the earlier coverage check established the complete weekday window. No probabilities, coefficients, lambdas, thresholds or test dates were selected to rescue performance.

This archive has also been used for earlier strategy experiments. The final test was untouched by **this HMM's fitting and selection**, not a claim that the historical market corpus has never been examined. The result is exploratory; it does not satisfy the archived confirmatory/economic protocols. Further model revisions require new unseen evaluation evidence.

## C2 replay evidence

Replay processed **11,346,718 original ticks**, producing **47,822 accepted non-bootstrap events** and **482 genuine prediction waves** over the seventeen sessions. Initialization DCs are excluded; post-resolution accepted events continue advancing sequence memory. Source identity/order, ATR lineage, completed-bar availability and masks are retained in local traces.

[Replay implementation](../../research/FuturesItiHmm.Replay/MarketReplay.cs) uses the native asymmetric detector and independently cloned next-extension probes. [Virtual episodes](../../research/FuturesItiHmm.Replay/ResearchEpisode.cs) call the existing decimal stop calculation on every tick with a stable virtual identity, populated DailyFuturesEntry and replay clock. The locked threshold, half-threshold latch, carried stop, off-grid trigger audit, target projection and terminal source identity are inspectable. Cutoff is evaluated before a cutoff tick. Gap/roll/incomplete-history censoring keeps null outcomes; ambiguous or unsupported source files abort qualification instead of manufacturing binary labels.

[Qualified indicators](../../research/FuturesItiHmm.Replay/QualifiedIndicators.cs) reuse actual SMA-seeded EMA and Wilder ATR source. [OHLC ADX](../../research/FuturesItiHmm.Replay/OhlcAdx.cs) is a separate calculation: readiness at bar 28, adjacent change at 29, strict DM ties and zero denominators. Scheduled daily maintenance/weekends preserve history; missing scheduled intervals rewarm or block as appropriate. Context can be ready on ADX bar 28 even while the change dimension and full head remain unavailable.

[Replay regression tests](../../research/FuturesItiHmm.Tests/ReplayTests.cs) cover all four documented up/down success/failure paths, strict extension equality and directional differences, no-event stop, inclusive/off-grid stop hits, latch/no-loosening, frozen ATR/invalid lineage, nearest cloned projection, bar readiness/availability, future mutation, scheduled versus missing intervals, source identity/order and context masks. A separate Decimal reference checks varied OHLC ADX values.

## C3 model and fitting evidence

[OutcomeHead](../../research/FuturesItiHmm/OutcomeHead.cs) implements the exact 22-column model and nine continuous transforms, stable sigmoid/label-conditional softplus, 1/N wave weights, unpenalized intercept and deterministic L-BFGS. The direct model drops alpha and adds raw DI/elapsed with its own eleven continuous transforms. Both select among the fixed five lambdas on identical equal-weight initial validation DC anchors; later snapshots cannot determine selection. The rate baseline uses resolved prior head-training waves.

All three HMM seeds converged: seed 11 after 30 updates, 29 after 18, and 47 after 29. **Seed 47** was selected using training MAP objective only. HMM fitting used 10,767 events in four earlier segments; all seven transforms are training-only. The head stage refits the default HMM from the locked earlier source partition and verifies that the supplied HMM report reproduces it.

Both heads fitted **2,116 snapshots from 146 waves**, with **180 common validation DC anchors**. Both selected **lambda 10**. The historical rate was **27/148 = 0.18243243243243243**. Fitting opens no test replay files. Maximum original/reloaded logit difference was **0**; independent filtering also matches the reloaded model.

[ResearchArtifact](../../research/FuturesItiHmm/ResearchArtifact.cs) stores complete parameters, both heads/transforms, exact vocabulary/feature order, the full split manifest and its hash, source/calculation hashes, runtime and training protocol. Artifact SHA-256:

`6037b82f9d547ad5a288c5a747c68ae6e7dfc4be8d3967a66835dcce91c48458`

[Head tests](../../research/FuturesItiHmm.Tests/OutcomeHeadTests.cs) independently verify finite-difference gradients, weighted loss, stable logits ±1000, intercept treatment, both-class fitting, exact columns/transforms, all three supplied score fixtures, DC-only selection/ties/nonconvergence and independent metric arithmetic. [Artifact/partition tests](../../research/FuturesItiHmm.Tests/ArtifactAndPartitionTests.cs) check save/load inference, schema rejection, duplicate/overlapping/future partition prevention and UTC bounds.

[CausalReplayFilter](../../research/FuturesItiHmm.Replay/CausalReplayFilter.cs) calculates input-ready features before joining eventual labels. A future censored label cannot suppress an earlier forecast; only training/metric inclusion depends on resolved labels. A dedicated regression changes the future label between 0, 1 and censored and verifies identical alpha, features and score. The source-order fix also retains earlier rows sharing a terminal timestamp; both changes have regression coverage.

## C4 untouched evaluation and interpretation

The two test sessions contain **1,124,738 ticks**, **5,398 accepted HMM events** and **40 waves**. There are **528 numeric forecasts**: 40 initial DC anchors and 488 later snapshots. Outcomes were 14 first extensions, 25 stops first and 1 session cutoff. Labels are not cash P&L.

| Model | DC Brier | DC log loss | Later Brier | Later log loss |
|---|---:|---:|---:|---:|
| HMM + outcome head | 0.2574202065 | 0.7326489259 | 0.2556451245 | 0.7266357525 |
| Direct logistic | 0.2574815681 | 0.7328599766 | 0.2557162407 | 0.7268771594 |
| Historical rate | 0.2555788897 | 0.7264055160 | 0.2555788897 | 0.7264055160 |

The HMM improves DC Brier over the direct comparator by only about **0.00006136** and later Brier by **0.00007112**. The historical-rate baseline is better on both primary panels. Maximum predicted probability is **0.1876466355**; both locked p>=0.70 panels are empty. The high-probability research question therefore remains unsupported. No threshold or lambda was changed after examining these results.

[ResearchMetrics](../../research/FuturesItiHmm/ResearchMetrics.cs) reports both declared panels, all ten calibration bins, counts/masses, coverage/unavailable reasons, paired baseline comparisons, high/lower-probability, direction, EMA-context and ADX cohorts. Stable log loss uses original finite logits without clipping. Empty panels remain InsufficientEvidence. Whole-session bootstrap uses 2,000 resamples, seed 20261129, preserving repeated block occurrences and within-wave weights. Brier/log-loss/ECE intervals and paired Brier-difference intervals are descriptive, especially with only two test sessions; they are not confirmatory significance claims.

The independent [Python verifier](../../research/verify_pilot.py) imports no C# library. It rebuilt actual source OHLC/EMA/ATR/ADX/context/masks, replayed every-tick stops and all 40 terminal identities, checked nearest extension probes, recalculated all 5,398 forward steps and 528 head scores, verified training-only head transforms and DC-anchor lambda selection, and recomputed both panels/all bins. Maximum alpha difference in the final runs was **8.88e-16**, below 1e-10. Raw decimal indicators/posteriors/scores use 1e-10 checks; long accumulated sequence log likelihood uses absolute 1e-8 to allow summation roundoff across thousands of events. Independent and C# metrics agree within 1e-10.

## Repeatability and retained evidence

Executed with .NET SDK **11.0.100**, runtime **10.0.11**, target **net10.0**, and Python **3.12**:

```powershell
./research/Run-Pilot.ps1 -Manifest research/pilots/november-2025/manifest.json -OutputRoot .test-results/a-new-hmm-run -VerifyReproducibility
```

The executed completion run used `research/pilots/november-2025/manifest.json` (byte-identical to `.test-results/hmm-c2/locked-pilot-manifest-v4.json`) and output `.test-results/hmm-final-verified`. Its [reproducibility receipt](../../.test-results/hmm-final-verified/reproducibility.json) records all 27 matching files; [TRX](../../.test-results/hmm-final-verified/tests/numerics.trx) records 92/92 passing tests. Both `first` and `repeat` contain the replay, complete model, candidate/fit reports, traces, scores, pilot report and independent verification JSON. The Python audit is explicitly scoped to this ordinary November EST pilot rather than silently treating it as a universal calendar implementation.

The [on-demand script](../../research/Run-Pilot.ps1) requires a new output directory under `.test-results`, preserves existing evidence and aborts downstream stages on a failed prerequisite. A successful replay/fit does not bypass numerical or independent verification. No GitHub Actions workflow was added.

All C0–C4 technical gates are closed for the declared first-round scope. The design/specification mathematical hashes remain unchanged. Probability-led execution, comparison economics, new confirmatory holdouts, live integration and production readiness remain separate later work.
