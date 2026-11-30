# Futures ITI Signal HMM — C1 verification

Version 0.1 · 2026-11-29 · Research only · C1 passed

## Scope and result

Implemented backward recursion, posterior sufficient statistics, explicit Baum–Welch MAP updates, training-only standardization and reproducible multiseed fitting. The isolated library and local JSON runner remain outside production solutions, actors, services, market feeds and trading workflows. No production integration, CI change, service restart or trading-data write was performed.

The combined C0/C1 Release suite passed **57 tests, zero failures and zero skipped**. The runner Release build had **zero warnings and zero errors**. Nine local CLI checks passed, including independent unseen-forward and exhaustive smoothing comparisons. C0 tests remain passing. This closes the C1 posterior portions of HMM-T02 and training/learning groups HMM-T04–05 in the [plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md). C2–C4 remain unimplemented; passing synthetic learning does not establish market prediction quality or extension-before-stop probabilities.

## Implementation and independent checks

- [HmmSmoother.cs](../../research/FuturesItiHmm/HmmSmoother.cs): scaled log beta, gamma and xi; immutable results, per-segment pi reset and no cross-segment transitions. Smoothing uses future observations and is training-only.
- [HmmBaumWelch.cs](../../research/FuturesItiHmm/HmmBaumWelch.cs): expected starts/transitions/categories, masked weighted Gaussian moments and explicit M-step. Categorical pseudocount 1 applies to A/E/Q, not pi; variance floor is 1e-4. Zero observed weight retains and reports previous Gaussian parameters.
- [HmmStandardizer.cs](../../research/FuturesItiHmm/HmmStandardizer.cs) and [HmmTrainer.cs](../../research/FuturesItiHmm/HmmTrainer.cs): training-only population scaling, fixed seeds/defaults, initialization provenance, convergence and failure states, per-iteration raw likelihood/MAP objective/occupancy/floor diagnostics. Nonconverged or failed attempts publish no model.
- [IndependentOracle.cs](../../research/FuturesItiHmm.Tests/IndependentOracle.cs) and [BackwardAndEmTests.cs](../../research/FuturesItiHmm.Tests/BackwardAndEmTests.cs): raw-density exhaustive complete paths independently verify beta/gamma/xi on two/three-state, masked and seven-dimensional cases. Independent two-pass moments/counts verify every M-step parameter, updated-mean variance and the literal MAP objective. Additional tests cover zero probabilities, long-sequence underflow, boundary resets, future-versus-prefix behavior, floor/empty-state handling and state permutations.
- [TrainerTests.cs](../../research/FuturesItiHmm.Tests/TrainerTests.cs): training-only scaling, masked/constant columns, seven-dimensional fitting, repeatability, exact stable-update count, iteration limits, objective decrease, numerical failure, insufficient complete rows and seed tie-breaking.
- [SyntheticLearningFixture.cs](../../research/FuturesItiHmm.Tests/SyntheticLearningFixture.cs) and [SyntheticLearningTests.cs](../../research/FuturesItiHmm.Tests/SyntheticLearningTests.cs): separately generated frozen inputs and an independent probability-domain scaled oracle verify held-out scores. Neither generation nor reference arithmetic calls production emission, smoothing or trainer helpers.

The objective is raw sequence log likelihood plus the sum of log A/E/Q probabilities. Defaults remain 200 maximum updates, five consecutive relative changes <=1e-6 and relative decrease rejection beyond 1e-8. Only converged training objectives select the seed; a per-event tie within 1e-10 chooses the smaller seed. The README records the exact initialization PRNG/draw order and CLI schemas.

## Frozen held-out learning result

SyntheticLearning/v1 uses the design's K=3,D=1 parameters, independent xorshift64*/Box–Muller generation, 40 training segments of 100 events (seed 73013) and 20 separate held-out segments of 100 events (seed 91009). Inputs were generated and their canonical hashes pinned before trainer implementation; the initial fixture run is retained as `c1-frozen-inputs.trx`. Hidden states never enter fitting or selection. No data, default seed or threshold was changed to obtain a passing result.

Canonical observation hashes (UTF-8, LF, invariant round-trip numbers and explicit segment boundaries):

| Partition | SHA-256 |
|---|---|
| Training | `e162ac0982d850dfe7a55c58d74508a94d5edda4c9b7c2c5d5760a430e5a6634` |
| Held-out | `049b1e7f55509feda9342beba626cea353f237c28a41dcc7b7b0383b5272d844` |

All default seeds converged. Iteration counts exclude the initial diagnostic row.

| Seed | Updates | Final training MAP objective |
|---|---:|---:|
| 11 | 14 | -11203.613014108770 |
| 29 | 18 | -11203.613014108770 |
| 47 | 12 | -11203.613014108781 |

Seed **11** was selected using training score and the declared tie rule. Scaling was fitted once on 4,000 training events and applied unchanged to 2,000 held-out events. Scores below are unpenalized forward log likelihood in standardized units, with each segment reset.

| Model | Held-out mean log likelihood, nats/event | Fitted improvement |
|---|---:|---:|
| Fitted HMM | -2.770391769569316 | — |
| Uniform untrained model | -4.822267941818293 | 2.051876172248977 |
| Fitted emissions, no memory | -3.466604616820260 | 0.696212847250944 |

Both improvements exceed the fixed **1e-6 nats/event** gate. The no-memory model retains fitted emissions but uses smoothed final training occupancy for pi and every A row. The uniform comparator uses uniform pi/A/E/Q and standard Gaussian emissions. Independent reference scores agree with the forward implementation. Fitted standardized means recover three separated groups (approximately -1.078, 0.076, 1.231 after permutation), with diagonal transition probabilities approximately 0.912, 0.882 and 0.897. State labels are arbitrary; exact parameter recovery is diagnostic rather than a gate.

## Commands and local evidence

Executed from the repository root with .NET SDK **11.0.100**, target **net10.0**, runtime **10.0.11**:

```powershell
dotnet test research/FuturesItiHmm.Tests/FuturesItiHmm.Tests.csproj --configuration Release --logger "trx;LogFileName=c1-numerics.trx" --results-directory .test-results/hmm-c1
dotnet build research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- --train .test-results/hmm-c1/synthetic-training-input.json
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- --smooth research/FuturesItiHmm.Runner/examples/three-state.json
```

The nine CLI checks covered default training, both unchanged C0 examples, rejection of empty training/missing segments/held-out properties/insufficient complete seed rows, forward inference over 100 unseen standardized observations against an independent raw-density calculation, and smoothing against independent enumeration of all 27 paths. Invalid training returned nonzero with structured stderr, without a partial successful model.

Generated evidence is local and ignored under `.test-results/hmm-c1`: `c1-numerics.trx`, `c1-frozen-inputs.trx`, `synthetic-training-input.json`, `synthetic-heldout-input.json`, `synthetic-learning-report.json`, `cli-training-report.json`, `trained-forward-input.json`, `trained-forward-trace.json`, `smoothing-trace.json` and `cli-check-summary.json`. Full fitted parameters, seeds, initial row indices and iteration diagnostics are retained. Rerunning the complete test command regenerates synthetic inputs and the learning report; runner commands reproduce local model/trace output. See [research README](../../research/README.md) for API details and the remaining milestone boundaries.
