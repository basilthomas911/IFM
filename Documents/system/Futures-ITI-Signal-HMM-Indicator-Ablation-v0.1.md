# Geometry, EMA state and ADX research comparison

2026-11-29 · Research only · Previously inspected development data

## Result

Geometry remains the strongest simple benchmark. EMA state worsened prediction error in this comparison. ADX produced a small, inconsistent Brier improvement but worsened log loss. Combining both did not improve on geometry alone. These findings apply to the declared feature encodings and additive logistic models; they do not establish universal causal effects or fresh predictive performance.

| Model | Primary joint Brier | All-real-tick Brier | Real-tick Brier change vs geometry | Mean absolute probability change |
|---|---:|---:|---:|---:|
| Geometry alone | 0.163499 | 0.172077 | Reference | — |
| Geometry + EMA state | 0.170137 | 0.175705 | 2.11% worse | 2.93 percentage points |
| Geometry + ADX | 0.162481 | 0.171675 | 0.23% better | 6.77 percentage points |
| Geometry + both | 0.170526 | 0.173782 | 0.99% worse | 7.46 percentage points |

Lower Brier and log loss are better. Probability change is the mean absolute difference from the geometry model, not an increase in success probability or accuracy. Each model is independently refitted/tuned, so shifts include changes to its geometry coefficient and intercept.

## What each group added

- **EMA state:** primary Brier was 4.06% worse, with deterioration in all three folds. Actual-clock probabilities moved by 2.93 percentage points on average, while error was 2.11% worse. This encoding did not add useful prediction quality here.
- **ADX:** primary Brier was 0.62% better, but the gain came from F1; F2 and F3 worsened. Actual-clock Brier improved just 0.23% despite probabilities moving by 6.77 points on average. Actual-clock log loss worsened from 0.525498 to 0.531041. This is not a consistent demonstrated benefit.
- **Both:** primary Brier was 4.30% worse and actual-clock Brier 0.99% worse. Probabilities moved by 7.46 points on average. Bigger adjustments did not make predictions more accurate.

All three actual-clock paired session-bootstrap Brier-gain intervals include zero. The primary phase-balanced bootstrap gives negative intervals for EMA and both, while the ADX primary interval also includes zero. Uncertainty differs across scoring populations; no fresh-validation claim follows.

| Addition | Actual-clock Brier gain vs geometry (positive is better) | Descriptive 95% session interval |
|---|---:|---:|
| Geometry + EMA state | -0.003628 | [-0.009493, 0.000536] |
| Geometry + ADX | 0.000402 | [-0.007332, 0.006460] |
| Geometry + both | -0.001705 | [-0.012011, 0.006878] |

Adding EMA on top of ADX worsened real-tick Brier by 0.002108. Adding ADX on top of EMA improved it by 0.001923, but still did not beat geometry alone. Both marginal comparisons remain uncertain under session resampling.

## Controlled comparison

The [frozen protocol](../../research/pilots/indicator-ablation-v1/protocol.json) was written before fitting. Three subagents handled isolated runner implementation, independent numerical/statistical audit and all-real-tick evaluation. Four model jobs ran concurrently; every arm used identical labels, waves, source rows, folds, weights and optimizer rules.

- Geometry: ln(normalized carried-stop clearance) minus ln(normalized projected native-extension gap), with nonnegative slope and zero allowed.
- EMA group: completed 5-minute EMA20/50/200 gaps normalized by latest completed 5-minute ATR14, aligned to wave direction, plus pure aligned/opposed stack flags. Mixed/equality is the reference. This includes stack and gap information, not EMA slopes.
- ADX group: completed 1-minute OHLC Wilder ADX14 strength/100, adjacent ready change/100 and wave-aligned DI balance. It is a strength/change/direction group, not strength alone.
- The combined arm concatenates the two groups. There are no EMA–ADX interactions, HMM posteriors, joint Context categories, event modes, age, time remaining or other added covariates. Joint Context was excluded because it would mix ADX into the EMA-only arm.

All eight frozen lambdas converged in each of the three folds for all four arms. Each arm independently selected its lambda using equal-fold mean half-DC/half-phase-later Brier, then log loss and the declared tie rule. Selected lambdas were geometry 0.000001, EMA 0.001, ADX 0.000001 and both 0.01. Weighted transforms use head-training observations only. Geometry-only exactly reproduces the previous G-only result to 1e-10.

The new geometry-plus-both arm is not the earlier full 23/25-feature direct/HMM model. That earlier model also included other covariates; its probabilities and scores should not be substituted for this controlled ablation.

## Data, checks and limits

Validation contains 220 resolved waves across eight sessions, 61,151 matched sampled forecasts and 1,699,535 matched real-tick forecasts. Primary scoring uses the existing phase-balanced wave policy; actual-clock scoring gives each eligible real tick unit weight. Tick observations are correlated; bootstrap blocks are whole sessions. The primary uncertainty audit resamples within folds to preserve equal-fold scoring.

The independent standard-library auditor passed all 96 eligible candidate/fold metric checks, 16 selected/final fit transform/objective/projected-gradient checks, independent lambda selection, feature-isolation fixtures and matched-cohort checks. The all-real-tick evaluator passed seven literal feature/direction/equality/contamination fixtures. A further independent check recomputed pooled/fold/session metrics, bins and source/model hashes.

These folds also selected regularization and were already inspected in earlier research. They are development comparisons, with possible selection optimism, not untouched test results. Final refits on 366 waves are retained only for development illustrations. The earlier global support limitations and missing certified fresh holdout remain.

## Probability examples

The [November 24 examples](../../.test-results/hmm-indicator-ablation-v1/real-tick/nov24-wave-examples.json) distinguish F3 validation-head forecasts from final-refit in-sample illustrations. The following use the F3 validation head:

| Point | Geometry | + EMA | + ADX | + Both |
|---|---:|---:|---:|---:|
| Up: DC at 6660.75 | 25.98% | 22.23% | 27.75% | 23.93% |
| Up: 0.25 points from extension at 6665.75 | 84.11% | 79.76% | 78.12% | 62.54% |
| Down: DC at 6664.5 | 25.98% | 27.83% | 19.82% | 22.62% |
| Down: Last preterminal quote at 6669.0 | 0.29% | 0.37% | 0.30% | 0.98% |

The up wave subsequently extended; the down wave hit its stop. These two examples explain how predictions changed, not whether a group generalizes.

## Files and reproduction

Evidence root: `.test-results/hmm-indicator-ablation-v1/`. Each arm has its frozen protocol/model, 24 candidate/fold artifacts, selection, summary and matched prediction JSONL. Aggregate outputs include `comparison-summary.json`, `independent-ablation-verification.json`, `real-tick/real-tick-validation.json`, `real-tick/verification.json` and `real-tick/independent-aggregate-check.json`.

Runner: [Ablation.Runner](../../research/FuturesItiHmm.Ablation.Runner/Ablation.cs). Auditor: [verify_indicator_ablation.py](../../research/verify_indicator_ablation.py). Actual-clock evaluator: [TickAudit](../../research/FuturesItiHmm.Ablation.TickAudit/Program.cs). New outputs are isolated; previous experiment files and governing design/specification/plan are unchanged. No production, UI, service, database, broker, order, fill or CI integration occurred.
