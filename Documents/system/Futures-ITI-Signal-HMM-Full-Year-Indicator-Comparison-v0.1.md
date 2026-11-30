# Full-year EMA and ADX probability comparison

2026-11-29 · Research only · Separate fitting, tuning and reserved validation

## What changed

The previous 13-session fit was a bounded numerical/development pilot. It was not a limit on the available archive and was too small for reliable state-specific conclusions. This experiment expands the four probability-head comparisons across the complete November 2025–October 2026 archival period. It does not retrain or integrate the production HMM or trading system.

| Role | Fixed calendar block | Qualified sessions | Resolved waves used |
|---|---|---:|---:|
| Fit parameters and transforms | Nov 3, 2025–Jun 30, 2026 | 160 | 4,494 |
| Tune regularization only | Jul–Aug 2026 | 42 | 1,216 |
| Reserved validation only | Sep–Oct 2026 | 37 | 1,005 |

Fitting uses 1,239,037 sampled observations from 4,494 waves, up from 98,140 observations / 366 waves in the previous final fit. The effective outcome cases are waves, not the correlated snapshots. The model parameters and training transforms use Fit only; tuning does not refit them. All four selected model hashes were frozen before validation scoring. No validation outcomes were used to choose lambda, change features, shift dates or refit parameters.

The archive has prior strategy exposure. “Reserved validation” means held apart for this comparison; it is not a claim that this archive is pristine, previously unseen data.

## Overall validation results

There are 306,643 common sampled validation forecasts and 4,288,209 common real-tick forecasts across 37 sessions. Lower scores are better.

| Model | Joint DC/phase-later Brier | Actual-clock Brier | Actual-clock change vs geometry |
|---|---:|---:|---:|
| Geometry alone | 0.130905 | 0.169267 | Reference |
| Geometry + EMA | 0.131318 | 0.169706 | 0.26% worse |
| Geometry + ADX | 0.131652 | 0.169696 | 0.25% worse |
| Geometry + both | 0.132175 | 0.170145 | 0.52% worse |

Geometry alone has the lowest Brier and log loss. All three additions have slightly worse point estimates. Actual-clock whole-session paired bootstrap intervals all include zero. Primary joint intervals include zero for EMA; ADX and both are negative on that research-weighted metric. This does not establish a universal causal disadvantage of the indicators. It provides no demonstrated advantage for these encodings on this reserved period.

All eight lambdas converged in all four models; tuning selected 0.000001 for each. No grid or optimizer limit was changed after validation. Exact bitwise feature-vector/label coalescing accelerates optimization after wave weights are assigned; independent checks against the original uncollapsed data reproduce means, scales, objectives and projected gradients.

## Pure EMA state: observed outcomes at DC

These are pure 5-minute EMA orderings, independent of ADX: bullish stack is EMA20>EMA50>EMA200; bearish stack is the reverse; mixed/equal covers other orders. Each initial DC belongs to one row. The observed result is first native extension before carried stop/opposite DC/cutoff, not trading P&L.

| Wave direction | EMA state at DC | Waves | Extensions | Observed extension rate | Geometry + EMA mean prediction |
|---|---|---:|---:|---:|---:|
| Up | Bullish stack | 163 | 31 | 19.0% | 24.2% |
| Up | Mixed/equal | 118 | 22 | 18.6% | 24.4% |
| Up | Bearish stack | 223 | 62 | 27.8% | 22.7% |
| Down | Bullish stack | 167 | 31 | 18.6% | 22.7% |
| Down | Mixed/equal | 116 | 20 | 17.2% | 24.9% |
| Down | Bearish stack | 218 | 37 | 17.0% | 24.2% |

For upward waves, bullish EMA order gives 31/163 extensions (19.0%) versus 22/118 (18.6%) under mixed/equal EMAs: no clear descriptive advantage. Bearish-stack upward reversals extend more often in this sample (62/223, 27.8%), but other conditions differ; this is not a causal result or an entry rule. Downward waves under a bearish stack extend in 37/218 cases (17.0%), close to mixed/equal downward waves at 20/116 (17.2%).

The report also evaluates every strict EMA ordering separately, plus equality, rather than hiding all mixed states in one evaluation cohort. Both wave directions are retained. Later snapshots may let one wave visit multiple states, so later per-state wave counts must not be added as independent cases.

## Prediction accuracy within each pure EMA state

Brier scores below use initial DC forecasts only. Small differences remain descriptive; overall models were not selected independently within each state.

| Direction | EMA state | Geometry | + EMA | + ADX | + Both |
|---|---|---:|---:|---:|---:|
| Up | Bullish | 0.156241 | 0.156274 | 0.156436 | 0.156262 |
| Up | Mixed/equal | 0.154048 | 0.155021 | 0.153896 | 0.155243 |
| Up | Bearish | 0.202468 | 0.203504 | 0.205096 | 0.206399 |
| Down | Bullish | 0.153693 | 0.152782 | 0.155088 | 0.154345 |
| Down | Mixed/equal | 0.146953 | 0.148551 | 0.147013 | 0.149027 |
| Down | Bearish | 0.145402 | 0.146076 | 0.147254 | 0.148051 |

