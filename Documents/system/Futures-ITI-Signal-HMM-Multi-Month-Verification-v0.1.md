# Multi-month actual-HMM verification

2026-11-30 · Research only · Four matched model families · Separate chronological validation

The actual three-state HMM was trained on six months of native ITI events. The complete probability model is responsive throughout waves, but learned sequence memory adds almost no demonstrated advantage over the matched direct and no-memory controls. This is an expansion of the actual HMM experiment, not a relabeling of the earlier indicator-only logistic comparison.

## Chronology and data separation

| Purpose | Calendar block | Sessions | Evidence used |
|---|---|---:|---|
| HMM scaling, Baum–Welch and occupancy | Nov 2025–Apr 2026 | 119 | 346,390 native events |
| Probability-head parameters/transforms | May–Jun 2026 | 41 | 1,099 waves / 310,033 snapshots |
| Head regularization selection only | Jul–Aug 2026 | 42 | 1,216 waves / 311,937 snapshots |
| Reserved validation only | Sep–Oct 2026 | 37 | 1,005 waves / 306,643 snapshots |

No head-fitting, tuning or validation dates enter HMM standardization, EM or occupancy. No tuning or validation observations enter head parameter estimation or transforms. Tuning selects lambda without refitting; all four model hashes are frozen before validation scoring. The archive and September/October outcomes have prior research exposure, so this is descriptive reserved validation, not a pristine prospective holdout.

The same 239 qualified source sessions and 114,795,167 original ticks are retained. The prior one calendar exclusion and 18 strict replay exclusions remain unchanged. There are no new performance-driven exclusions or shifted dates. The first native event of each source session follows the existing detector initialization convention; HMM state resets at session boundaries.

## Actual HMM and controls

The unchanged engine uses three hidden states, six canonical ITI event categories, five context categories and seven masked continuous inputs: direction, ADX strength/change, DI balance, two ATR-normalized EMA gaps and log interarrival. ATR14 and EMA20/50/200 use completed five-minute bars; OHLC ADX14/DI uses completed one-minute bars with the existing simulated close-plus-one-second availability.

All three original seeds converge: seed 11 in 36 updates, 29 in 33, and 47 in 35. Training MAP per event selects seed 11; no trade outcomes or later-period scores select the HMM. Independent final training log likelihood is -2,379,288.091103 and penalized objective -2,379,439.540587.

Forecasts use causal forward alpha only, updated once per native event and held between events. Current price, target/stop geometry, completed indicators and event age continue to refresh. The no-memory control shares the selected emissions and standardizer but uses the training-only smoothed occupancy prior for its initial distribution and every transition row. Its posterior consequently depends on the current event rather than event-sequence memory. Training smoothing is never a forecast feature.

Geometry alone has one log stop-clearance/target-gap feature. The direct model has 23 current geometry, event, indicator, context and timing features. HMM and no-memory heads add the corresponding two posterior coordinates to those same 23 inputs. All four use identical ready snapshots, outcomes and phase-balanced weights. The extension-first probability is produced by the supervised head, not by interpreting an HMM state probability as extension probability.

## Solver amendment before validation

The original projected-gradient bank is preserved. Its three weakest penalties (1e-6, 1e-5 and 1e-4) reached the 10,000-update cap in each 25-feature head; 26 of 32 candidates originally converged. Independent original-row gradients confirm those were real numerical failures. The posterior features strongly overlap the already supplied direction feature: the HMM pair explains 97.34% of its head-training variance and the no-memory pair 99.27%. This supports poor conditioning as a solver explanation, rather than treating failed optimization as evidence against HMM information.

A separate [solver amendment](../../research/pilots/hmm-year-v1/optimizer-amendment.json) was frozen before amended fits and before any actual-HMM validation predictions or scores. It uses the existing L-BFGS solver for the same convex weighted logistic plus L2 objective. Feasible solutions must satisfy the original nonnegative geometry coefficient and independently checked projected-gradient tolerance of 1e-6. Negative slopes are never clipped; any boundary fallback retains the combined 10,000-update budget. Data, weights, features, priors, lambda grid and selection rule are unchanged.

