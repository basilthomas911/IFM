from pathlib import Path
import sys,json,hashlib,shutil
repo=Path.cwd();build=Path(sys.argv[1]).resolve();dest=Path(sys.argv[2]).resolve()
if dest.exists():raise ValueError("Fresh recipe directory required")
dest.mkdir(parents=True);controller=dest/"controller";shutil.copytree(build,controller)
def read(p):return Path("\\\\?\\"+str(Path(p).resolve())).read_bytes()
def pin(p):p=Path(p).resolve();b=read(p);return {"Path":str(p),"Length":len(b),"Sha256":hashlib.sha256(b).hexdigest()}
def save(p,x):p.write_text(json.dumps(x,indent=2)+"\n")
source=repo/".artifacts/sp16/native-source-journal-component-v3/sealed-20261220T064605801072Z/qualification.json"
normal=repo/".artifacts/sp11b/normal-shared-reference-v1/20261220T060830980100Z/normal-owner-admission-DRAFT.json"
na=json.loads(read(normal));normal_profile=Path(na["ComponentProfile"]["Path"])
native=repo/".artifacts/sp16/native-mapping-owned-recipe-v9/invocation.json";template=json.loads(read(native));request=template["Request"]
original_native=native
import datetime
initial=datetime.datetime.fromisoformat(request["InitialUtc"])
original_request=json.loads(json.dumps(request))
request["BusinessStartUtc"]=(initial+datetime.timedelta(minutes=5)).isoformat()
request["EndExclusiveUtc"]=(initial+datetime.timedelta(minutes=20)).isoformat()
assert {k for k in request if request[k]!=original_request[k]}=={"BusinessStartUtc","EndExclusiveUtc"}
native=dest/"diagnostic20-native-invocation.json";save(native,template)
calibration=repo/".artifacts/sp12/morning-bull-native-calibration-v1/calibration.json"
wrapper=repo/"tools/backtesting/Invoke-SP16NativeJournalPrivate.ps1";pg=repo/".artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin"
files={}
def add(p):x=pin(p);old=files.get(x["Path"]);assert old is None or old==x;files[x["Path"]]=x;return x
for p in controller.rglob("*"):
 if p.is_file():add(p)
for folder in [Path("C:/Program Files/dotnet/shared/Microsoft.NETCore.App/11.0.1"),Path("C:/Program Files/dotnet/shared/Microsoft.AspNetCore.App/11.0.1")]:
 for p in folder.iterdir():
  if p.is_file():add(p)
for p in [native,original_native,source,calibration,normal_profile,template["PhysicalProfile"]["Path"],request["Executable"]["Path"],request["Archive"]["Path"],request["OriginalDefinitions"]["Path"],request["PreparedDefinitions"]["PreparedPath"],wrapper,repo/"tools/backtesting/Invoke-W04PrivatePostgres.ps1",repo/"tools/backtesting/BoundedRootConsoleCapture.cs"]:add(p)
def nested(x):
 if isinstance(x,dict):
  if all(k in x for k in ["Path","Bytes","Sha256"]):add(x["Path"])
  for v in x.values():nested(v)
 elif isinstance(x,list):
  for v in x:nested(v)
