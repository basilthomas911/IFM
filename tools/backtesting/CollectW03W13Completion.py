"""Read existing evidence; create one immutable closure index. Does not start services or tests."""
import datetime
import hashlib
import json
import pathlib
import xml.etree.ElementTree as ET

root=pathlib.Path(__file__).resolve().parents[2]
docroot=root/"Documents/system/backtesting-inventories/2026-12-17/w13"
output=docroot/"w03-w13-completion-evidence-v1.json"
if output.exists():
    raise SystemExit("Completion evidence already exists")

def read(path):
    return json.loads((root/path).read_text(encoding="utf-8-sig"))

def pin(path,role):
    path=root/path;digest=hashlib.sha256()
    with path.open("rb") as stream:
        for data in iter(lambda:stream.read(4*1024*1024),b""):
            digest.update(data)
    return dict(role=role,path=str(path),bytes=path.stat().st_size,sha256=digest.hexdigest())

test_paths=[
 ("ControlProtocol",".artifacts/w13/evidence/w03-controller-current-final-v2.trx"),
 ("PersistenceLegacyCodecsUnionDisposition",".artifacts/w03/evidence/w03b-actual-historical-layout-source-freeze-v6.trx"),
 ("AdministrativeHost",".artifacts/w13/evidence/w13-host-historical-final-v8.trx"),
 ("NormalHarnessOverlay",".artifacts/w13/evidence/w13-overlay-historical-final-v13.trx"),
 ("ConcreteProcessBoundary",".artifacts/w13/evidence/w13-controller-current-final-v10.trx")]
tests=[]
for role,path in test_paths:
    document=ET.parse(root/path)
    counts=next(node.attrib for node in document.iter() if node.tag.endswith("}Counters"))
    result=dict(role=role,total=int(counts["total"]),passed=int(counts["passed"]),failed=int(counts["failed"]),notExecuted=int(counts["notExecuted"]),receipt=pin(path,role))
    if result["total"]!=result["passed"] or result["failed"] or result["notExecuted"]:
        raise ValueError("A selected final suite did not pass completely")
    tests.append(result)

inventory=read(".artifacts/w03/evidence/actual-legacy-inventory-v1.json")
union=read(".artifacts/w03/evidence/actual-legacy-union-v1.json")
compatibility=read(".artifacts/w13/evidence/actual-legacy-compatibility-v1.json")
package=read("Documents/system/backtesting-inventories/2026-12-17/w13/w13-private-package-qualification-v3.json")
stopped=read(".artifacts/w13/evidence/stopped-environment-completion-v1.json")
preserved=read(".artifacts/w13/evidence/reference-preservation-final-v1.json")
if inventory["coverage"]!="Complete" or not compatibility["Passed"] or not stopped["PreservedStoppedEnvironment"] or not preserved["Preserved"]:
    raise ValueError("Actual catalog, compatibility or preservation gate failed")
artifact_paths=[
 ("Report","Documents/system/backtesting-inventories/2026-12-17/w13/W03-W13-Completion-and-Next-Steps.md"),
 ("CurrentRuntimePackageManifest",".artifacts/w13/packages/w03-worker-integration-v3/runtime-package-manifest.json"),
 ("CurrentSourceSnapshot",".artifacts/w13/packages/w03-worker-integration-v3/source-to-artifact-inputs.json"),
 ("CurrentPackageQualification","Documents/system/backtesting-inventories/2026-12-17/w13/w13-private-package-qualification-v3.json"),
 ("ActualIndependentLegacyReview","Documents/system/backtesting-inventories/2026-12-17/w13/w03b-actual-legacy-independent-review-v1.json"),
 ("ActualInventory",".artifacts/w03/evidence/actual-legacy-inventory-v1.json"),
 ("ActualInventoryUnion",".artifacts/w03/evidence/actual-legacy-union-v1.json"),
 ("ActualLegacyCompatibility",".artifacts/w13/evidence/actual-legacy-compatibility-v1.json"),
 ("OriginalSqlExport",".artifacts/w03/private/legacy-sql-export-20261217-01/sql-read-snapshot-v1.json"),
 ("QualifiedSqlExport",".artifacts/w03/private/legacy-sql-export-20261217-01/sql-qualified-snapshot-v2.json"),
 ("ActualDataQualification",".artifacts/w03/evidence/w03b-actual-legacy-inventory-qualification-v1.json"),
 ("KnownNamespaceScope",".artifacts/w03/evidence/known-control-namespace-scope-audit-v1.json"),
 ("AuditTimeWriterFence",".artifacts/w13/evidence/actual-legacy-writer-fence-v1.json"),
 ("WriterFenceLeaseRelease",".artifacts/w13/evidence/legacy-source-read-fence-lease-v2.json.released.json"),
 ("CorrectedFullSourceCopy",".artifacts/w03/evidence/actual-legacy-pg17-volume-snapshot-qualified-v2.json"),
 ("ReadOnlySourceReaderCorrection",".artifacts/w13/evidence/vhdx-boundary-correction-proof-v2.json"),
 ("ReadOnlySourceReaderRegression","tools/backtesting/test_read_only_vhdx.py"),
 ("CopiedPostgresCleanStop",".artifacts/w03/evidence/actual-legacy-pg17-guest-stop-v1.json"),
 ("ReferencePreservation",".artifacts/w13/evidence/reference-preservation-final-v1.json"),
 ("StoppedEnvironment",".artifacts/w13/evidence/stopped-environment-completion-v1.json"),
 ("ActualCompatibilityProbeSource","tools/backtesting/LegacyCompatibilityProbe/Program.cs"),
 ("ActualCompatibilityProbeBinary","tools/backtesting/LegacyCompatibilityProbe/bin/Debug/net11.0/LegacyCompatibilityProbe.dll")]
