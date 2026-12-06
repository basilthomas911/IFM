# ES morning candidate fixtures

Research and isolated emulator qualification only. These files do not activate a strategy or route orders.

`manifest.json` pins six exported monthly logistic pipelines and the independent Python reference decisions. `golden-decisions.json` contains all 95 May–October 2026 forward scores and accept/reject decisions, including 15 rejections. Each artifact includes its original training IDs, dates, imputation values, scaling, coefficients, cutoff and source model hash. A forecast month is exclusive: the October artifact cannot be used to qualify a November opening.

The source labels retain the original $27.60 round-trip training cost. That label convention does not replace actual broker commissions or historical economic replay costs. The score describes the trained large-loss label; it is not a win probability.

Re-export from the existing local research environment:

```powershell
.test-results/iti-bull-entry-filter-v1/models/venv/Scripts/python.exe scripts/Research/Export-EsMorningModels.py
```

The exporter performs no fit, market-data download or order submission. It verifies the training cutoff and saved reference predictions before writing artifacts. Its source joblib files are trusted local research artifacts, not arbitrary uploaded pickle files.

C# numerical verification:

```powershell
dotnet test TomasAI.IFM.Domain.Trade.UnitTests/TomasAI.IFM.Domain.Trade.UnitTests.csproj --filter FullyQualifiedName~EsMorning
dotnet test TomasAI.IFM.Domain.MarketData.Analytics.UnitTests/TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.csproj --filter FullyQualifiedName~EsMorning
```

These commands run calculation, serialization and durable-owner tests. They do not prove a funded opening, emulator-generated closing fills, financial reconciliation or desktop UI behavior. The plan's full-host and UI gates remain separate required qualifications.
