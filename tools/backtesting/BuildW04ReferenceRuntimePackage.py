"""Create a new unqualified W04 integration package; never start or promote it."""
import datetime
import hashlib
import json
import pathlib
import shutil
import sys

root=pathlib.Path(__file__).resolve().parents[2]
target=(root/sys.argv[1]).resolve()
if not target.is_relative_to(root/'.artifacts/w04/packages') or target.exists():raise SystemExit('New W04 package directory required')
base=root/'TomasAI.IFM.Application.Backtesting.RunHost/bin/Debug/net11.0'
worker=root/'.artifacts/w13/overlay/TomasAI.IFM.Application.Backtesting.RunHostV2/net11.0'
controller=root/'tools/backtesting/CaseControl.Host/bin/Debug/net11.0'
core=root/'.artifacts/w04/reference-candidates/access-hooks-history-v1/history/TomasAI.IFM.Application.Api.Server.Core.dll'
def sha(p):
    with p.open('rb') as source:return hashlib.file_digest(source,'sha256').hexdigest()
def pin(p):return dict(Path=str(p.resolve()),Bytes=p.stat().st_size,Sha256=sha(p))
if sha(core)!='3d889230c8d25f12cb25f9c5990f9776be4101db7424f9dd713085532a0e2849':raise ValueError('Qualified history Core changed')
overrides={'TomasAI.IFM.Application.Api.Server.Core.dll':core}
overrides['TomasAI.IFM.Application.Backtesting.CaseCoverage.NormalBridge.dll']=controller/'TomasAI.IFM.Application.Backtesting.CaseCoverage.NormalBridge.dll'
for project,assembly,folder in [
 ('Storage','TomasAI.IFM.Framework.Storage','Storage'),('Messaging','TomasAI.IFM.Framework.Messaging.Nats','Messaging'),
 ('ApplicationStorage','TomasAI.IFM.Application.Storage','ApplicationStorage'),
 ('ManagedNative','TomasAI.IFM.Application.MarketData.Rust',None),('NativeControl','TomasAI.IFM.Application.Backtesting.Control',None),
 ('Worker','TomasAI.IFM.Application.Backtesting.Worker',None),('Emulator','TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator',None)]:
    directory=root/f'.artifacts/w04/reference-overlay/{folder}/net11.0' if folder else root/f'TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/{project}/bin/Debug/net11.0'
    overrides[assembly+'.dll']=directory/(assembly+'.dll')
for p in [worker/'TomasAI.IFM.Application.Backtesting.RunHostV2.dll',controller/'CaseControl.Host.dll',*overrides.values()]:
    if not p.is_file():raise ValueError('Missing explicit integration input: '+str(p))
target.mkdir(parents=True);files=[]
def copy(source,destination,role):
    for p in [source,destination,*destination.parents]:
        if p.is_symlink() or p.is_junction():raise ValueError('Linked package source/destination forbidden')
    before=pin(source);destination.parent.mkdir(parents=True,exist_ok=True)
    with source.open('rb') as incoming,destination.open('xb') as outgoing:shutil.copyfileobj(incoming,outgoing,4194304)
    after=pin(destination)
    if before['Sha256']!=after['Sha256'] or before!=pin(source):raise ValueError('Package input changed during copy')
    files.append(dict(Role=role,RelativePath=destination.relative_to(target).as_posix(),SourcePath=before['Path'],**after))
platform={}
for name in ['Microsoft.Data.SqlClient.dll','System.DirectoryServices.Protocols.dll','System.Management.dll','System.Runtime.Caching.dll']:
    matches=list((base/'runtimes/win/lib').rglob(name))
    if len(matches)!=1:raise ValueError('Exact accepted Windows runtime required')
    platform[name]=matches[0]
for source,part in [(worker,'worker'),(controller,'controller')]:
    for path in sorted(source.rglob('*')):
        if not path.is_file() or path.suffix=='.pdb' or path.name.endswith('.runtimeconfig.dev.json'):continue
        relative=path.relative_to(source)
        selected=(overrides|platform).get(path.name,path) if relative.parent==pathlib.Path('.') and part=='worker' else ({'TomasAI.IFM.Application.Api.Server.Core.dll':core}|platform).get(path.name,path) if relative.parent==pathlib.Path('.') else path
        copy(selected,target/part/relative,'QualifiedHistoryCore' if selected==core else 'CandidateManagedRuntime')
