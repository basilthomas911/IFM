# Expanded actual-HMM research freeze

This is a new research comparison using the already qualified archived year. It trains the actual HMM; the preceding `indicator-year-v1` experiment compared supervised geometry/indicator feature groups without retraining an HMM. Neither experiment integrates with trading, production actors, services or the UI.

`manifest.json`, `protocol.json` and `freeze.json` were frozen before this experiment's event extraction or fitting. Do not rewrite them after results. `build_protocol.py` reconstructs this metadata and refuses to overwrite an existing freeze. The parent qualified manifest is pinned by exact SHA-256, as are source proof compatibility, qualification ledger, governing documents and current shared numerical/replay source files. The runner must additionally freeze its own final code/runtime hashes before evaluation.

| Role | Calendar window | Qualified sessions | Permitted learning |
|---|---|---:|---|
| HmmTraining | 2025-11-03–2026-04-30 | 119 | HMM D7 transforms, three EM seeds, MAP seed selection, smoothed training occupancy |
| HeadTraining | 2026-05-01–2026-06-30 | 41 | Each outcome head's weighted transforms and coefficients |
| Tune | 2026-07-01–2026-08-31 | 42 | Each family's lambda selection only |
| Validation | 2026-09-01–2026-10-30 | 37 | Evaluation after complete model freeze |

All 239 source session records preserve the parent contract, instrument, hashes, nanosecond bounds, calendar evidence and local read-only proof facades. The sole record change is explicit Role assignment; `OriginalSessionRole` preserves the old roles. The parent calendar exclusion for Good Friday, 2026-04-03, and 18 outcome-blind strict replay qualification failures carry forward unchanged. No excluded date is replaced or shifted. A missing trade minute is a limitation of the strict replay adapter, not automatic evidence that a provider file is corrupt. No synthetic OHLC or indicator warmup bypass is permitted.

All archive months have previous strategy exposure. September/October results have also been inspected for the earlier indicator comparison. They remain reserved from fitting/tuning in this new experiment, but this is not a pristine fresh or confirmatory test.

### Pre-validation optimizer amendment

After fitting began, the original projected-gradient heads reached the frozen 10,000-update cap at weak penalties. Independent original-row gradients confirmed nonconvergence, and direction/posterior redundancy explained poor conditioning. Before any actual-HMM validation predictions or scores were computed/opened, a separate `optimizer-amendment.json` was frozen at SHA-256 `1fbe4088b32e94b788d916e4814523a55db85a78071d19719731a6e9e6b30b6c`. The original manifest, protocol, source freeze and original `heads/` candidate files remain unchanged. The original protocol used projected gradient; it did not already specify L-BFGS for these heads.

The amended `--fit-kkt` bank uses the existing unconstrained L-BFGS solver on exactly the same weighted convex objective, then accepts only a finite converged solution with nonnegative geometry coefficient and independently recomputed constrained KKT norm at most 1e-6. A negative geometry coefficient is never clipped; that case uses the genuine constrained projected-gradient solver with only the remaining update budget. Both stages together are limited to 10,000 updates per candidate. All four families and all eight penalties receive this same policy; no data, feature, prior, transform, sampling or tuning-selection rule changes.

The evaluation bank is predeclared as `heads-kkt/` only. Validation cannot choose between the old and amended banks. The wrapper verifies the amendment hash and its selected-HMM identity, invokes `--fit-kkt` for every family, and records the amendment hash in its run/model freezes. Original projected-gradient exclusions and amended results must be reported separately. An exact repeat also requires the selected HMM artifact identity pinned by the amendment, including its recorded runtime provenance.

## Model and fairness

Use the existing design v0.14/specification v0.7/plan v0.9 numerical contracts and unchanged library defaults: K=3, seeds 11/29/47, 200 iterations, five stable iterations, relative tolerance 1e-6, rejection of relative objective decrease above 1e-8. Fit the HMM without outcomes, using only the first 119 sessions' accepted native events. Select the converged seed by training per-event MAP objective, with the smaller seed breaking ties within 1e-10. Failure of all seeds is a concrete blocker; do not extend iteration limits, change seeds or substitute later training data after results.

The no-memory control uses the selected HMM's emissions and standardizer. Its state prior resets to frozen training occupancy at every genuine event, with `omega[j]=(sum training smoothed gamma[j]+1)/(N+3)`. This training-only smoothed posterior is allowed for occupancy; forecast features always use causal filtered alpha. Never derive occupancy from head, tuning or validation sessions.

| Arm | Inputs, excluding intercept | Purpose |
|---|---:|---|
| GOnly | 1 geometry log-distance-ratio feature | Original pure geometry control |
| GDirect | 23 geometry/current-context/event features | Matched non-state comparison |
| GHMM | The same 23 + two filtered HMM coordinates | Incremental learned state and sequence information |
| GNoMemory | The same 23 + two emission-only coordinates | Incremental sequence-memory control |