nested(json.loads(read(normal_profile)))
infra=na["Infrastructure"]
for p in [infra["Nats"]["Path"],infra["ConsoleSignal"]["Path"],*[x["Path"]for x in infra["ConsoleDependencies"]],pg/"postgres.exe",pg/"pg_ctl.exe",pg/"pg_dump.exe",pg/"pg_restore.exe"]:add(p)
component_inputs=[source,repo/".artifacts/sp16/source-projector-access-v1/sealed-20261220T070038031362Z/qualification.json",repo/".artifacts/sp16/controller-source-observer-v1/sealed-20261220T071222228773Z/qualification.json",repo/".artifacts/sp16/original-command-retention-v1/sealed-20261220T072952362614Z/qualification.json",repo/".artifacts/sp16/first-actual-source-delta-v1/sealed-20261220T074305255241Z/qualification.json",repo/".artifacts/sp16/source-bootstrap-order-delta-v1/sealed-20261220T075208105914Z/qualification.json"]
expected_components=["ec2aa9f23defb95b4fb34fa6715b338836b7021d1aa3015d4678eb0db45a87e1","17256a901a1b757146ee62023f900ab6041d16d21c881f806b778885ff6bf27c","eb6d89efafdcf785795921df5cd7ccebb082d7f3bafdca9451a5c54af8ff2f18","38ac630e97bd57f09e25cc46a314b5f18cc44f75aabb9f1cce53c432b64e02ae","1fd312b6bc6f65fe42f1390c7d88928c6c29703db09dc1c3740f296317f679f4","6aca7884ff44396d9bf0f38b2fcc0641d63038fc55104ef3b18e2672d01bdca4"]
component_inputs.append(repo/".artifacts/sp16/source-accepted-trade-delta-v1/sealed-20261220T075950141491Z/qualification.json")
expected_components.append("ddb81c218ce3cbf63f665cb1d8ddacf7e91918b61a245f7f93ee6eeba3b812ab")
component_inputs.append(repo/".artifacts/sp16/source-one-runtime-pool-v1/sealed-20261220T081232603559Z/qualification.json")
expected_components.append("ab8b74c66952d99d4c5b261ec7ea757afc22b259805e7527ca944f86a189deaf")
component_inputs.append(repo/".artifacts/sp16/source-driver-orchestration-v1/sealed-20261220T082301731575Z/qualification.json")
expected_components.append("a6231498552b8f1639bb6e08a287bea2eaca453bcaa619df3ecf9bf292bd5516")
component_inputs.append(repo/".artifacts/sp16/source20-diagnostic-v1/sealed-20261220T083830837685Z/qualification.json")
expected_components.append("b10c63c3299c33e360e14a77e332ccb57d0e1d5ccd8a705c6f71794a0bd4f204")
component_inputs.append(repo/".artifacts/sp16/normal-ingress-meters-v1/sealed-20261220T084749034479Z/qualification.json")
expected_components.append("7b57d24288ace1d15aa4f79e3da622a546b952be32b18df34160919d4721484a")
component_inputs.append(repo/".artifacts/sp16/control-fence-head-reuse-v1/sealed-20261220T091339820732Z/qualification.json")
expected_components.append("a4562d4be4dacacc2b41214c49dad0d51b3176bf8d7aa2d17739c9d6c8e73696")
component_inputs.append(repo/".artifacts/sp16/control-owner-path-proof-v1/sealed-20261220T094015292499Z/qualification.json")
expected_components.append("e4b77c7d8b2aead3405307be1e2a623784137aac46dfeb4c2806675622057bb5")
for p,expected in zip(component_inputs,expected_components):
 assert pin(p)["Sha256"]==expected;add(p)