for path in sorted((base/'runtimes').rglob('*')):
    if path.is_file() and not (target/'worker/runtimes'/path.relative_to(base/'runtimes')).exists():copy(path,target/'worker/runtimes'/path.relative_to(base/'runtimes'),'AcceptedPlatformDependency')
for part in ['worker','controller']:
    sni=base/'runtimes/win-x64/native/Microsoft.Data.SqlClient.SNI.dll'
    if not (target/part/sni.name).exists():copy(sni,target/part/sni.name,'AcceptedWindowsNativeSqlRuntime')
prior_native=root/'.artifacts/w13/packages/w03-worker-integration-v3/native'
for path in sorted(prior_native.rglob('*')):
    if path.is_file():copy(path,target/'native'/path.relative_to(prior_native),'PreservedQualifiedNativeRuntime')
for part,source in [('console-signal',root/'tools/backtesting/CaseResource.ConsoleSignal/bin/Debug/net11.0')]:
    for path in source.iterdir():
        if path.is_file() and path.suffix!='.pdb':copy(path,target/part/path.name,'OwnedInfrastructureHelper')
configuration={}
for role,name in [('Application','appsettings.json'),('Development','appsettings.Development.json')]:
    copy(root/'TomasAI.IFM.Application.Api.Server'/name,target/'configuration'/name,'PinnedNormalConfiguration');configuration[role]=pin(target/'configuration'/name)
new_history=pathlib.Path('E:/IFM/Backtesting/prepared-history/access-hooks-20261218-v1/qualification.json')
qualification=json.loads(new_history.read_text());assert qualification['Status']=='Passed' and qualification['ExactFeatureEntriesEqual']
copy(new_history,target/'history/qualification.json','NewNormalHistoryQualification')
roster=root/'.artifacts/w04/evidence/normal-compiled-owned-nats-roster-v4.json'
copy(roster,target/'contracts/normal-compiled-owned-nats-roster.json','PinnedCompiledNormalNatsRoster')
sources=[]
for project in [p for p in root.iterdir() if p.is_dir() and p.name.startswith(('TomasAI.IFM.Application.Backtesting.Case','TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay','TomasAI.IFM.Application.Backtesting.RunHostV2','TomasAI.IFM.Application.Backtesting.EpochOverlay','TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2'))]+[root/'tools/backtesting/CaseControl.Host']:
    for p in sorted(project.rglob('*')):
        if p.is_file() and not {'bin','obj'}.intersection(p.relative_to(project).parts) and p.suffix in {'.cs','.csproj','.props'}:sources.append(pin(p))
with (target/'source-to-artifact-inputs.json').open('x') as out:json.dump(dict(Version=1,Sources=sources,CoreFrozenForHistory=pin(core)),out,indent=2)
manifest=dict(Version=2,ProtocolVersion='CaseWorkerEpochFence.v2',ExecutionMode='NormalApplication',Status='W04AccessIntegrationCandidate',
    BootstrapPackageReady=False,FinalCandidateFrozen=False,ReferenceQualified=False,
    CreatedAtUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),Files=files,ConfigurationFiles=configuration,
    WorkerAssembly=pin(target/'worker/TomasAI.IFM.Application.Backtesting.RunHostV2.dll'),WorkerAssemblySha256=sha(target/'worker/TomasAI.IFM.Application.Backtesting.RunHostV2.dll'),
    ControllerAssembly=pin(target/'controller/CaseControl.Host.dll'),DotnetExecutable=pin(pathlib.Path(shutil.which('dotnet'))),
    SourceToArtifactInputs=pin(target/'source-to-artifact-inputs.json'),NewHistory=qualification,
    RuntimeNatsRoster=pin(target/'contracts/normal-compiled-owned-nats-roster.json'),
    ApprovedInfrastructureOverrides=[dict(Assembly=name,Source=pin(path),Candidate=pin(target/'worker'/name)) for name,path in overrides.items()],
    NormalApplicationStarted=False,MarketReplayStarted=False,FullLifecycleExecuted=False,Dr1Modified=False,
    RequiredNextGates=['New reference and case source qualification','Reviewed W04 access evidence binding','W05 ordering/clock qualification','W10a early supervision','W13a BootstrapPackageReady before W06'])
with (target/'runtime-package-manifest.json').open('x') as out:json.dump(manifest,out,indent=2)
print(json.dumps(dict(Package=str(target),Manifest=pin(target/'runtime-package-manifest.json'),Files=len(files),SourceFiles=len(sources),BootstrapPackageReady=False)))
