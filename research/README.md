# Futures ITI HMM research — C0 through C4

This directory contains an isolated numerical library, its independent tests and a local JSON runner.
No production solution, service, actor, UI or trading workflow references this research.
The numerical library has no production dependencies. The separate replay adapter references existing data contracts
and compiles the actual pure detector/stop/EMA/ATR source files; it starts no actors or hosts.
There are no network clients, database writes, order routes or automatic CI changes.

## Run

From the repository root, with the installed .NET SDK and .NET 10 runtime:

```powershell
dotnet test research/FuturesItiHmm.Tests/FuturesItiHmm.Tests.csproj --configuration Release --logger "trx;LogFileName=c1-numerics.trx" --results-directory .test-results/hmm-c1
dotnet build research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- research/FuturesItiHmm.Runner/examples/three-state.json
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- research/FuturesItiHmm.Runner/examples/categorical.json
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- --smooth research/FuturesItiHmm.Runner/examples/three-state.json
dotnet run --project research/FuturesItiHmm.Runner/FuturesItiHmm.Runner.csproj --configuration Release --no-build -- --train .test-results/hmm-c1/synthetic-training-input.json
```

The tests generate the synthetic training input used by the last command. The runner reads one local JSON input
and prints a JSON trace or training report to stdout. It does not write trading data.
Failure returns a nonzero exit and a structured error on stderr, without publishing a partial successful trace.
Required constructor fields and unexpected JSON property names are checked; a missing/typo event cannot silently become DC=0.
Valid zero-probability log values are serialized as `"-Infinity"`; normalized probabilities are always finite.

## Implemented

- Defensive copies and parameter validation: finite probability rows normalized within 1e-12, shapes,
  finite means and strictly positive variances. Accepted row roundoff within that tolerance is normalized
  on private copies; invalid rows are never repaired. K=3/D=7 is supported; smaller fixtures are intentional.
- Six canonical event symbols, optional five-category context (null matrix disables this block for categorical-only fixtures),
  diagonal Gaussian log emissions and explicit missing masks. Context Unknown is category 4, not a neutral mask.
- Log-sum-exp forward recursion, prior/log-emission/log-alpha/alpha trace, finite accumulated sequence log likelihood,
  and the auxiliary six-event forecast. Log alpha remains in log space between observations.
- Explicit reset at segment boundaries. Failed input/numerical calculations leave previous state untouched.

Forward/smoothing observations are **already accepted, ordered, deduplicated events in training-standardized units**.
The numerical API caller owns event acceptance and ordering. The separate local replay adapter reconstructs those
decisions from archived original trades and excludes initialization DCs; it does not ingest a live market feed.
Canonical event indices are DC=0, Extreme=1, Reversal=2, OvershootExtended=3, OvershootReversal=4, Trending=5;
they are not the production enum ordinals. All calls, including repeated/extension events, advance once.

The separate C2–C4 runner now implements local market replay, a supervised first-extension-before-stop head,
portable artifacts and a held-out exploratory report. Hidden-state and next-event probabilities remain separate
from that supervised outcome probability. None is connected to an executable trade trigger.

## C1 training

`HmmSmoother.Infer` exposes scaled log beta, gamma and xi. These use future observations and are training-only;
use the causal forward filter for unseen forecasting. Each segment starts from pi and has no transition to another segment.
`HmmBaumWelch.Expectation` and `Maximize` expose sufficient statistics and each parameter update for inspection.
Updates use categorical pseudocount 1 on A/E/Q, no pi prior, a variance floor of 1e-4 and masked weighted moments.
An unobserved state/dimension retains its previous Gaussian parameters and is reported explicitly.

`HmmTrainer.Fit` accepts raw training segments, fits population standardization on observed training values only,
and returns that immutable transform with the fitted model. Scale floor is 1e-6; a wholly unobserved column uses
mean 0/scale 1 with observed count 0. Held-out data must use this transform without refitting.
`FitInitialized` is for controlled fixtures/warm starts in already standardized units.

Defaults are K=3, seeds 11/29/47, at most 200 updates, five consecutive relative objective changes <=1e-6,
and relative objective-decrease rejection beyond 1e-8. Select the converged attempt with greatest training
MAP objective per event; ties within 1e-10 choose the smaller seed. No held-out data participates in fitting or selection.
Maximum-iteration, insufficient-complete-row, numerical and objective-decrease failures publish no fitted model.
Reports distinguish raw likelihood from the penalized objective and include occupancy, parameter changes,
initial row indices, variance-floor hits and unobserved dimensions.

Initialization uses `xorshift64star-u52-dirichlet-exp-v1`: shifts 12/25/27, multiplier 2685821657736338717
modulo 2^64, U=((output>>12)+0.5)/2^52. Draw all six-category E rows, then optional five-category Q rows
using normalized -log(U) draws, then sample K distinct complete flattened observations by partial Fisher–Yates.
Those standardized rows initialize means; variances are 1 and pi/A are uniform.

`--train` accepts only `{ "StateCount": 3, "Segments": [...] }` with raw observations; unknown properties,
including held-out data, are rejected. `--smooth` accepts the same standardized model/observation schema as
the original forward mode and marks its output `TrainingOnly`. The local training report is C1 evidence;
use the separate replay/pilot runner for the complete C3 head/artifact contract.

## Independent evidence