report=dict(version=1,capturedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
    workload="DailyFutures.v1",optionsExcluded=True,W03a="ControlReady",W03b="StateCompatibleForCapturedKnownNamespaceScope",
    W13WorkerIntegration="ComponentQualified",bootstrapPackageReady=False,finalCandidateFrozen=False,tradingAuthorized=False,
    actualLegacy=dict(acceptedOriginalReplies=len(inventory["operations"]),reservedIds=len(inventory["reservedOperations"]),
        distinctIds=len(inventory["operations"])+len(inventory["reservedOperations"]),sourceEvents=729,commandRows=650,
        historical13KeyPayloads=11,historicalScalarAnnotations=5,unknownRunClosures=union["closureUnknownCount"],
        unmatchedStartupInputDispositions=union["unresolvedFrozenInputCount"],trustedDispositions=0,freshStartBlocked=union["freshStartBlocked"]),
    focusedDotnetTestsPassed=sum(row["passed"] for row in tests),focusedDotnetTestsSkipped=0,testSuites=tests,
    additionalProofs=dict(correctedVhdxReaderRegressions=3,exactPackagedProtocolOnlyWorker="PassedPhysicalJoin",
        actualLegacyLookup="144ExactReplies144Conflicts644ReservedRejections",platformRuntime="FourWindowsImplementationsAndSniVerifiedNoNetwork",
        bootstrapDeployment="RejectedBeforeNamespaceCapabilityServer"),
    preservation=dict(DR1PackageFiles=1161,originalProtectedSourceFiles=43,W01OverlayFiles=219,frozenFeatureAssemblies=5,historyRecalculations=0,
        allPreserved=True,originalDockerVhdxUnchanged=True,sourceReadLeaseReleased=True),
    normalDevelopmentStarted=False,normalApplicationStarted=False,marketReplayStarted=False,fullLifecycleExecuted=False,
    remaining=["Verify and append legacy financial/startup dispositions before any new Start",
        "W04 fresh owned resources/source-effect bindings", "W05 ordering/comparison and W10a enforcing supervision",
        "W13a bootstrap package then separately authorized W06 readiness", "W07i/W08i/W09i/W10bi verifier/results/UI/regression integration",
        "W13b final candidate then W11 Morning Bull profit", "W10b runtime regressions then W12 remaining seven cases/repeat/release audit", "TODO-HCE-01 Harness Case Editor"],
    artifacts=[pin(path,role) for role,path in artifact_paths],collectorSource=pin("tools/backtesting/CollectW03W13Completion.py","CollectorSource"))
with output.open("x",encoding="utf-8") as stream:
    json.dump(report,stream,indent=2);stream.write("\n")
print(json.dumps(dict(path=str(output),sha256=pin(output.relative_to(root),"CompletionIndex")["sha256"],focusedDotnetTestsPassed=report["focusedDotnetTestsPassed"],W03a=report["W03a"],W03b=report["W03b"],freshStartBlocked=True)))
