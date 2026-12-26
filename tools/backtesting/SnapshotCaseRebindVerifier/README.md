# Independent compiled-provenance rebind verifier

This tool is independent of `SnapshotCaseProvenanceRebinder` and its Python canonical implementation. It uses the original frozen-v2 Contracts codecs only. It reads PE metadata to verify actual old/new Domain.Trade SHA256/MVID without loading or executing either strategy assembly. No evaluator, runtime, database, broker or original research is invoked.

The only permitted changes for each snapshot are the market policy implementation SHA/MVID, protection construction implementation SHA/MVID and its correctly recomputed self-hash, then snapshot hash. The case content hash must also be correctly recomputed. Every listed field must actually change; every other JSON leaf, type, array position and numeric lexeme must remain unchanged. No general metadata, version, policy or economic wildcard is allowed.

It independently validates the old and new protection recipes, snapshot schema/identity/canonical hashes, whole-case canonical hash and exact four-target source group hashes. Actual referenced source/config files are hashed against their declared locators. Original case-directory source/config/clock/effect/coverage/provenance bytes remain identical. Matrix expectations may change only `/caseSha256`; their tuples, prices, group identities, consumption assertions and scope remain unchanged. The original opening oracle/source/funding files use exact independent fixed pins. Unexpected new files are rejected. Both original full matrix/supplement seals and every file they pin are reverified.

The new15 expected-index entries must bind the actual new case and expected bytes. The separate AF Bear boundary oracle is byte-identical. Reports preserve original/new raw and logical case hashes, all640 permitted leaf paths, and26 derived four-target group bindings. This is source authoring verification; it does not establish behavior of the new compiled implementation. Its separate305-check code qualification and actual owned invocation remain distinct gates.

```powershell
dotnet build tools/backtesting/SnapshotCaseRebindVerifier/SnapshotCaseRebindVerifier.csproj -p:BuildProjectReferences=false
dotnet tools/backtesting/SnapshotCaseRebindVerifier/bin/Debug/net11.0/SnapshotCaseRebindVerifier.dll . .artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z <new-report.json>
dotnet test tools/backtesting/SnapshotCaseRebindVerifier.UnitTests/SnapshotCaseRebindVerifier.UnitTests.csproj --no-restore -p:BuildProjectReferences=false --logger 'trx;LogFileName=independent-case-rebind-verifier-final.trx' --results-directory .artifacts/sp10/provenance-rebound-independent-v1/test-results
```

Sixteen focused tests include genuine accepted-only rebind, rehashed forbidden quote/cash/time/trigger/config/version changes, forged protection/snapshot/case hashes, incorrect actual module identity, changed expected outcomes/price/scope, and duplicate JSON/numeric-lexeme changes. The tool never reads author-reported allowlists to decide what is allowed.
