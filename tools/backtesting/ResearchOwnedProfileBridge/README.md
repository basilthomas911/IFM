# Owned nonfinancial research bridge

This leaf reuses frozen v31d causal source, current normal C# workflow and the existing `ResearchLegacyExecution` model. It supplies no broker/financial implementation. The separate owned `SnapshotWorker` and original research controller provide private PostgreSQL audit, source readback, preservation and retirement. A component proof or authored case cannot assert those occurred.

The declared happy fixture is January 3, 2025, original source row 159040 (`NativeMilestone`, `Bull.First25Crossing`), with original prices through the Morning Bull window end at 11:00 Eastern. This is test-data selection, not a strategy-side lookup. Original expected entries/exits/PnL are absent from the slice, producer and runtime source roster; Root holds the independent oracle only for post-run comparison.

The source prefix uses the actual frozen generator/normal accumulators, actual original volume, authentic V3 supplement and retained original guard/H2 features. Numeric history is not recalculated. The scenario starts fresh modeled $100,000 state at its declared cut; earlier trades from that full research day are not replayed or represented as fresh financial state. All missing-market and policy assumptions remain explicitly modeled and cannot claim live publication or financial authority.

## Frozen prepared artifacts

- Current source case: `.artifacts/sp15-owned/jan3-source-case-v3`, case SHA `217b5e6a31d381df0cd344a9dbe8d6016fc4ae233b7b571987a060147b5e54da`.
- Case v3 only corrects the clock speed units to `ratio`; source nanoseconds, snapshot bodies/hashes and source tape are unchanged. The earlier invalid artifacts are retained.
- Exact price tape SHA `3764a28abb411801f47d1aa36cca5fe399346d6ef4d626ead837bf4f9007f042`, bound by the producer descriptor used in the owned scenario.
- Roles: `.artifacts/sp11a/research-current-owned-v4`; manifests remain `ComponentOnly` until Root review. All nine v31d semantic files are exact. Host dependency graphs use actual compiler library identities; package guards were not relaxed.
- FALSE invocation packet: `.artifacts/sp15-owned/current-owned-draft-v2/batch-DRAFT.json`, SHA `5c14bd439041f021fcaf50562fc6ac3ae84d50525c74b5b813f834a3eb6795ce`.
- Normal Core factory component: `.artifacts/sp15-owned/jan3-normal-factory-check-v2/component-proof.json`; twenty actual operator decisions, one Morning Bull prepared intent and one `NotDispatchedByProfile` collector receipt, with no broker receipt. Exact snapshot equivalence supports reuse for case v3; this is not an owned PostgreSQL run.

The earlier v3 owned invocation failed before any worker or strategy executed: the frozen research dependency overlay replaced newer controller control-store members. The v4 packet restores the accepted controller CaseControl/CaseControl.Persistence family identically in both roles. All nine economic modules stay unchanged. The focused `controller-abi-regression-v1/qualification.json` reproduces the old missing-member failure and JIT-prepares all actual controller async state machines successfully with v4; neither check invokes controller methods or infrastructure. The failed invocation and prior packages are retained. This check extends assembly resolution checks; it does not assert an owned run passed.

The current profile deliberately declares 32 MiB response bytes. The prior 4 MiB SQL response budget restricted individual audit fields to roughly 99 KiB, below the actual 173–231 KiB snapshots. The current bounded per-field budget is roughly 798 KiB; the individual event/snapshot limit stays 1 MiB. No global limit or financial profile was changed.

## Commands and admission boundary

Builds and all executions use a fresh output directory; never rebuild a sealed package. The role project links the existing worker source unchanged:

```powershell
dotnet build tools/backtesting/SnapshotResearchWorkerRole/SnapshotResearchWorkerRole.csproj -o <NEW-worker-build>
dotnet build tools/backtesting/ResearchOwnedProfileBridge/ResearchOwnedProfileBridge.csproj -o <NEW-bridge-build>
python tools/backtesting/Prepare-ResearchOwnedPacket.py --destination <NEW-.artifacts/sp11a-root> --case-bundle .artifacts/sp15-owned/jan3-source-case-v3
```

Only Root may create reviewed `BootstrapReady` role manifests and a new true admission, after independent package/source/effect/resource review. Root serializes private PostgreSQL ownership with the financial pretrade task. FALSE draft validation starts no process or database:

```powershell
tools/backtesting/Test-SP10SnapshotDraftBatch.ps1 -BatchManifest .artifacts/sp15-owned/current-owned-draft-v2/batch-DRAFT.json -BatchManifestSha256 5c14bd439041f021fcaf50562fc6ac3ae84d50525c74b5b813f834a3eb6795ce -ValidateOnly
```

After a genuine owned run, Root constructs `SP15.OwnedResearchAuditInput.v1` with exact pins for the actual audit readback, independent administrative observation, case, producer, slice and source tape; actual run/generation/profile/package identities are mandatory. Invoke the frozen bridge:

```powershell
dotnet .artifacts/sp15-owned/current-research-bridge-v7/ResearchOwnedProfileBridge.dll actual-execution <actual-input.json> <SHA256> <NEW-output-directory>
```

The bridge applies the existing independent source/admin anchor, reads the actual persisted twenty decisions, obtains prepared instructions through `HistoricalResearchWorkflowRunner.ReadPrepared`, and supplies original chronological price/native facts to `ResearchLegacyExecution`. It does not invoke a workflow again, connect to PostgreSQL, force an exit or issue a financial command. Root must independently compare actual modeled open/close results to the held oracle, then verify preservation and retirement. A nonprofitable, missing, nonflat, unknown or conflicting result returns nonzero with retained output.

SP15 acceptance remains scoped: full historical intermediate traces are unavailable and the full corpus retains sixteen sessions/twenty strict numerical NONPASS fields. This bridge cannot turn either limitation into exact parity. Financial lifecycles, development startup and rollout remain stopped.
