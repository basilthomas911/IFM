# Futures ITI HMM R0–R5 verification

2026-11-29 · Research only · Fresh evaluation blocked

## Scope and authority

The user's subsequent implementation request authorizes the R0–R5 work. [Design v0.14](Futures-ITI-Signal-HMM-Design-v0.1.md), [specification v0.7](Futures-ITI-Signal-HMM-Research-Specification-v0.1.md) and [plan v0.9](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md) remain immutable experiment inputs, with their exact hashes in [experiment.json](../../research/pilots/dynamic-v2/experiment.json). Their “Not started” status describes the freeze; this report records implementation status without changing the protocol after evaluation. The C0–C4 baseline, original reports and fitted files are preserved.

Everything implemented is under `research/`, apart from documentation. The existing pure native detector, EMA/ATR accumulators and trailing-stop calculation are reused without modifying their production files. There are no host, actor, NATS, database, broker, Rust UI, CI, order, fill, ledger or service-restart changes.

## Phase status

| Phase | Result |
|---|---|
| R0 | Implemented: frozen version-2 protocol, input/inspection registry, three forward folds, provenance, strict artifact schema and old-version rejection. |
| R1 | Implemented and actual development replay verified: two clocks, real-tick audit, causal union, per-wave terminal/new-DC roles, data inventory. Evidence remains ExploratoryOnly. |
| R2 | Implemented: all seven families, all eight regularization values where applicable, weighted transforms/loss, constrained optimizer, any-fold exclusion, independent family champions and final refits. |
| R3 | Implemented: independent numerical/oracle tests, source audit, conditional influence checks and actual complete-wave reports. |
| R4 | **Blocked: UnseenDataUnavailable.** No certified fresh block was opened, evaluated or substituted with inspected development data. |
| R5 | Technical verification passed: 131 tests, independent audits of both complete runs and 182 byte-identical JSON/JSONL evidence files. Full fresh-data closure remains blocked on R4; R5 is not claimed complete for unseen predictive validation. |

The blocker is provenance, not a failure to achieve a favorable model output. The archive inventory contains 258 dates with prior strategy reuse. Seventeen already inspected HMM sessions are deliberately development data; the other dates have unverified freshness. Prior reuse is not proof that every outcome was inspected, but the available evidence cannot certify a new uninspected holdout. A documented, separately frozen calendar block is needed to finish R4. No paid download or inference about historical inspection was silently authorized. The initial fresh evidence target is 20 complete sessions.

## Data and training evidence

- Replayed 11,346,718 original ticks, 47,822 accepted genuine ITI events and 482 waves across 17 known development sessions. Initialization events remain excluded from the HMM/episode observations.
- Scored 2,953,985 ready real ticks and selected 127,158 causal union snapshots. All active head inputs were ready in this qualified sample; broader baseline-only input coverage adds zero ticks.
- The HMM trains only on November 3–6, 2025: 10,767 events; selected seed 47. Identical earlier prefixes across folds safely reuse the same training-only fit within a run. The entire fit is repeated from scratch in a new isolated run.
- Final head fitting uses the 13 strictly later development sessions: 98,140 snapshots, 366 waves, 88 successes and 278 failures. Training mass is one per eligible wave; snapshots are not independent outcome cases. All 366 waves have numeric initial DC anchors.
- Global evidence targets (1,000 waves, 20 fitting sessions and 100 of each outcome) are not met. The artifact/report is ExploratoryOnly and boundary-support qualifications remain explicit. These limits do not invalidate mathematical implementation, but prevent stronger predictive claims.

Training uses PhaseBalanced/v2. Validation selects on the declared half-DC/half-phase-later objective. RealTick/v1 separately reports the actual forecast clock with weight one per real source-row/wave observation, fixed reliability bins, session bootstrap and first-visit boundary panels. Neither weighting convention silently substitutes for the other. Empty cells/bins are not evidence: BothNear has no observed support in these paths; cell weighting uses nonempty cells only.

## Model selection

Each family tunes its own lambda on every required development fold. Nonconvergence in any fold excludes that candidate from aggregate selection; no averaging over successful folds alone is permitted. Every eligible family champion is frozen and refitted before any possible fresh evaluation. Of 49 family/lambda candidates, 40 are eligible across all folds; nine weakly regularized geometry candidates are excluded for nonconvergence within the frozen iteration limit. Their diagnostics remain visible; neither limits nor cohorts were changed to rescue them.

| Family | Selected lambda | Mean joint validation Brier |
|---|---:|---:|
| Rate | None | 0.2099288864 |
| Geometry only | 0.000001 | 0.1634990503 |
| Legacy direct | 0.00001 | 0.1648588253 |
| Geometry direct | 0.001 | 0.1613626692 |
| Legacy HMM | 0.001 | 0.1636378045 |
| Geometry no-memory | 0.01 | 0.1611438524 |
| Geometry HMM | 0.01 | 0.1611399953 |

Geometry HMM is the rule-selected winner, but the difference from the no-memory model is only about 0.00000386 Brier. This is not persuasive evidence of incremental sequence-memory value. Fresh gains against both matched controls and adequate support remain required. Numerical correctness, probability variation and HMM contribution are separate conclusions.

## Throughout-wave calculations

