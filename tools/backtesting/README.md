# Published workflow profile artifacts

These offline tools prepare inputs for the existing normal Development workflow. They do not start IFM, connect to a database, write a runtime generation or choose a trade result. Source exports must be captured separately, read-only, with original payload text preserved.

```powershell
dotnet run --project tools/backtesting/PrepareRegimeProfiles -- <raw-regime-export.json> <sha256> <utc-cut> <new-output-directory>
dotnet run --project tools/backtesting/PrepareAssessmentProfiles -- <raw-workflow-export.json> <sha256> <utc-cut> <market-profile-id> <new-output-directory>
```

The Regime export envelope has `Snapshot.ReadOnly = "on"` and `Tables[{Table:"regime_discovery_parameter_set",Rows:[...]}]`. Each row retains the original `payload_json` as a **string**, plus normal identity, lifecycle, fingerprint and audit metadata. The assessment export has the same read-only provenance and `Tables[{Table:"market_condition_assessment_parameter_set",RawRows:["<original PostgreSQL row_to_json text>",...]}]`. Outer JSON escaping does not change raw embedded numeric representations. Do not round-trip either payload through PowerShell objects or floating point values before typed validation.

Each compiler verifies the source hash and ordinary typed parameter hashes, selects by explicit cut, rejects missing/ambiguous horizons and writes new MessagePack/manifest files without overwriting existing artifacts. Assessment selection uses both publication and retirement times; a currently retired profile can be the correct historical input. The resulting preset inputs are `RegimeProfiles` and `AssessmentProfiles`, each a `ReplayLocalFile` descriptor from its manifest.

Import adapters use ordinary configuration commands/repositories and read back their projections. Full case admission still needs the generic parameter import, actual startup generation, independently required capabilities, original market/reference/history packages, graph/effect qualification and subsequent publication scheduling where applicable. Preparing these files does not establish a qualified case.
