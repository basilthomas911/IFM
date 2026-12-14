# Compare a fresh accepted-results repeat

Use `Compare-BacktestingAcceptedResultsRepeat.py` for current Application reports with immutable Results. It reads files only: no API, actor, database, provider, process or lifecycle calls. It does not replay a run or authorize a reset.

After two actual completed runs and successful originals preservation:

```powershell
python scripts/Backtesting/Compare-BacktestingAcceptedResultsRepeat.py `
  E:/IFM/Backtesting/qualification/<first-original-Verify-report>.json `
  E:/IFM/Backtesting/qualification/<second-original-Verify-report>.json `
  --left-results E:/IFM/Backtesting/qualification/<first-archive>/<exact-results-data>.json `
  --right-results E:/IFM/Backtesting/qualification/<second-archive>/<exact-results-data>.json `
  --source-manifest E:/IFM/Backtesting/qualification/<frozen-source>.json `
  --strategy-preset E:/IFM/Backtesting/qualification/<frozen-preset>.json `
  --evidence-kind SyntheticControlled `
  --output E:/IFM/Backtesting/qualification/<NEW-repeat-proof>.json
```

Use `Historical` only for original historical reports. Existing output files are never overwritten. Exit 0 requires `AcceptedRepeatability=true`; an evidence error, different input/package or economic difference returns nonzero.

## Required evidence

- Both original Verify reports must be Passed and joined, with Completed/drained/reconciled financial, subscription and required-projection proof. Empty/NoTrade, Failed/Stopped, unjoined, prefix/fallback Results and unresolved capacity cannot qualify this trading-repeat check.
- Run IDs, Start operations and owned targets must be distinct. The Start and Replaying completion operation roles are independently checked using the owning deterministic effect identity. A duplicate report/idempotent retry is not a fresh run.
- Frozen source/preset bytes must match both report hashes; requested/effective dates, capital and settings must agree. Runtime package role, size and SHA-256 inventories are compared separately and must be terminal-verified and identical. There is no `--allow-different-packages` switch. Changed packages require explicit separate review/qualification; equal P&L alone is never a same-binary pass.
- Results may be the original immutable file or an archived byte-identical copy. Its exact byte count/SHA, self-revision and scope must match the report descriptor and run/generation/request/target/source/preset. It must be terminal complete-ledger data at the actual final logical cutoff.
- Accepted Results fills and decision/workflow/fill authorities must match their own report. Quantities offset, actual contract/multiplier/prices/fees reconcile to financial/capital cash and complete journal deltas, and frozen available indicators cannot be future observations.

## Compared facts and normalization

The tool compares contracts, policy/detector, long/short direction, all individual accepted fills, entry/exit times and weighted prices, quantities, commissions, gross/net/outcome, actual cash/capacity, frozen DC/entry indicator availability/values/times, exit reason, journals/daily equity, replay/source/disposition counts and the required contract-plan hash. Decimal arithmetic has no economic tolerance; timestamps retain all seven .NET fractional digits and are normalized only to the same UTC instant.

Only the explicit authority-field allowlist in the script is normalized, including run/generation, operational IDs, committed identity references, authority revisions and reviewed run-bound ledger/journal digests. Original values remain in provenance alongside original file hashes. A session identity keeps its date/contract/lineage suffix and must belong to its original run. Indicator evidence keeps its source kind; availability and all numeric/timestamp evidence remain comparable. No blanket UUID replacement is used.

Physical performance, display archive descriptors and the Results artifact descriptor are not economic facts. The actual immutable Results content is independently verified and compared. Other logical observation/coverage fields remain strict: a difference is reported for review, not silently excused as sampling. The field-difference output retains the first 1,000 paths and exact left/right values, counts all differences and explicitly flags truncation; truncation can never produce a pass.

This proves normalized equality of retained evidence for the stated scope. Distinct receipts do not independently prove that reset stores were empty, prior-generation access was denied or a new historical workflow occurred. SyntheticControlled remains synthetic. Keep those lifecycle/historical acceptance proofs separate. The older report-only `Compare-BacktestingRepeatRuns.py` remains preserved for its original report schema; this helper adds current immutable accepted Results and required-projection checks.

## Local tests

```powershell
python -m unittest scripts.Backtesting.tests.test_accepted_results_repeat -v
```

Tests use synthetic reports/data and temporary files, not public runs. A retained real-file validation can confirm schema/lineage compatibility; comparing one retained run to itself must remain rejected and is not a repeatability pass.
