"""Create a NEW private integration package. This does not qualify bootstrap or start any service."""
import argparse
import datetime
import hashlib
import json
import os
import pathlib
import shutil
import subprocess

root = pathlib.Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument("package_directory")
args = parser.parse_args()
target = pathlib.Path(args.package_directory).resolve()
allowed = root / ".artifacts/w13/packages"
if not target.is_relative_to(allowed.resolve()) or target == allowed.resolve() or target.exists():
    raise SystemExit("A new private directory beneath .artifacts/w13/packages is required.")

def safe(path):
    path = pathlib.Path(path)
    for item in (path, *path.parents):
        if item.is_symlink() or item.is_junction():
            raise ValueError("Linked package paths are forbidden")
    return path

def sha(path):
    result = hashlib.sha256()
    with safe(path).open("rb") as stream:
        for block in iter(lambda: stream.read(4 * 1024 * 1024), b""):
            result.update(block)
    return result.hexdigest()

def pin(path):
    path = safe(path).resolve()
    return dict(Path=str(path), Bytes=path.stat().st_size, Sha256=sha(path))

worker = root / ".artifacts/w13/overlay/TomasAI.IFM.Application.Backtesting.RunHostV2/net11.0"
controller = root / "tools/backtesting/CaseControl.Host/bin/Debug/net11.0"
frozen = root / "TomasAI.IFM.Application.Backtesting.RunHost/bin/Debug/net11.0"
platform_assets={}
for name in ("Microsoft.Data.SqlClient.dll","System.DirectoryServices.Protocols.dll","System.Management.dll","System.Runtime.Caching.dll"):
    matches=list((frozen/"runtimes/win/lib").rglob(name))
    if len(matches)!=1:
        raise ValueError("One exact accepted Windows implementation is required: "+name)
    platform_assets[name]=matches[0]
for path in (worker / "TomasAI.IFM.Application.Backtesting.RunHostV2.dll", controller / "CaseControl.Host.dll"):
    if not path.is_file():
        raise SystemExit("Both final private worker and controller builds are required.")
safe(target)
target.mkdir(parents=True)
files = []

def copy(source, relative, role):
    source = safe(source)
    destination = safe(target / relative)
    destination.parent.mkdir(parents=True, exist_ok=True)
    with source.open("rb") as incoming, destination.open("xb") as outgoing:
        shutil.copyfileobj(incoming, outgoing, 4 * 1024 * 1024)
        outgoing.flush()
        os.fsync(outgoing.fileno())
    actual = pin(destination)
    if actual["Sha256"] != sha(source):
        raise ValueError("Package copy hash mismatch")
    files.append(dict(Role=role, RelativePath=destination.relative_to(target).as_posix(), SourcePath=str(source.resolve()), **actual))

def copy_tree(source, destination, role, select_windows=False):
    for path in sorted(source.rglob("*")):
        if not path.is_file():
            continue
        # Debug symbol/probing metadata is not a runtime dependency. No ambient NuGet probing is packaged.
        if path.suffix == ".pdb" or path.name.endswith(".runtimeconfig.dev.json"):
            continue
        selected=platform_assets.get(path.name,path) if select_windows and path.parent==source else path
        copy(selected, pathlib.Path(destination) / path.relative_to(source), "AcceptedWindowsRuntimeImplementation" if selected!=path else role)

copy_tree(worker, "worker", "NormalWorkerManagedRuntime",True)
copy_tree(controller, "controller", "CaseControlRuntime",True)
copy_tree(frozen / "runtimes", "worker/runtimes", "FrozenPlatformRuntimeDependency")
sni=frozen/"runtimes/win-x64/native/Microsoft.Data.SqlClient.SNI.dll"
for part in ("worker","controller"):
    copy(sni,pathlib.Path(part)/sni.name,"AcceptedWindowsX64NativeSqlRuntime")