All 32 amended candidates converge and pass certificates. Tuning still selects 1e-6 for geometry and 0.01 for all other families. Thus the selected regularization is not forced by the original weak-penalty failures. The amended bank was declared the sole evaluation bank before validation; the original bank was not compared on validation to choose a winner. This is numerical stationarity to the stated tolerance, not bitwise identity of finite-iteration coefficients.

## Matched validation results

Lower error is better. Primary scores average initial-DC Brier and phase-balanced later Brier. Actual-clock scores give each ready unresolved source tick unit weight.

| Model | Initial DC Brier | Later Brier | Primary joint Brier | Actual-tick Brier | Actual-tick log loss |
|---|---:|---:|---:|---:|---:|
| Geometry alone | 0.162224 | 0.100117 | 0.131171 | 0.169465 | 0.521800 |
| Geometry + direct inputs | 0.163948 | 0.096725 | 0.130336 | 0.165220 | 0.508827 |
| Geometry + direct inputs + HMM | 0.163875 | 0.096706 | 0.130290 | 0.165188 | 0.508728 |
| Geometry + direct inputs + no-memory | 0.163943 | 0.096733 | 0.130338 | 0.165235 | 0.508885 |

All four are scored on 4,288,209 ready ticks across the same 1,005 waves and 37 sessions. HMM has 2.524% lower actual-tick Brier than pure geometry, but the direct model already achieves 2.505% lower error. HMM improves on direct by only 0.0193%, and on no-memory by 0.0283%. These are relative reductions in Brier error, not percentage-point gains in probability or trading returns.

The descriptive 2,000 whole-session paired bootstrap intervals include zero: HMM versus direct actual-tick Brier gain [-0.00005488, +0.00012180]; versus no-memory [-0.00001476, +0.00011234]. Even the larger point gain over geometry has an interval including zero. Independent Python resampling gives the same uncertainty conclusion with its own PRNG. Primary joint memory comparisons also include zero. There is no persuasive incremental sequence-memory result on this split.

The extra direct inputs improve the later-wave point score while worsening initial-DC error against geometry. The HMM memory increment remains tiny in both panels. This experiment does not isolate which direct input causes that improvement; it must not be attributed solely to EMA, ADX or HMM memory.

## Probabilities throughout every wave

All 1,005 ready validation waves have per-model actual-tick first/last/minimum/maximum/range and separate terminal outcomes in `evaluation/real-wave-trajectories.jsonl`. The median HMM within-wave range is 37.99 percentage points, with a minimum of 6.76 points and maximum 90.21 points. The model is not trapped around 18%. These ranges measure responsiveness, not accuracy; actual paths need not be monotone because geometry and other inputs change. Fixed-other-input geometry monotonicity was verified separately.

The following independent boundary panels give one vote per wave at its first eligible unresolved visit. Panels overlap and must not be added together. The observed rate is eventual native first extension before the carried stop/opposite DC/cutoff, not P&L.

| First boundary visit | Waves | HMM mean prediction | Observed extension-first rate |
|---|---:|---:|---:|
| Within 0.25 points of extension | 216 | 83.54% | 93.98% |
| Within 0.25 points of stop | 824 | 3.06% | 4.25% |
| Within 0.1 DC-threshold units of extension | 238 | 76.35% | 84.87% |
| Within 0.1 DC-threshold units of stop | 849 | 7.05% | 7.07% |

The expected boundary behaviour is present: probabilities are high near extension and low near the stop. Near extension they are still underconfident: 83.54% forecast versus 93.98% observed at the first quarter-point visit. At the actual tick clock the HMM mean forecast is 20.41% against 23.37% observed, with ECE 3.18 percentage points. A close overall initial-DC mean (20.72% forecast versus 20.20% observed) does not establish subgroup calibration; DC ECE is 5.24 points. No probabilities were recalibrated on validation.