The HMM advances once per genuine native event. Real price-only ticks hold both state posteriors and refresh current head geometry, completed 5-minute EMA/ATR, completed 1-minute OHLC ADX/DI, event age and remaining time. A resolved wave gets no further forecast, while a genuine new DC on the same source tick may start a new wave forecast after the single HMM update. Stops with no ITI event remain visible.

The fitted log-ratio slope is constrained nonnegative, with zero allowed. Fixed-context target/stop sensitivity is tested; monotonicity throughout an actual changing wave is not asserted. No coefficients or probabilities are adjusted to make the curves attractive.

The previously examined November 24 examples now produce these **fitted development outputs**, not independent calibration evidence:

| Wave | Initial DC probability | Last preterminal probability | Observed outcome |
|---|---:|---:|---|
| Up, DC price 6660.75 | 36.5771% | 91.3345% at 6665.75, 0.25 points below projected extension | FirstExtension |
| Down, DC price 6664.50 | 19.4574% | 1.2447% at 6669.00, 0.14784 points from carried stop | StopFirst |

The final down-wave forecast is a real price-only observation 13.4805 seconds after the last ITI event. No synthetic event was needed. Complete traces contain current versus last-emission inputs, alpha, target/stop/latch, logits and probabilities, plus separate observed terminal records. Development-wide metric panels include fitting periods and are descriptive; they must not be presented as fresh performance.

## Tests and independent checks

The Release research suite passes **131 tests**, including the original 92 and 39 revised cases. The runner build has zero warnings and zero errors. Evidence is in `.test-results/hmm-dynamic-v2-final/tests/research.trx`.

| Contract | Evidence |
|---|---|
| R-T01 | Held/advanced alpha, real-tick inputs and age, duplicate-event rejection, same-tick terminal/new-DC roles, no-event stop, union flags/dedup and missing inputs. |
| R-T02 | Frozen inspection/forward-fold/calendar checks, reused/unknown holdout rejection, training-only HMM prefix, qualified source hashes and independent current-indicator reconstruction. |
| R-T03 | Independent finite-difference gradients, scalar optimum by bisection, active-bound KKT/nonconvergence, exact feature dimensions, weighted transforms, finite extremes and serial/parallel arithmetic parity. |
| R-T04 | Independent phase/metric fixtures and weighted-population counterexample, all-fold eligibility, family/lambda ties, missing-panel handling, duplicate split-weight invariance and independent selection audit. |
| R-T05 | Independently solved static fair-walk hitting equations; six exhaustive 4,096-path native experiments versus an independent backward DP with direction-specific initial triggers. |
| R-T06 | Direct-model alpha neutrality, state-reference permutation parity, geometry/current-indicator/context swaps, first-visit calibration and full actual physical-path traces. |
| R-T07 | Version-2 schema/load/constraint checks, empty/flat/missing-control decisions, original/reloaded model logit difference 0, independent provenance audit and isolated rerun checks. Fresh closure remains blocked. |

Both standard-library Python audits pass. Each independently verifies all 127,158 sampled source/indicator/stop snapshots, causal forward and no-memory posteriors, 21 champion/fold primary metrics, weighted final transforms/objectives and 15,230 complete-wave forecast rows. The independent selection audit also reproduces all family champions and the overall winner from the complete all-fold eligibility/tie rules. It imports no C# numerical implementation. The audit verifies that 63 protected historical files remain unchanged. Conditional swaps are explicitly distinguished from physically consistent market paths. Both runs also expand all 15,230 retained complete-wave forecast rows into raw and standardized head features, each coefficient contribution, intercept, logit and probability for every champion, checking every logit against the original C# trace. Model/inspector hashes are embedded in the calculation trace.

The frozen SyntheticLearning/v1 generator, seeds and held-out likelihood acceptance remain unchanged. Improved development numbers do not replace that engine test or satisfy fresh market validation.

## Reproduce and inspect

See the [dynamic experiment guide](../../research/pilots/dynamic-v2/README.md) and [runner](../../research/Run-DynamicResearch.ps1). Supply a new directory below `.test-results`; old evidence is never deleted or overwritten. The independent audit also requires the preserved C0–C4 native event reference files and qualified source archive identified in the manifest/provenance bundle.

The current evidence root is `.test-results/hmm-dynamic-v2-final/`. Its `reproducibility-complete.json` records 182 byte-identical files, including the expanded calculation traces. The fitted model SHA-256 is `0e8a8bc5631ab2f0f6d09396f8ccde684432dbebc3fafefd7d6d0c7843a888ab`. Examine `selection.json`, `model.json`, `support.json`, `validation-real-tick.json`, `development-audit.json`, `development-full-waves.jsonl`, `development-calculations.jsonl`, `counterfactual-influence.json`, `fresh-evaluation.json` and `independent-verification.json` inside each isolated run. Exit code 3 means the numerical/development run finished with the explicit fresh-data blocker; it is not a successful unseen evaluation.

Early serial profiling runs were interrupted and preserved separately. SIMD and fixed-partition evaluation plus bounded independent candidate parallelism improved execution time without changing the loss, optimizer rules, grid or iteration limits. Fixed reduction order and independent serial-parity tests guard reproducibility. No protocol was tuned against a fresh test.
