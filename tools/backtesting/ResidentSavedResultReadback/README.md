# Normal saved resident archive readback

Prepared only. Do not run until the coordinator supplies the genuine run ID, generation, saved output and host configuration. This tool does not save, select, restart, replay, dispatch, or change a resident session.

The verifier calls the exact public normal API from the candidate package:

```csharp
await BacktestingResidentArchiveReader.ReadAsync(resultsRoot, runId, generation,
    savedOutput.SavedArtifact, receiveOneOriginalBatch, cancellationToken);
```

It supports the ordinary v1 JSON artifact and the v2 manifest. The normal reader validates the artifact/manifest hash, run/generation/source scope, every compressed/expanded part hash and budget, sequence, snapshot identity and complete operator roster. This helper additionally compares every original snapshot and decision commitment with the actual audit database metadata, all group hashes and all source-stream revisions. It reads one original batch at a time and never invokes an evaluator or materializes a new strategy result.

The normal result root is `<host-config.StateRoot>\results\resident` (BacktestingResidentHost.cs). V2 artifact layout is `<runId:N>\<generation>\<SavedArtifact.Revision>.archive\manifest.json`; legacy is `<runId:N>\<generation>\<revision>.json`. Pass the result root, not an individual archive directory.

## Ready compiled tool

`C:\Users\basil\Documents\Codex\2026-12-14\i-x20\normal-saved-result-readback-v2\out\ResidentSavedResultReadback.dll`

The build manifest alongside its build directory pins every actual candidate reference and the helper source/DLL. Compilation succeeded without executing the tool. Rebuild against a different package only if the actual runtime package changes:

```powershell
& .\Build.ps1 -ReferencePackage <actual-package> -OutputDirectory <fresh-C-build-dir>
```

## Commands to use after the supplied run has completed and saved

First preserve the exact normal GET `/api/backtesting/runs/{runId}/output` or its existing `saved-results.json` response. It must have `saveState: Saved`, a non-null `savedArtifact`, actual financial material ownership Joined/flat/drained, and audit Complete with no drops/unconfirmed. Do not replace it with a reconstructed envelope or change SaveState.

Capture only narrow audit metadata from the actual run database, using a repeatable-read READ ONLY transaction and fixed table allowlist. The script never obtains source payload bodies or private DSNs in its output. It does not require the host to remain running:

```powershell
$run='<ROOT-PROVIDED-GENUINE-RUN-ID>'
$generation=<ROOT-PROVIDED-GENERATION>
$hostConfig='<ACTUAL-HOST-CONFIG.json>'
$saved='<ACTUAL-SAVED-OUTPUT.json>'
$audit='<FRESH-C-EVIDENCE-DIR>\audit-metadata.json'
& C:\repos\ifm-integration-v24\tools\backtesting\ResidentSavedResultReadback\Capture-AuditMetadata.ps1 -HostConfigurationPath $hostConfig -SavedOutputPath $saved -RunId $run -Generation $generation -OutputPath $audit -ExpectedGroups 303
```

Then execute the compiled normal reader and audit comparison:

```powershell
$package='C:\Users\basil\Documents\Codex\2026-12-14\i-x20\snapshot-acceptance-candidate-v1'
$c=Get-Content -Raw -LiteralPath $hostConfig|ConvertFrom-Json
$resultsRoot=Join-Path $c.StateRoot 'results\resident'
$proof='<FRESH-C-EVIDENCE-DIR>\normal-archive-readback-proof.json'
dotnet C:\Users\basil\Documents\Codex\2026-12-14\i-x20\normal-saved-result-readback-v2\out\ResidentSavedResultReadback.dll $package $resultsRoot $saved $audit $run $generation 303 $proof 60aafba8214dcbf7ae00e341b32c9ff5f0029d0fe57a602d2877e41c76b7b1d1
```

The checker requires 303 batches/selection groups, 1,212 snapshots and 6,060 decisions, each strategy present 303 times. Required event-family counts are 1,212 signal records, 6,060 pipeline decisions, and 1,212 finalizations; optional extra committed families are reported rather than silently omitted. Every source checkpoint must equal its actual committed event-stream head and have a gap-free closed revision set. All audit rows are checked against the archived run, source epoch, canonical hashes and original IDs. The source/preset hashes in the saved input must match the supplied genuine payload pin.

It also requires the saved actual financial owner to have materialStarted and release qualification, a complete retired flat financial publication, and exact filled-receipt association to the original risk/evaluation/snapshot. Any actual close must retain its latched exit reason/time and an explicitly labelled monitor-delivery ordinal, or null ordinal for a clock/fill-only decision. No profitability or entry is assumed; the proof reports actual cash, receipt counts and close reasons. A financially active NoTrade run remains distinguishable from disabled execution.

The checker never overwrites a prior proof. It writes `Passed: true` only after the complete normal archive and all captured audit metadata validate. A failure leaves all inputs and live state untouched.

## Independent projected UI checks when the run is supplied

While its normal host is still available, read only the run/generation-fenced `/display` pages (up to 128 rows) and `/charts` pages (up to 2,048 source rows). Confirm all 303 selected MorningBull workflow rows, stable console IDs and truthful labels, exact receipt/exit metadata, and the complete 114,371 original ES ticks across 56 source pages. Count ITI markers from authentic publication kinds; price milestones remain workflow rows and do not become ITI markers. Exact tick timestamps/prices/order and the source/preset hashes must match the genuine prepared payload. Controller JSON is projection evidence, not by itself proof of a rendered UI frame. The coordinator will provide the active UI/run before an actual visual inspection.
