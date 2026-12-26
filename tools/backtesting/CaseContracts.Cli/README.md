# W02 portable case contracts

The CLI resolves immutable case packages and performs offline source coverage qualification. Qualification uses frozen normal managed archive/calendar/cache implementations and a separately pinned DBN SDK decoder. It does not start the application, connect to databases or transport, create orders or authorize trading.

```powershell
dotnet build tools/backtesting/CaseContracts.Cli/CaseContracts.Cli.csproj
dotnet tools/backtesting/CaseContracts.Cli/bin/Debug/net11.0/CaseContracts.Cli.dll export-schemas <new-schema-directory>
dotnet tools/backtesting/CaseContracts.Cli/bin/Debug/net11.0/CaseContracts.Cli.dll resolve <package-root> --content-store <content-directory> --output <new-evidence-directory>
```

Descriptors use `sha256:<lowercase digest>` and map to `<content-directory>/<digest>`. No environment, latest-file, network or installed-profile fallback is used. Package-relative paths remain inside the package; links/reparse/alternate-stream targets are rejected. Accepted bytes are detached from the filesystem. `resolve` admits opaque formats by byte/hash only; `qualify` separately verifies supported decoders, producer/source coverage, normal APIs and history lineage. The CLI bounds accepted artifacts at 512 MiB each, two billion bytes total and 512 unique artifacts.

Resolution produces `resolved-case.json`, field origins, differences and `schema-ready-receipt.json`. Resolution alone is `SchemaReady`, with `CoverageValidated=false`. Evidence output must be a new directory. Rejected input exits 2; incomplete coverage exits 3. No CLI command launches a worker or materializes its runtime input directory.

To author a new package from retained W01 inputs:

```powershell
C:/Python312/python.exe tools/backtesting/PackPreparedHistoryInputs.py --manifest <original-manifest.json> --output <new-history-snapshot>
C:/Python312/python.exe tools/backtesting/AuthorMorningBullContractPackage.py --history-snapshot <new-history-snapshot> --output <new-package-directory>
```

Packing hashes raw inputs into bounded ZIP shards without recalculating features. Authoring preserves normal worker DTO payloads with portable content identities, explicit source/owner mappings and the independent Morning Bull oracle. It rederives and checks the oracle economic input projection. Original archives and the earlier W02a v1 package remain unchanged.

Offline qualification and optional runtime binding compilation:

```powershell
dotnet tools/backtesting/CaseContracts.Cli/bin/Debug/net11.0/CaseContracts.Cli.dll qualify <package-root> --content-store <content-directory> --output <new-evidence-directory> --sdk-decoder <absolute-decoder.exe> --sdk-sha256 <captured-sha256> --runtime-bindings <binding-request.json>
```

Qualification retains `schema-resolved-case.json` as the base identity. Only positive coverage produces `resolved-case.json` marked `CoverageValidated`, pinned to the base and coverage receipt, with updated field origins. Without positive coverage, runtime bindings are not compiled. The external PascalCase binding request supplies run/generation/request/infrastructure identity, state root, explicit PG/NATS endpoints, distinct credential handles and logical account role. It contains no credential values. Bound paths and namespace names are derived deterministically; resources are neither provisioned nor contacted.

`TradingAuthorized=false`, `RuntimeOwnershipVerified=false`, `LaunchAuthorized=false` and `RuntimeHostIntegrationRequired=true` remain explicit. The frozen worker host requires W03/W13 integration of the history-path adapter before portable inputs can be admitted. Actual readiness, financial witness verification and full trade lifecycle acceptance remain later gates. Matching expected economics alone does not establish financial durability.

Current scope is `DailyFutures.v1`, one session, with options excluded. Development and full lifecycle tests remain stopped.
