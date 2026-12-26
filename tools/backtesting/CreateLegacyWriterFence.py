"""Pin independently observed source quiescence. This attests no financial closure."""
import argparse
import datetime
import hashlib
import json
import pathlib

root=pathlib.Path(__file__).resolve().parents[2]
parser=argparse.ArgumentParser()
parser.add_argument("database_export")
parser.add_argument("new_output")
parser.add_argument("--namespace",default="IFM.LegacyControl.Docker.ifm_backtest_control.bc8faeb3e01442d58b59ebaf9ef9d034")
args=parser.parse_args()
output=pathlib.Path(args.new_output).resolve()
if not output.is_relative_to((root/".artifacts/w13/evidence").resolve()) or output.exists():
    raise SystemExit("New owned fence output required")

def raw(path):
    path=pathlib.Path(path).resolve()
    if any(p.is_symlink() or p.is_junction() for p in (path,*path.parents)):
        raise ValueError("Linked observation input rejected")
    return path.read_bytes()

def digest(data):
    return hashlib.sha256(data).hexdigest()

def pin(path):
    path=pathlib.Path(path).resolve();content=raw(path)
    return dict(path=str(path),bytes=len(content),sha256=digest(content))

source_identity=root/".artifacts/w03/evidence/actual-legacy-pg17-source-identity-v1.json"
snapshot=root/".artifacts/w03/evidence/actual-legacy-pg17-volume-snapshot-qualified-v2.json"
lease_path=root/".artifacts/w13/evidence/legacy-source-read-fence-lease-v2.json"
observation_path=root/".artifacts/w13/evidence/legacy-source-writer-observation-v2.json"
db=json.loads(raw(args.database_export));capture_bytes=raw(snapshot);capture=json.loads(capture_bytes)
lease=json.loads(raw(lease_path));observation=json.loads(raw(observation_path))
if db["schema"]!="IFM.Backtesting.LegacyControlDatabaseReadSnapshot.v1" or db["database"]!="ifm_backtest_control" or db["transactionIsolation"]!="RepeatableReadReadOnly":
    raise ValueError("Actual dedicated read-only export required")
if db["sourceSnapshotManifestSha256"]!=digest(capture_bytes) or digest(db["sourceSchemaJson"].encode())!=db["sourceSchemaSha256"]:
    raise ValueError("Actual corrected snapshot/schema pins changed")
if capture["schema"]!="IFM.Backtesting.CanonicalReadOnlyLegacyPostgresVolumeSnapshot.v2" or not all(capture[key] for key in ("allRegularFilesCopied","freshCorrectedSourceRosterValidated","sourceIdentityUnchanged","copyReadbackValidated")) or capture["sourceFileMode"]!="rb":
    raise ValueError("Full corrected read-back qualification required")
if lease["SourceImageBytes"]!=capture["sourceImageBytes"] or lease["SourceFirstMiBSha256"]!=capture["sourceFirstMiBSha256"] or not lease["ReadOnlyFileAccess"] or lease["WriteAndDeleteSharingAllowed"]:
    raise ValueError("Actual read-only source lease mismatch")
now=datetime.datetime.now(datetime.timezone.utc)
observed=datetime.datetime.fromisoformat(observation["observedAtUtc"])
expires=datetime.datetime.fromisoformat(lease["LeaseAcquiredAtUtc"])+datetime.timedelta(minutes=lease["MaximumMinutes"])
if not datetime.timedelta(0)<=now-observed<datetime.timedelta(minutes=2) or now>=expires:
    raise ValueError("Fresh live writer observation and unexpired source lease required")
if not all(observation[key] for key in ("originalDockerDesktopStopped","readFenceLeaseAlive","readFenceLeaseUnexpired","originalSourceEngineStopped","writerProcessesAbsent")) or observation["dockerProcesses"] or observation["ifmSourceWriters"] or observation["dockerLinuxEnginePipePresent"] or observation["readFenceProcessId"]!=lease["ProcessId"] or int(observation["readFenceProcessStartedUtcTicks"])!=lease["ProcessStartedUtcTicks"]:
    raise ValueError("Original engine/writers must be observed stopped under the exact source lease")
proofs=[source_identity,lease_path,observation_path,root/"tools/backtesting/Hold-LegacySourceReadFence.ps1",root/"tools/backtesting/Capture-LegacyWriterObservation.ps1",root/".artifacts/w13/evidence/vhdx-boundary-correction-proof-v2.json"]
fence=dict(schema="IFM.Backtesting.LegacySourceWriterFence.v1",legacyNamespace=args.namespace,
    sourceSnapshotManifestSha256=digest(capture_bytes),sourceIdentitySha256=digest(raw(source_identity)),sourceSchemaSha256=db["sourceSchemaSha256"],
    admissionClosed=True,originalSourceEngineStopped=True,writerProcessesAbsent=True,
    operatorIdentity="Codex /root: user-authorized stopped-source inventory; no financial disposition authorization",
    observationEvidenceSha256=digest(raw(observation_path)),fenceKind="ReadOnlySourceVhdxLeaseAndStoppedOriginalEngine",evidencePins=[pin(p) for p in proofs])
output.parent.mkdir(parents=True,exist_ok=True)
with output.open("x",encoding="utf-8") as stream:
    json.dump(fence,stream,indent=2);stream.write("\n")
print(json.dumps(dict(status="AuditTimeSourceWriterFencePinned",path=str(output),sha256=digest(raw(output)),financialClosureAttested=False)))
