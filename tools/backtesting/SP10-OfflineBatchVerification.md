# Offline SP10 batch verification

Use the frozen copy of `Invoke-SP10OfflineBatchVerification.ps1` and its adjacent `SnapshotOfflineVerifyProcess.cs`. This tool only reads completed invocation artifacts and launches pinned offline verifier apphosts; it never starts the controller, worker, database, evaluator or application.

```powershell
& '<frozen-tool>/Invoke-SP10OfflineBatchVerification.ps1' `
  -RepositoryRoot 'C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm' `
  -BatchRoot '<actual batch ComponentRoot>' `
  -OutputRoot '<new output directory>'
```

Defaults pin the frozen Opening-v3/Matrix-v3 relocation receipts and the sealed12-case matrix/3-case AF Bear source indexes. Every verifier closure file is verified and held read-only for the operation. Overrides require explicit relocation/source receipt SHA values. Verifier execution has a180second physical timeout and1MiB output log limit by default, with finite supported maxima.

The genuine batch manifest establishes all declared cases. Only top-level per-case invocation receipts with the exact attempt schema are used; `batch-invocation.json` is explicitly excluded from that roster. Raw case SHA matches a preauthored expected file; the fixed96a2... raw opening case uses the independent SP02 opening oracle. Supplemental cases supply all3 sealed boundary pins. No assertions are authored from actual results or sent back into runtime.

For each invocation, the tool uses its exact controller state run/generation (or authenticated immutable head/snapshot if the execution header lacks state), derives that GUID's preserved folder, verifies the controller's preservation hash plus all original roles/byte hashes, and writes an independent verification manifest/result/binding. It never chooses a latest run folder. Missing required evidence produces an explicit failed case. Declared cases with no actual invocation receipt are NotExecuted. Extra/duplicate/foreign invocation records fail rather than silently disappear.

`verification-summary.json` separates Accepted, Failed and NotExecuted. Accepted requires both a zero verifier exit and its actual positive typed business-verification result. Controller exit0 alone never proves acceptance. Nonfinancial decisions and sequences do not qualify fills, exits, broker submission or PnL lifecycles. Return status is nonzero when any case failed/notexecuted; the preserved summary is the authoritative classification.

Validation on genuine prior retained artifacts produced1Accepted fresh repeat,1Failed incomplete stateful run and14NotExecuted, with no infrastructure invocation. The initialv1 metadata-admission failure is preserved separately; v2 corrected collision with PowerShell's automatic Matches variable. Previous case/source/tool/evidence seals remain unchanged.
