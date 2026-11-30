# Dynamic wave probability experiment

This is the isolated R0–R5 revision of the completed C0–C4 research pilot. The governing design v0.14, specification v0.7 and plan v0.9 are frozen by SHA-256 in `experiment.json`; their “Not started” text describes the freeze. Implementation status and results belong in the [verification report](../../../Documents/system/Futures-ITI-Signal-HMM-R0-R5-Verification-v0.1.md), without rewriting the experiment inputs or historical evidence.

Run from the repository root, choosing an output directory that does not exist:

```powershell
pwsh -NoProfile -File research/Run-DynamicResearch.ps1 `
  -OutputRoot C:/repos/IFM/.test-results/my-dynamic-research `
  -VerifyReproducibility
```

The command runs the research tests, builds the local runner, replays the original qualified CSVs, fits the complete frozen model bank, independently audits its calculations, and optionally repeats the entire experiment. It writes only beneath `.test-results`. It does not start services, send orders or update development trading data. Original C0–C4 artifacts are preserved.

The supplied manifest uses 17 already inspected November sessions and three disjoint forward validation blocks. Its final head pool contains 366 resolved waves across 13 sessions, below the planned evidence targets. Phase-balanced training and selection use one wave's research mass; `RealTick/v1` separately audits every ready real tick with unit weight. Millions of correlated ticks are not millions of independent training cases.

`FreshStatus=UnseenDataUnavailable` is deliberate. The inventory lists 258 source dates with prior strategy reuse; only the known HMM development dates are marked inspected, and the others have unverified freshness. Prior strategy reuse does not prove that every outcome was inspected. The available provenance cannot certify an uninspected test block, so no archive period has been silently relabelled fresh. A separately frozen manifest with documented `Uninspected` evidence is needed to perform R4; the initial fresh evidence target is 20 complete sessions. Merely editing the status string is not evidence.

The runner's exit code 3 means development/numerical work completed but fresh evaluation is blocked. Exit 1 means an implementation, source qualification or fitting failure. The wrapper accepts 3, still runs the independent audit and reproducibility check, and reports the blocker. It must not be reported as successful fresh validation.

Useful outputs include `selection.json` (all candidate/fold metrics and per-family champions), `model.json`, `support.json`, `validation-real-tick.json`, `development-audit.json`, `development-full-waves.jsonl`, `development-calculations.jsonl`, `counterfactual-influence.json`, `fresh-evaluation.json`, and `independent-verification.json`. Development-wide metrics include fitting sessions and are descriptive diagnostics. Use forward validation panels for development comparisons; fresh predictive claims remain blocked. Probabilities in complete-wave examples are fitted development outputs, not illustrative invented values or proven calibrated live forecasts.

`calculation-provenance.json` pins the native pure detector/indicator/stop calculations and source manifest. The independent standard-library auditor reconstructs source OHLC/indicators/stops, event-clock forward filtering, no-memory filtering, head features/transforms/objectives, model selection, and complete-wave prediction arithmetic without invoking the C# engine. Its verifier hashes are recorded with its results.