configuration = {}
for role, name in (("Application", "appsettings.json"), ("Development", "appsettings.Development.json")):
    copy(root / "TomasAI.IFM.Application.Api.Server" / name, pathlib.Path("configuration") / name, "PinnedNormalConfiguration")
    configuration[role] = pin(target / "configuration" / name)

case_root = root / ".artifacts/w02-contracts/morning-bull-profit-v3"
reference = json.loads((case_root / "reference.json").read_text(encoding="utf-8-sig"))
native = []
for descriptor in reference["artifacts"]:
    role = descriptor["role"]
    if role not in ("reference-ifm_market_data_native", "reference-ifm-backtesting-market-data-sessions"):
        continue
    name = role.removeprefix("reference-") + (".dll" if descriptor["schemaId"] == "Binary.Dll.v1" else ".exe")
    source = root / ".artifacts/w02-contracts/content" / descriptor["sha256"]
    if sha(source) != descriptor["sha256"] or source.stat().st_size != descriptor["bytes"]:
        raise ValueError("Accepted native reference mismatch")
    copy(source, pathlib.Path("native") / name, role)
    native.append(pin(target / "native" / name))
copy_tree(root / "tools/backtesting/schemas", "contracts/schemas", "PortableSchema")
copy_tree(root / "tools/backtesting/profiles", "contracts/profiles", "WorkloadProfile")
for name in ("ValidateMorningBullOracleAssertions.py", "DeriveMorningBullInputOracle.py", "ValidateMatrixDemandReview.py"):
    copy(root / "tools/backtesting" / name, pathlib.Path("evaluators") / name, "OfflineContractEvaluator")

source_rows = []
projects = [path for path in root.iterdir() if path.is_dir() and
            (path.name.startswith(("TomasAI.IFM.Application.Backtesting.Case","TomasAI.IFM.Application.Backtesting.RunHostV2","TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2")) or path.name in
             ("TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2", "TomasAI.IFM.Application.Backtesting.EpochOverlay",
              "TomasAI.IFM.Application.Backtesting.RunHostV2", "TomasAI.IFM.Application.Backtesting", "TomasAI.IFM.Application.Backtesting.RunHost"))]
projects.append(root / "tools/backtesting/CaseControl.Host")
projects.append(root / "tools/backtesting/WorkerBridge.ProtocolFixture")
projects.append(root / "tools/BacktestingLegacyInventory")
for project in projects:
    for path in sorted(project.rglob("*")):
        relative = path.relative_to(project)
        if path.is_file() and not {"bin", "obj"}.intersection(relative.parts) and path.suffix in (".cs", ".csproj"):
            source_rows.append(pin(path))
for name in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "NuGet.Config"):
    path = root / name
    if path.is_file():
        source_rows.append(pin(path))
source_rows.append(pin(pathlib.Path(__file__)))
source_manifest = target / "source-to-artifact-inputs.json"
source_manifest.write_text(json.dumps(dict(Version=1, Sources=source_rows,
    LinkedSourcesCompiledWithoutEditingInThisStage=True, ApplicationReference="DR1.DailyFutures.DependencyOverlay.20261217.v1"), indent=2) + "\n", encoding="utf-8")

feature_before = json.loads((root / ".artifacts/blocker-resolution/evidence/clockfix-daily-history-feature-binaries-before-v1.json").read_text(encoding="utf-8-sig"))
features = []
for before in feature_before["Files"]:
    actual = pin(target / "worker" / (before["Name"] + ".dll"))
    if actual["Sha256"] != before["Sha256"]:
        raise ValueError("Frozen history-producing assembly changed")
    features.append(actual)
host = pathlib.Path(shutil.which("dotnet") or "")
worker_pin = pin(target / "worker/TomasAI.IFM.Application.Backtesting.RunHostV2.dll")
protocol_hashes = [pin(target / part / "TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.dll")["Sha256"] for part in ("worker", "controller")]
if len(set(protocol_hashes)) != 1:
    raise ValueError("Mixed worker/controller protocol assemblies")
