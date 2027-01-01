# Prepared Market Outlook regression qualification

These tests consume the actual output of `PrepareMarketOutlook`. They do not start an application, feed, database, strategy Run or financial owner, and do not calculate replacement indicators.

Supply one explicit compatible package and its ordinary manifest, the exact cold preparation request, its completed output directory and this repository root:

```powershell
$env:IFM_OUTLOOK_QUALIFICATION_OUTPUT = '<completed output directory>'
$env:IFM_OUTLOOK_QUALIFICATION_REQUEST = '<exact request.json>'
$env:IFM_OUTLOOK_QUALIFICATION_REPOSITORY = '<repository root>'
$env:IFM_OUTLOOK_QUALIFICATION_PACKAGE_MANIFEST = '<ordinary package manifest.json>'
dotnet test tools/backtesting/PrepareMarketOutlook.Tests/PrepareMarketOutlook.Tests.csproj `
  -p:ReferencePackage='<exact compatible package directory>' `
  --logger trx --results-directory '<new evidence directory>'
```

Coverage includes all ordinary 32 renderer keys, actual warm component values and normal production timeframes/configurations, contract/date/finite-value metadata, honest availability and historical provenance, causal selection, the normal second-precision historical trade-signal clock, and exact ATR/EMA agreement with the strategy's published cohort at every available cut. The first output before the next cohort's modeled publication must still show the previous authoritative cohort. The package test pins the actual copied financial modules and loaded model/control assemblies.

Normal RSI/TDI/ADX/MACD warmup and authoritative cached strategy ATR are distinct sources with explicit lineage. A display must not reseed ATR independently and present it as the strategy's current ATR. Unavailable inputs remain unavailable rather than being assigned placeholder prices or warm flags. This suite expects genuine covered technical inputs for the selected qualification window; a case missing those inputs cannot be described as complete-control coverage.

The approved historical input's explicit Bull/Bear clock is preserved. Passing these tests does not establish unverified Development clock equivalence, actual native UI rendering, an untested completed-five-minute transition, financial lifecycle qualification, full-RTH throughput or activation permission. Pin request/output hashes and the tested interval in the qualification receipt.