## Fixed chronological worked examples

These are the first chronological ready validation waves with numeric DC anchors in each direction/outcome category, selected without searching for attractive curves. The table uses every-real-tick endpoints; the chart/CSV exports use native events, the first tick of each second and mandatory first boundary visits. Consequently their last sampled row can precede the last real tick. `evaluation/complete-wave-traces.jsonl` preserves every ready tick and coefficient contribution for the four examples, plus separate terminal records.

| Direction | Observed result | Real ready ticks | HMM initial | HMM last preterminal | HMM real min–max | Chart / sampled indicator data |
|---|---|---:|---:|---:|---|---|
| Down | FirstExtension | 976 | 21.71% | 83.01% | 13.30–83.09% | [chart](../../.test-results/hmm-year-v1/examples/down-FirstExtension.png) / [CSV](../../.test-results/hmm-year-v1/examples/down-FirstExtension.csv) |
| Up | StopFirst | 2,023 | 29.24% | 14.00% | 7.34–71.44% | [chart](../../.test-results/hmm-year-v1/examples/up-StopFirst.png) / [CSV](../../.test-results/hmm-year-v1/examples/up-StopFirst.csv) |
| Down | StopFirst | 1,054 | 22.31% | 4.45% | 4.45–46.48% | [chart](../../.test-results/hmm-year-v1/examples/down-StopFirst.png) / [CSV](../../.test-results/hmm-year-v1/examples/down-StopFirst.csv) |
| Up | FirstExtension | 3,525 | 30.15% | 89.99% | 9.36–90.58% | [chart](../../.test-results/hmm-year-v1/examples/up-FirstExtension.png) / [CSV](../../.test-results/hmm-year-v1/examples/up-FirstExtension.csv) |

CSV columns include completed five-minute ATR and EMA values/state, one-minute ADX/change and DI balance, locked DC threshold, carried stop/extreme/tightening, projected extension, native event mode, filtered state probabilities and all four probability forecasts. HMM/direct/no-memory curves overlap closely because their predictions are similar. All 271 chart/CSV forecast rows and indicator/stop/target values independently match the evaluator to maximum probability difference 2.22e-16.

![Upward extension-first example](../../.test-results/hmm-year-v1/examples/up-FirstExtension.png)

![Downward stop-first example](../../.test-results/hmm-year-v1/examples/down-StopFirst.png)

## EMA-state checks

Pure EMA states below use the ordering of completed five-minute EMA20/50/200, independently of ADX. Joint context is evaluated separately. These are initial-DC cohorts, not causal comparisons or state-specific model selections.

| Direction | Pure EMA state | Waves | HMM mean probability | Observed extension rate |
|---|---|---:|---:|---:|
| Up | Bearish stack | 223 | 23.81% | 27.80% |
| Up | Mixed/equal | 118 | 24.23% | 18.64% |
| Up | Bullish stack | 163 | 25.07% | 19.02% |
| Down | Bearish stack | 218 | 16.78% | 16.97% |
| Down | Mixed/equal | 116 | 17.13% | 17.24% |
| Down | Bullish stack | 167 | 17.48% | 18.56% |

All six strict EMA orders plus equality, both directions, joint contexts and DC/later panels for all four models are in [the 240-row state comparison](../../.test-results/hmm-year-v1/validation-state-comparison.csv). Conditional cells, event-age panels, per-session coverage and first-boundary calibration are retained in the independent validation audit. The bullish-up group remains overpredicted; expanded HMM training does not establish a bullish-EMA advantage.

## What HMM memory contributes

Across actual ticks the separately fitted HMM and no-memory forecasts differ by only 0.0495 percentage points on average (maximum 1.203 points). Replacing only alpha in the fixed HMM head with no-memory alpha changes forecasts by 0.0194 points on average (maximum 1.408 points). The conditional swap is an interpretation check, not a physically realizable alternative market path. State posteriors themselves sometimes differ substantially; their maximum L1 distance is 1.9005. Therefore memory is not mathematically zero, but its fitted probability contribution is small.