catalog_config=json.loads((root / ".artifacts/w03/evidence/control-host-inspection-config-v1.json").read_text(encoding="utf-8-sig"))
external_inputs=[]
for name in ("reference-baseline.json","source-inventory.json","package-inventory.json","effective-configuration.json"):
    external_inputs.append(dict(Role="AcceptedW01ReferenceIdentity",**pin(root/"Documents/system/backtesting-inventories/2026-12-17/w01-w02"/name)))
for entry in catalog_config["Cases"]:
    for role in ("CaseManifest","SchemaResolved","QualifiedResolved","CoverageReceipt","OracleAdmission"):
        expected=entry[role]
        actual=pin(pathlib.Path(expected["Path"]))
        if actual["Sha256"]!=expected["Sha256"]:
            raise ValueError("Accepted offline case catalog input changed")
        external_inputs.append(dict(Role=role,**actual))
for name in ("Application-Backtesting-Data-Driven-Development-Parity-Implementation-Plan-v1.md",
             "Application-Backtesting-Data-Driven-Development-Parity-Design-v1.md",
             "Application-Backtesting-Data-Driven-Development-Parity-Specification-v1.md"):
    path=pathlib.Path("C:/repos/IFM/Documents/system")/name
    if path.is_file():
        external_inputs.append(dict(Role="ReadOnlyAuthoritativePlanningReference",**pin(path)))
manifest = dict(Version=2, ProtocolVersion="CaseWorkerEpochFence.v2", ExecutionMode="NormalApplication",
    Status="WorkerIntegrationCandidate", BootstrapPackageReady=False, FinalCandidateFrozen=False,
    CreatedAtUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
    WorkerAssemblySha256=worker_pin["Sha256"], WorkerAssembly=worker_pin,
    ControllerAssembly=pin(target / "controller/CaseControl.Host.dll"), DotnetExecutable=pin(host),
    ConfigurationFiles=configuration, NativeArtifacts=native, FrozenFeatureAssemblies=features,
    ExternalImmutableInputs=external_inputs, AcceptedCaseCatalog=catalog_config["Cases"],
    ExplicitContentStore=str((root / ".artifacts/w02-contracts/content").resolve()),
    SourceToArtifactInputs=pin(source_manifest), Files=files,
    SelectedPlatform="WindowsX64", PlatformRuntimeSelection={name:pin(path) for name,path in platform_assets.items()},
    SdkVersion=subprocess.check_output([str(host), "--version"], text=True).strip(),
    InstalledRuntimes=subprocess.check_output([str(host), "--list-runtimes"], text=True).splitlines(),
    NormalApplicationStarted=False, MarketReplayStarted=False, FullLifecycleExecuted=False,
    RequiredNextGates=["W04 exact fresh resource preparation/retirement and effect ownership", "W05 remaining ordering/comparison contracts", "W10a enforcing early supervision", "W13a BootstrapPackageReady review before W06"],
    LaunchDiscovery=dict(Executable=str(host.resolve()), Assembly=worker_pin["Path"], Arguments=["<selected assembly>", "--backtesting-worker-v2", "<owned invocation>"],
        InstalledWorkerFallback=False, AmbientConfigurationFallback=False, NugetDevelopmentProbingPackaged=False),
    HarnessOverlay=dict(BaseReference=reference["referenceId"], ReplacedAssembly="TomasAI.IFM.Application.Backtesting.dll",
        PreviousSha256=next(x["sha256"] for x in reference["artifacts"] if x["role"] == "reference-TomasAI.IFM.Application.Backtesting"),
        Candidate=pin(target / "worker/TomasAI.IFM.Application.Backtesting.dll"),
        Reason="Harness orchestration epoch/final-cut integration; no strategy/domain feature assembly replacement; W01 startup proof does not qualify this package."))
manifest_path = target / "runtime-package-manifest.json"
manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
print(json.dumps(dict(Status=manifest["Status"], Package=str(target), Manifest=pin(manifest_path), Files=len(files), Sources=len(source_rows), BootstrapPackageReady=False)))
