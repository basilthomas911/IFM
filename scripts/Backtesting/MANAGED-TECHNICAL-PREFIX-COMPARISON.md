# Same-native managed-backend timing comparison

`Compare-BacktestingManagedTechnicalPrefixes.py` is a file-only comparator for
the predeclared v7/v8 quiet evening minute. It has no controller, provider,
database, lifecycle, or build actions. The existing distinct-native comparator
keeps its original contract.

The v2 protocol uses a **fresh v7 baseline and v8 candidate with the same UI-I**.
The older v44 report has a different UI and is historical context only. The
protocol pins the qualified v7 publication and baseline package identities.
Only explicitly declared managed backend roles may change; role sets and paths
must match. Source `653ea130…`, preset `86d5a667…`, native executable `90ec31dc…`,
native library `f0459317…`, and UI `33c5ff69…` remain exact.

Both original reports must pass the existing technical collector's terminal and
provenance validation. Additional guards require all three reconciliations,
strict independent zero-order audit, identical required-source dispositions and
quote-projection semantics, 2,040 raw inputs, 240 timers, unchanged $50,000,
and EOF `2026-11-03T23:06:02.5246056Z`. Each run must have a distinct run-owned
target. No shortened input, source normalization, or trading acceptance is inferred.

Run after both original reports are completed, joined, and preserved:

```powershell
python scripts/Backtesting/Compare-BacktestingManagedTechnicalPrefixes.py `
  --protocol E:/IFM/Backtesting/qualification/20261206/replay-performance-one-minute-predeclared-v8-v2.json `
  --baseline E:/IFM/Backtesting/qualification/20261206/public-v7-one-minute-managed-performance-baseline-v1.json `
  --candidate E:/IFM/Backtesting/qualification/20261206/public-v8-one-minute-managed-performance-v1.json `
  --report E:/IFM/Backtesting/qualification/20261206/public-v7-v8-one-minute-managed-performance-comparison-v1.json
```

If a mutable owner-meter file has retired, pass its retained original copy with
`--candidate-owner-meters <absolute-original-copy>` (and, only if the baseline
actually contained a descriptor, `--baseline-owner-meters`). The original
completion descriptor hash and all run/generation/request/target/source/preset
fields must match. Missing diagnostics remain unavailable; dropped measurements
are explicitly partial. An absent baseline descriptor cannot acquire a later
file. Owner totals overlap and must never be summed as exclusive CPU.

Output is CreateNew and reports observed deltas/ratios plus diagnostic
availability. It does not certify a four-times target, RTH/full-day throughput,
strategy profitability, or completion of P0–P9.

Focused local synthetic regression command:

```powershell
python -m unittest discover -s scripts/Backtesting/tests -p test_managed_technical_prefix_comparison.py
```
