# Futures ITI HMM — C0 Verification

Version 0.1 · 2026-11-29 · C0 implemented and verified; research only

## Scope and result

C0 from [implementation plan](Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md) is complete. The numerical library has no package/project dependencies and is not referenced by any production project or solution. The local runner and xUnit suite reference only the research library. No actors, transports, databases, feeds, UI, trade workflows, financial ledgers or GitHub Actions were changed or started.

The governing mathematics remain [design v0.12](Futures-ITI-Signal-HMM-Design-v0.1.md) and [specification v0.5](Futures-ITI-Signal-HMM-Research-Specification-v0.1.md). Their publication-time implementation-status statements predate C0; this report and the current plan track actual progress. No model-training, market replay, target/stop head or market-performance claim follows from C0.

## Implemented files

| Component | Location |
|---|---|
| Immutable parameter/observation validation | [HmmParameters.cs](../../research/FuturesItiHmm/HmmParameters.cs), [HmmObservation.cs](../../research/FuturesItiHmm/HmmObservation.cs) |
| Mixed categorical/context/diagonal-Gaussian log emissions | [HmmEmission.cs](../../research/FuturesItiHmm/HmmEmission.cs) |
| Stateful log-space forward recursion and next-event marginal | [HmmForwardFilter.cs](../../research/FuturesItiHmm/HmmForwardFilter.cs) |
| Independent prefix-path oracle and scaled reference | [IndependentOracle.cs](../../research/FuturesItiHmm.Tests/IndependentOracle.cs) |
| Numerical tests | [ParameterAndEmissionTests.cs](../../research/FuturesItiHmm.Tests/ParameterAndEmissionTests.cs), [ForwardTests.cs](../../research/FuturesItiHmm.Tests/ForwardTests.cs) |
| Local JSON runner and examples | [Runner](../../research/FuturesItiHmm.Runner/Program.cs), [three-state input](../../research/FuturesItiHmm.Runner/examples/three-state.json), [categorical input](../../research/FuturesItiHmm.Runner/examples/categorical.json) |
| Usage and boundaries | [research README](../../research/README.md) |

Model inputs are already standardized, accepted events. The library deliberately does not implement source deduplication, bootstrap detection, indicator calculation or source clocks; those are C2. Context can be disabled for the documented categorical-only fixtures; otherwise explicit Unknown=4 is an observed category. Missing Gaussian measurements use an explicit mask and contribute factor 1; measured zero remains a measurement.

Finite parameter rows are checked within 1e−12; only accepted roundoff is normalized on private copies. Invalid rows are rejected, not repaired. Computed posterior normalization uses centered log terms to avoid cancellation at large log densities. Gaussian arithmetic standardizes before squaring and checks numerical range. Impossible/numerically unrepresentable observations fail explicitly without advancing previous filter state. The filter retains log alpha, so small states are not lost merely because displayed alpha underflows.

## Commands and evidence

SDK used: **11.0.100**, target/runtime **net10.0**, matching the repository's current target framework.

```powershell
dotnet test research/FuturesItiHmm.Tests/FuturesItiHmm.Tests.csproj --configuration Release --logger "trx;LogFileName=c0-numerics.trx" --results-directory .test-results/hmm-c0
dotnet build research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- research/FuturesItiHmm.Runner/examples/three-state.json
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- research/FuturesItiHmm.Runner/examples/categorical.json
```

| Verification | Actual result |
|---|---|
| xUnit numerical suite | **32 passed, 0 failed, 0 skipped**; final reported duration 159 ms. |
| Runner Release build | **0 warnings, 0 errors**. |
| CLI examples | Categorical and all three mixed-event alpha vectors match the documented results within 1e−10; event forecasts sum within 1e−12 of one. |
| CLI invalid input | Unsupported event, missing event field and typo property return nonzero/InvalidResearchInput, with no success trace. |
| CLI impossible sequence | Returns nonzero/ModelNumericalFailure without a partial successful trace. |
| CLI zero probabilities | Valid log −Infinity serialized as a string; normalized probabilities remain finite. |
| CLI total | **7/7 checks passed** (two examples, four negative cases, zero-probability trace). |
| Isolation | Project-reference search finds only the three research projects; no production solution/project was modified. |

Local ignored artifacts are under [.test-results/hmm-c0](../../.test-results/hmm-c0): TRX results, trace JSON, negative-input/error JSON and verification-summary.json. These are numerical fixtures/results, not trading data. The CLI checks were performed against the compiled runner with independently asserted JSON output; the standard xUnit suite is repeatable using the command above.

## Independent numerical coverage

- Raw-density K^T path enumeration for **every prefix** through four observations, including K=2 categorical, K=3/D=1 and the actual K=3/D=7 shape with masks. This oracle does not call the production emission, log-sum-exp or forward implementation.
- Separately written probability-domain scaled recursion over 2,000 varied events agrees with log-domain likelihood/posterior. A 10,000-event sequence has a finite accumulated log likelihood after its raw product underflows to zero.
- Original categorical fixture: alpha=[15/17,2/17]; next event=[337,129,107,96,96,85]/850; log likelihood=ln(0.34).
- Three-state mixed fixture: first alpha=[0.8370195831692924,0.1506635249704726,0.012316891860234918]; second=[0.920379194139553,0.07772426765538777,0.0018965382050591033]; third=[0.9325675556884085,0.05114498521143712,0.016287459100154333]. Prior, emission factors and evidence increments also match.
- Density greater than one/positive log evidence; masked missing versus measured zero; explicit Unknown context; zero initial/transition/event probabilities; accepted roundoff; large common log density; invalid dimensions/values; Gaussian and accumulated-likelihood overflow.
- State permutation invariance, explicit segment reset, repeated/extension-mode observations, immutable inputs/snapshots and filter state unchanged after failure.

C0 closes the forward/emission/parameter and prefix-likelihood portions of HMM-T01–03. Full gamma/xi/backward and EM evidence remains C1; source/episode lifecycle is C2; the outcome head and its illustrated probability values are C3; unseen market evaluation is C4. No future stage is implicitly marked passed by this report.

## Remaining work

C1–C4 remain Not started. There is no learned model, probability of extension before stop, trade recommendation, executable fill or P&L result. The JSON runner reports only filtered hidden states and the auxiliary next-event distribution. Production integration remains excluded.