EMA modestly improves the initial-DC score for downward waves in a bullish EMA stack, while worsening or barely changing the other broad state groups. That local observation does not reverse the overall result or establish a robust state-specific model advantage. All six strict orders/equality, later-wave metrics, prediction means and wave/session counts are in `validation-state-comparison.csv` and the full evaluation JSON.

## The earlier strongly bullish versus rangebound question

The old joint context labels combine EMA with ADX/DI. Strongly bullish means bullish EMA stack, ADX>=25 and +DI>-DI; rangebound means ready ADX<20. It is not a pure EMA-state comparison. On reserved upward-wave DCs:

| Joint context | Waves | Extensions | Observed extension rate | Combined-model mean prediction |
|---|---:|---:|---:|---:|
| Strongly bullish (joint EMA/ADX) | 30 | 3 | 10.0% | 23.0% |
| Rangebound (joint context) | 184 | 39 | 21.2% | 24.9% |

The joint bullish validation group is still only 30 waves, below the earlier 50-wave directional support target. Its lower observed rate is not proof that bullish conditions cause worse outcomes. Pure bullish EMA order and joint strongly bullish context must remain distinct.

## Probability calibration qualification

Actual-clock geometry predictions average 17.8%, while the tick-weighted observed extension frequency is 23.4%. At initial DC, geometry forecasts average 23.7% against 20.2% observed. This population-dependent calibration gap remains material. More data does not turn a responsive curve into a calibrated probability automatically. Phase-balanced fitting and actual-tick evaluation are different populations; a future calibration experiment needs its own development procedure and separate validation. Nothing was recalibrated against this validation period.

## Source qualification and compatibility

All 258 source dates were inventoried before outcome inspection. Good Friday April 3 has no 09:30 forecast window and was calendar-excluded. Of 257 attempted dates, 18 fail the strict replay empty/missing-interval policy (9 fitting, 2 tuning, 7 validation), leaving 239 qualified sessions and 114,795,167 original ticks. Empty trade intervals are not automatically proof of corrupted data. The full failure ledger is preserved; no OHLC was invented, no date boundary shifted, and no exclusion was chosen from model performance.

Nine shortened candidates retain the pinned prior 12:45 ET research cutoff; normal cutoff is 15:55 ET. Some are later excluded by the same source checks. November 28 additionally has a documented exchange outage. The 22 October proof files use an older schema: local facade proofs add only the three missing identity/clock fields using pinned prior equality evidence. CSV/warmup files are read-only source links and originals remain unchanged.

Frozen parent manifest SHA-256: `477ed83ee2e59fec82e1ad515fa305347b9a0b0bc8120dac333023c2807566a1`. Qualified runtime manifest SHA-256: `e6773f8a35e806dd5315a3a5079883947175d1ec60d6637196b427f7243d57b1`. Root `model-freeze.json` pins all four models before evaluation.

## Tests, verification and reproduction

- Native runner build passed with zero warnings/errors. Self-tests cover literal feature values, direction/equality, pure EMA isolation from ADX, fine orderings and exact coalescing loss/gradient/transform parity.
- Independent metadata audit verifies chronology, unchanged source records, all 257 qualification attempts, immutable legacy proofs, explicit exclusions and all four pre-validation model hashes.
- Independent fitting audit reconstructs all 1,239,037 original observations, weighted training means/scales/loss/projected gradients, all 32 tuning scores and independent lambda selection. No tuning or validation refit occurs.
- The new adapter exactly matches 127,158 golden observations from the original 17-session pilot. No ambiguous floating-point EMA ordering cases were found.
- Independent validation audit matches all 306,643 forecast vectors/logits/probabilities and every broad/fine/joint state-direction cohort. A separate aggregate audit verifies 4,288,209 real ticks, all per-session metric sums/calibration, state partitions and whole-session uncertainty.

See [the frozen metadata guide](../../research/pilots/indicator-year-v1/README.md), [runner](../../research/FuturesItiHmm.IndicatorYear.Runner/YearRunner.cs), [repeatable command](../../research/Run-IndicatorYear.ps1) and [independent auditor](../../research/verify_indicator_year.py). New evidence is under `.test-results/hmm-indicator-year-v1/`: qualification ledger, qualified manifest, model freeze, per-model candidates, `evaluation/validation-summary.json`, `comparison-summary.json`, `validation-state-comparison.csv`, and the three independent audit JSON files.

No production actors, broker/order/fill paths, development financial data, Rust UI, CI or services were changed. All fitting and scoring are isolated research calculations over archived data.