composite=dest/"source-composition-qualification.json"
save(composite,{"Schema":"SP16.NativeSourceControllerComposition.v1","ComponentOnly":True,"ActualSourceInvocationQualified":False,"Diagnostic20Only":True,"Full1710JournalQualified":False,"Components":[pin(p)for p in component_inputs],"SelectedModules":[pin(p)for p in controller.glob("*.dll")],"OriginalV3Unchanged":True,"ProducerOverride":"7035d975f95029c3f5eb85ada985a6c0272aa179c804ed3fc02b3026f711a7c7","ControllerOnlyDeltas":["Exact source projector NATS access","Opaque owned administrative readonly observer"],"FinancialExecutionPermitted":False,"StrategyReplayPermitted":False})
source=composite;add(source)
a={"Schema":"IFM.SP16.NativeJournalRootAdmission.v1","Admitted":False,"ProbeAssembly":pin(controller/"SnapshotNativeJournalOwner.dll"),"SourceQualification":pin(source),"Pins":list(files.values()),"MaximumPrivateBytes":4294967296,"MaximumProbeMilliseconds":240000,"MaximumControllerMilliseconds":300000,"MaximumInfrastructureMilliseconds":420000,"NativeInvocation":pin(native),"Calibration":pin(calibration),"NormalComponentProfile":pin(normal_profile),"NatsExecutable":pin(infra["Nats"]["Path"]),"ConsoleSignal":pin(infra["ConsoleSignal"]["Path"]),"ConsoleDependencies":[pin(x["Path"])for x in infra["ConsoleDependencies"]],"ControllerExecutable":pin(controller/"SnapshotNativeJournalController.exe"),"Wrapper":pin(wrapper),"PrivatePostgresHelper":pin(repo/"tools/backtesting/Invoke-W04PrivatePostgres.ps1"),"PostgresExecutable":pin(pg/"postgres.exe"),"PostgresControlExecutable":pin(pg/"pg_ctl.exe"),"ConsoleHelper":pin(repo/"tools/backtesting/BoundedRootConsoleCapture.cs"),"MaximumConsoleBytes":1048576,"ConsoleJoinMilliseconds":10000,"CleanupReserveMilliseconds":60000,"Diagnostic20Only":True,"Full1710JournalQualified":False,"Diagnostic20DataOverrides":["BusinessStartUtc=InitialUtc+5minutes","EndExclusiveUtc=InitialUtc+20minutes"],"FinancialProfileEnabled":False,"DevelopmentStarted":False,"StrategyEvaluationAllowed":False,"NativeHistoryInitialization":"EmptyNativeHistoryForSourceJournal.v1","HistoryIndicatorReadinessGranted":False,"FullFeedIntegrationQualified":False,"PendingOriginalReserveBytes":301989888,"PendingOriginalReserveRationale":"Two 128MiB bounded source SQL/archive representations plus32MiB metadata reserve; actual original-retention watchdog remains512MiB, reserve clears only after actual decode receipt. No profile growth.","DynamicSubstitutions":["Fresh W04 run/generation/controller epoch/request identity/mutable directory","Clock-derived actual native epoch and fresh source journal epoch","Run-owned source request/admission; fixed input files and source economics unchanged"],"CalibrationClassification":"SyntheticControlled ATR held from original declared inputs; not historical indicator publication"}
if len(a["Pins"])>4096 or sum(x["Length"]for x in a["Pins"])>1073741824:raise ValueError("Finite pin roster/bytes exceeded")
save(dest/"root-admission-DRAFT.json",a)
sources=[]
for folder in ["SnapshotNativeJournalController","SnapshotNativeJournalController.GuardTests"]:
 for p in (repo/"tools/backtesting"/folder).glob("*"):
  if p.is_file()and p.suffix in [".cs",".csproj"]:
   out=dest/"source"/folder/p.name;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(read(p));sources.append(pin(out))
for name in ["Invoke-SP16NativeJournalPrivate.ps1","Test-SP16NativeJournalWrapperCleanup.ps1","Materialize-SP16Source20DiagnosticRecipe.py"]:
 p=repo/"tools/backtesting"/name;out=dest/"source"/name;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(read(p));sources.append(pin(out))
q={"Schema":"IFM.SP16.NativeJournalOwnedController.Component.v1","RootAdmitted":False,"ActualSourceInvocationQualified":False,"Diagnostic20Only":True,"Full1710JournalQualified":False,"FinancialReadinessGranted":False,"SourceQualification":pin(source),"Admission":pin(dest/"root-admission-DRAFT.json"),"Sources":sources,"ControllerPins":[pin(p)for p in controller.rglob("*")if p.is_file()],"PendingOriginalReserveBytes":301989888,"OriginalPhysicalSourceProfileUnchanged":True,"Scope":"One owned source-only native/normal producer/actor/PG journal/ACK qualification; no strategy or financial lifecycle"};save(dest/"qualification-DRAFT.json",q)
print(json.dumps({"Recipe":str(dest),"Admission":pin(dest/"root-admission-DRAFT.json"),"Pins":len(a["Pins"]),"TotalPinnedBytes":sum(x["Length"]for x in a["Pins"])}))
