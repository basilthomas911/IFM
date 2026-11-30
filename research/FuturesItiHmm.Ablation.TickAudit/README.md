# Indicator-ablation real-tick audit

This isolated console project scores the four ablation heads on every eligible real tick in the eight forward-validation sessions. It reuses the audited source replay and dynamic clock, but ignores all HMM posterior values in the heads. Only the declared geometry/EMA/ADX feature groups are admitted.

Build and check the seven independent literal feature fixtures:

```powershell
dotnet build research/FuturesItiHmm.Ablation.TickAudit -c Release
dotnet research/FuturesItiHmm.Ablation.TickAudit/bin/Release/net10.0/FuturesItiHmm.Ablation.TickAudit.dll --self-test
```

After the sibling ablation runner has created `G`, `GEMA`, `GADX` and `GBoth` folders, each containing `result.json`:

```powershell
dotnet research/FuturesItiHmm.Ablation.TickAudit/bin/Release/net10.0/FuturesItiHmm.Ablation.TickAudit.dll `
  research/pilots/dynamic-v2/experiment.json `
  .test-results/hmm-dynamic-v2-final/first `
  .test-results/hmm-indicator-ablation-v1 `
  .test-results/hmm-indicator-ablation-v1/real-tick
```

Choose a new output directory under `.test-results`; existing evidence is never overwritten. Inputs are opened read-only and no provider, service, order or financial-data integration is used.

`real-tick-validation.json` reports pooled and per-fold Brier, log loss, ECE/reliability, session sums, paired session-bootstrap Brier improvements and probability-shift distributions. `MarginalAdds` compares both indicators against EMA alone and against ADX alone. Positive Brier improvement means lower error for the added-feature model. Probability shifts are fractions; multiply by 100 for percentage points.

These actual-clock panels differ from the phase-balanced union panels used for tuning. They must not be merged or described as the same objective. They use unit weight per ready source-row/wave forecast; the same rows are used by all arms. Whole-session bootstrap intervals are descriptive and keep repeated session occurrences. Hyperparameters were selected using the same forward development folds, so these are development comparisons, not untouched test results.

`nov24-wave-examples.json` distinguishes F3 fold-validation model predictions from final-refit development predictions. The latter include the example period in head fitting and are illustrations only. The first and last preterminal points, last one-tick-from-target point and closest-stop point are retained with raw indicators and source identity.