Two selected states have direction means +1 and -1 with standardized direction variance at the 1e-4 floor; the third has training occupancy 4.15% and is almost entirely the existing bearish joint context. These are observed fitted-state diagnostics, not a license to name the states success/failure regimes. Training likelihood learns to explain observations, not directly the eventual extension label. The independently measured overlap with direct inputs provides a plausible explanation for limited incremental information; this experiment does not prove that all HMM designs lack useful memory.

## Verification, limits and reproduction

- Existing research suite: 131 passed, zero failed/skipped. New runner fixtures cover fitted artifact roundtrip, causal forwards, 1/23/25-feature parity, scalar contribution arithmetic, memory swaps, whole-wave accounting and feasible/boundary KKT cases. Independent Newton fixtures reject naive clipping of infeasible slopes.
- Independent HMM audit reconstructs all 346,390 training emissions/forwards/backward occupancy, training-only scaling, source hashes and seed selection.
- Independent fit audit checks all 32 candidate tuning scores and selected original-row weights/transforms/loss/gradients; no tuning/validation refit.
- Independent validation audit checks all 106,353 native updates and 306,643 union forecasts: 1,226,572 exported model logits/probabilities, all EMA/context/phase calibration, first-boundary flags and all 1,005 wave endpoints/range summaries.
- Actual-clock prediction generation scores every one of the 4,288,209 ready ticks. Independent checking verifies source counts, session/pooled/calibration identities, state partitions, endpoints and sample containment; it does not perform a second raw-tick replay or independently recompute unseen-tick extrema.
- All confidence intervals are descriptive session-block resampling on one previously explored archive split. No live trading, entry-trigger backtest, financial P&L claim or production integration is part of this study.

Use [Run-HmmYear.ps1](../../research/Run-HmmYear.ps1) with a new `.test-results` output directory to reproduce the amended pipeline. Existing facade/source hashes must verify. The wrapper runs metadata checks, core/runner tests, event shards, three HMM seeds, causal clocks, four certified heads, freezes and independent audits. Its syntax/path/quoting checks passed; the equivalent individual stages were exercised in this run rather than launching a redundant second full-year run. Plot dependencies are isolated under this experiment’s `plot-deps/` and recorded in `plot-dependencies.json`; the core research/auditor calculations use the existing unchanged numerical engine and standard library.

```powershell
pwsh -NoProfile -File research/Run-HmmYear.ps1 -OutputRoot C:/repos/IFM/.test-results/hmm-year-repeat
```

Frozen identities:

- Manifest: `e1b223e92091a4cf1793ebf0ea32944fd5f0e65e9c5d50ab75223c740d8e0780`
- Original protocol: `164039917fdfaf74022d57e92dc2b140070a4d468dca1fdfb3ad48c291d38493`
- Pre-validation solver amendment: `1fbe4088b32e94b788d916e4814523a55db85a78071d19719731a6e9e6b30b6c`
- Selected HMM: `a6795e878f43bff72bd42687884bceea848374852a0fbe09438c737dd642ce25`
- Four-model freeze: `be0d540a6d4f387ab2ff71e14e89def5945bf93090ae4ea82038cf3a1863a15a`

Primary evidence: [comparison summary](../../.test-results/hmm-year-v1/comparison-summary.json), [HMM audit](../../.test-results/hmm-year-v1/independent-hmm-audit.json), [head audit](../../.test-results/hmm-year-v1/independent-head-audit.json), [validation audit](../../.test-results/hmm-year-v1/independent-validation-audit.json), [metadata guide](../../research/pilots/hmm-year-v1/README.md), [model diagnostics](../../.test-results/hmm-year-v1/model-diagnostics.json) and [conditioning diagnostics](../../.test-results/hmm-year-v1/head-conditioning-diagnostics.json).

All 440 protected pre-existing research/document files remain unchanged. New code and artifacts are isolated research additions. Production actors, Rust UI, market-data services, CI, development financial data and archival input files were not changed.
