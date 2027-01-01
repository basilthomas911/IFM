# Bind prepared Market Outlook data

This cold preparation command attaches a verified `BacktestingPreparedPresentationHistory` to a new immutable revision of a saved single-session profile. It is never called by Run, the workflow hot path, or financial execution.

```powershell
dotnet run --project tools/backtesting/BindMarketOutlook -- payload.json configuration.json presentation.json NEW_OUTPUT_DIRECTORY NEXT_PREPARED_REVISION
```

For qualification against an existing frozen package, build with `-p:QualificationPackage=ABSOLUTE_PACKAGE_DIRECTORY`. This reads its assemblies and does not modify that package.

The command runs normal definition/payload validation, preserves every non-presentation payload field, keeps the configured data-capacity limit, and writes a new payload, configuration and binding receipt. It refuses an existing output directory or a revision other than the immediate successor. Import the result through the normal prepared store; this command neither connects to a database nor starts a backtest. Existing prepared revisions and saved financial results remain intact.

Indicator calculations and causal source selection belong to the companion preparation producer. This binding command does not synthesize missing data, change strategy thresholds, rewrite research results, alter costs, or grant financial authority.
