# Prepared ES/Daily history for application qualification

`EsDailyPreparedHistoryFixture` caches historical feature values only. It contains no run scope, committed completion IDs, calibration IDs, financial book, orders, positions, workflow state or standing grant. The six-month source/calibration contract is unchanged.

Publish the matched Backtesting packages before preparing a fixture. The fingerprint covers the historical manifest, schema/calculation/runtime versions and the preparation/calculation/calendar contract assemblies. Assembly-level invalidation is conservative: a changed relevant assembly requires explicit new preparation. An existing fixture is never overwritten and workers never calculate a replacement silently.

The published worker has a separate file-only entry point:

```powershell
& E:/IFM/Backtesting/launcher/Worker/TomasAI.IFM.Application.Backtesting.RunHost.exe `
  --prepare-history-fixture <historical-manifest-path> <manifest-sha256> <value-date-yyyy-MM-dd> `
  E:/IFM/Backtesting/prepared-history/es-daily/v1
```

This mode performs original archive verification and calculation, then atomically publishes a bounded, immutable JSON fixture. It does not start a worker application or contact databases, NATS, a broker or a market-data provider. Its final JSON line is the fixture descriptor; retain it as a file.

`scripts/Backtesting/Prepare-HistoryReuseQualification.py` adds that exact descriptor to the previously frozen Morning Bull profitable preset. It leaves the financial recipe, strategy rules, market files, fees and slippage unchanged. Use its new `inputs.json` in an otherwise equivalent controller configuration. Start the application with `Start-IFMBacktesting.ps1 -Application -NoBuild` after the preset is prepared, preserving the calculation binaries used by the fixture.

Every run still obtains a fresh controller-owned namespace and normal application startup. The archive reader verifies the pinned fixture and current original file hashes, reads its features, and issues ordinary run-scoped history import commands. Guard calibration/publication and the case's native intraday warm-up remain fresh. Financial funding, workflow execution, standing grants, broker operations and journals are never cached.

The run retains:

- `history-reuse.json`: fixture identity, all expected cache hits, zero historical calculations, original-file verification, physical import timing, equivalent imported feature digest, newly calculated guard values and fresh completion/calibration IDs.
- `fresh-trading-state.json`: original pre-funding cash, zero orders/positions/prior broker identities and absence of an earlier financial book.
- The existing completed trade, financial/subscription/required-projector reconciliation, Results and joined shutdown evidence.

Use the ordinary `Verify-IFMBacktestingRun.ps1` for each repeat. Collect each completed run before the next Start can reset its stores. The original collector includes both new receipts and a hash-verified copy of the prepared fixture.

`Verify-MorningBullProfitQualification.py` still verifies each actual profitable lifecycle. `Verify-MorningBullHistoryReuse.py` then compares two collected successful runs. It requires the same frozen inputs and fixture, zero historical calculations, equivalent imported features/guard values and trade economics, distinct actual PostgreSQL databases/principals, disjoint new completion/calibration IDs, and fresh grants/broker operations.

The fixture tests cover equivalent scope-neutral output, fresh import receipts, input/code/schema/date invalidation, corrupted derived bytes, changed original archives, wrong entry/contract and changed imported features. The pair-verifier tests reject shared databases, copied ownership, recalculation, changed features or carried financial state. Cold preparation remains a distinct integration operation rather than the normal test loop.