`IndependentOracle.cs` uses raw Gaussian densities and full K^T prefix-path enumeration, without calling library
emission/filter helpers. A second probability-domain scaled recursion checks longer sequences. Tests cover
the documented two/three-state fixtures, K=3/D=7, masks versus measured zero, positive log densities,
zero probabilities, state permutation/reset, long-sequence raw underflow, immutability, failures and transactional state.

C1 adds exhaustive full-path beta/gamma/xi comparisons, independent two-pass expected counts/M-step checks,
masked/floored/empty-state cases, deterministic multiseed fitting, failure gates and an untouched synthetic learning test.
SyntheticLearning/v1 inputs are frozen before fitting: 40×100 training events and 20×100 held-out events.
The held-out gate compares unpenalized forward likelihood against both uniform untrained and fitted-emission/no-memory
models, with an independent scaled oracle. Test evidence is written under `.test-results/hmm-c1`.

See the [C0 verification report](../Documents/system/Futures-ITI-Signal-HMM-C0-Verification-v0.1.md)
and [C1 verification report](../Documents/system/Futures-ITI-Signal-HMM-C1-Verification-v0.1.md)
and [current implementation plan](../Documents/system/Futures-ITI-Signal-HMM-Research-Implementation-Plan-v0.1.md).

## Repeat the complete market pilot

From the repository root, with .NET 10 runtime, an installed compatible SDK, PowerShell and Python 3.12:

```powershell
./research/Run-Pilot.ps1 -Manifest research/pilots/november-2025/manifest.json -OutputRoot .test-results/my-hmm-pilot -VerifyReproducibility
```

Choose a new output directory. The script runs the numerical tests, builds the local runners, checks source hashes,
replays original ticks, fits the HMM on its earlier partition, fits/selects both heads, saves/reloads the model,
evaluates the locked test partition and runs the independent Python audit. With `-VerifyReproducibility` it reruns
the whole file-based experiment and requires byte-identical replay, model, fit, forecast and report JSON files.
It never deletes existing evidence or starts production services. Outputs must be inside repository `.test-results`.

The retained [pilot manifest](pilots/november-2025/manifest.json) points to existing local historical exports on E:;
those licensed tick files are not copied into the repository. It freezes actual ES20251219/instrument 294973,
all input hashes, seventeen sessions from November 3–25, 2025, separate HMM/head/validation/test roles and simulated
close+1-second bar availability. HMM training uses November 3–6; head training November 7–13;
validation November 14–21; the test is November 24–25. All boundaries use America/New_York, checked against UTC.
The research prediction window is 09:30–15:55; preceding Globex ticks supply indicator warmup and sequence history.

The supported pilot profile covers ordinary equity-index sessions. The independent raw-bar audit explicitly covers
this November EST window. Other holiday/roll/gap profiles require corresponding calendar/data qualification;
unsupported source flags, ambiguous ordering, missing scheduled intervals or invalid hashes stop the run.
They cannot silently become successful labels. Genuine identical trades retain separate hashed-file/row identities.
Stops advance on every source tick; first extension uses the native asymmetric detector and cloned grid projection.

`OutcomeHead` implements the exact 22-column head, separate nine-column population transform, episode-balanced
loss and deterministic L-BFGS. Its direct comparator removes alpha and adds raw DI/elapsed with its own eleven-column
transform. Both select lambda independently on the same initial validation DC anchors. The historical-rate baseline
uses resolved head-training waves. Training, selection and transforms never open test replay files.

`ResearchArtifact` stores HMM parameters, both heads/transforms, feature/vocabulary order, complete split manifest,
source/calculation hashes, runtime, seeds/protocol and the predeclared 0.70 high-probability threshold. Loading checks
the schema and split hash. Reports preserve finite logits; they use stable unclipped log loss, separate equal-weight
DC and episode-balanced later panels, all ten calibration bins, paired baselines and 2,000 whole-session bootstrap
resamples. Repeated sampled blocks retain their weights and occurrences.

`verify_pilot.py` independently rebuilds actual OHLC/EMA/ATR/ADX/context/masks from source ticks, checks every-tick
stops/outcome identities and nearest projected extension, recalculates forward/head arithmetic, verifies training-only
head transforms and DC-anchor lambda selection, and recomputes both metric panels and calibration bins.
Forecast features are calculated before joining eventual labels. Changing a future outcome or marking it censored
cannot change an earlier input-ready score; labels only determine training/metric inclusion. This has a dedicated regression test.
The [C2–C4 verification report](../Documents/system/Futures-ITI-Signal-HMM-C2-C4-Verification-v0.1.md) records actual results.
Earlier inspected manifests and the [source-order correction](pilots/november-2025/history/source-order-correction.json)
are retained in the adjacent `history` directory.

This small historical pilot establishes technical correctness and reproducibility. It does not demonstrate a useful
market advantage: no score reached 0.70, and the historical-rate baseline performed better on both primary panels.
The archive has also been used for earlier strategy research; this is an exploratory HMM holdout, not a pristine
confirmatory study. Future revisions require new unseen evaluation data. Economic backtesting, production integration,
UI work and probability-led entry execution remain deferred.


## Dynamic wave probability revision (R0–R5)

The subsequent research implementation, frozen protocol, current blocker and reproducible commands are described in [the dynamic experiment guide](pilots/dynamic-v2/README.md). Existing C0–C4 evidence remains historical; it is not overwritten by the new experiment.
