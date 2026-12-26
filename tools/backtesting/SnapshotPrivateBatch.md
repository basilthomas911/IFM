# Private snapshot batch runner

`Invoke-SP10PrivateSnapshotBatch.ps1` starts one new owned native PostgreSQL component and runs a bounded list of cases sequentially. Every controller invocation receives a unique evidence name, which also gives it a fresh controller namespace. The controller generates a new run ID, database and runtime principal for each invocation. PostgreSQL initialization is shared; trading/audit/control state is not.

The manifest contract is `IFM.SP10.PrivateSnapshotBatch.v1`:

```json
{
  "Schema": "IFM.SP10.PrivateSnapshotBatch.v1",
  "ControllerExecutable": {"Path":"absolute versioned apphost","Bytes":74240,"Sha256":"64 lowercase hex"},
  "MaximumControllerPhysicalSeconds":900,
  "MaximumLogBytes":4194304,
  "MaximumBatchDiskBytes":10737418240,
  "MaximumBatchOriginalBytes":5368709120,
  "Cases":[{
    "CaseId":"MorningBull.Profit.Opening",
    "Admission":{"Path":"absolute admission v2","Bytes":1,"Sha256":"..."},
    "CaseFile":{"Path":"absolute bundle/case.json","Bytes":1,"Sha256":"..."},
    "ClockFile":{"Path":"absolute bundle/clock.json","Bytes":1,"Sha256":"..."},
    "SourceArtifactRoster":{"Path":"absolute bundle/source-artifacts.json","Bytes":1,"Sha256":"..."}
  }]
}
```

Omit `SourceArtifactRoster` only when the actual bundle has none. The runner verifies its own manifest SHA, all case/admission pins, every admission v2 resource/profile/effect/package/policy pin and every declared source before infrastructure starts. It repeats mutable-file pin checks immediately before each invocation. Maximum32 cases, bounded source roster, finite physical controller time and finite per-stream logs are required.

Use `-ValidateOnly` first. This performs no native launch, database access or strategy invocation. Actual execution is explicitly opt-in by omitting that switch. The first failure stops the batch. Whole-component byte/retention ceilings cannot exceed any admitted resource profile. Before each attempt, a bounded scan (200,000 entries, depth64,30seconds) conservatively counts every component file as original retention and reserves one next attempt’s full declared original budget. This includes prior attempts and PostgreSQL files. Physical controller monitoring remains responsible during each attempt; this check does not replace it. Every attempted case gets an invocation receipt, exact exit code/failure category, stdout/stderr originals and physical duration. The batch receipt records owned PostgreSQL shutdown separately from case outcomes. Exit0 is not a decision or parity acceptance claim.

The existing guarded `Invoke-W04PrivatePostgres.ps1` owns start/stop. The runner never adopts an existing listener or old data directory, and retains partial initialization cleanup ownership checks. On controller timeout it kills/joins the exact retained process and its descendants; missing/failed controller join remains a technical failure. No assertion that a crashed controller's worker completed is invented.

The source helper `SnapshotBatchProcess.cs` is compiled only by actual execution. Validation-only qualification compiles it separately without launching anything. Source/validation evidence lives under `.artifacts/sp10/controller-batch-component`.