All four arms share identical ready source snapshots, wave outcomes, stop/target definitions and sampling weights. Each fits its own training transforms and coefficients and chooses its own lambda from the frozen eight-value grid using Tune. GDirect, GHMM and GNoMemory have identical direct EMA/ADX/context features. A gain over geometry alone therefore cannot be called HMM memory value; assess GHMM against both matched controls. This GDirect is the existing 23-feature direct head, not the prior geometry-plus-EMA/ADX group's smaller feature set.

The old DynamicPilot chronologically separated earlier HMM and later supervised head data, fitted an HMM independently for each prefix and computed no-memory occupancy on that same prefix. The expanded run preserves that order and the model arithmetic. It is an explicitly restricted four-arm, one calendar-split expansion, not a rerun of the full seven-family, three-forward-fold R0–R5 protocol. Historical Rate/linear-family and multi-fold evidence remains historical. Do not claim this new split alone satisfies the design's fresh-data RepeatableGain gate or replaces every earlier R0–R5 reproduction obligation.

## Causal clocks and verification

ATR14 and EMA20/50/200 use completed five-minute bars; ADX and DI use completed one-minute bars, with the pinned simulated close-plus-one-second availability. Preserve existing readiness gaps. Reset HMM on each source session, contract or qualified gap segment; never on a new DC wave. Use only preceding events in that segment for interarrival context, initialized to zero. Pre-open native events may initialize the same session's filter causally. Keep filtered state fixed between genuine events while current indicators, price geometry and event age evolve. The same source tick may resolve an old wave and start a new one; advance the HMM once and never score the resolved old wave at its terminal price.

Preserve native first-extension asymmetry, genuine initialization DC rules, locked ATR threshold and per-tick half-threshold stop latch/ratchet. Do not approximate native extension by a symmetric price threshold. No fake ticks, terminal probabilities inferred from outcomes or backwards-smoothed forecast states are allowed.

Train on SnapshotClock/v2 with PhaseBalanced/v2 weights. Report its DC/phase-later estimand separately from RealTick/v1, which evaluates every ready unresolved real source tick with unit tick weight. Validation must report paired Brier/logloss gains, fixed ten-bin calibration, counts/support, per-wave probability ranges, target/stop proximity panels, pure EMA stack states and ADX-conditioned context separately. Show deterministic first chronological up/down target-first and stop-first examples, including raw indicators, native events, state updates/holds, stop/target, prediction and observed terminal outcome. Include unattractive examples and no-event stops. Whole-session bootstrap intervals are descriptive, not fresh significance claims.

`prior-cache-support.json` is an outcome-blind count addendum: it reads source identity and array lengths only from previously generated compact indicator caches. These caches do not preserve the full accepted-native-event stream and cannot replace event extraction for actual HMM fitting. Exact event counts and initialization/missing masks must come from the new event extraction. The new pipeline must verify source and wave coverage instead of assuming a prior head cache certifies HMM correctness.

Those prior caches contain 114,795,167 source rows and 6,838 total wave records: 3,473 in HmmTraining, 1,115 in HeadTraining, 1,232 in Tune and 1,018 in Validation. These are raw wave-record counts including censored or otherwise non-fitted waves, not claims about class support or eligible fitting waves. Their 239 per-date cache hashes are pinned in the addendum; no labels or class counts were inspected to create the protocol.

Freeze the HMM/standardizer/occupancy before head feature construction, and freeze all four independently selected head models and their code/data hashes before validation evaluation. Technical correctness, sufficient support, dynamic range and useful HMM contribution are separate conclusions. Report negative and inconclusive results directly; favorable probability movement is never an acceptance condition.

## Repeat the experiment

From the repository root, after the research runner and independent auditors are available:

```powershell
pwsh -NoProfile -File research/Run-HmmYear.ps1 -OutputRoot C:/repos/IFM/.test-results/hmm-year-repeat
```

The destination must be new and beneath this repository's `.test-results`. The wrapper verifies the existing archived proof facades without rewriting them, builds/tests the research runner, extracts events with eight hidden workers, runs the three fixed HMM seeds in parallel, independently checks the selected HMM, constructs causal clocks with eight workers, fits four heads in parallel, freezes all models before validation and runs the independent fitting/validation audits. Worker logs and failed seed attempts are retained. Exit 3 is allowed for an individual nonconverged seed, but no converged seed causes selection to stop; there is no automatic cap increase or data substitution. No services or UI are restarted.

`wrapper-self-test.json` records syntax and bounded path/native-argument checks. Creating this wrapper did not launch a second full experiment. Each repeat builds the finalized staged runner once; the original ongoing experiment may use separately hashed stage builds, which its artifacts must retain as provenance.
