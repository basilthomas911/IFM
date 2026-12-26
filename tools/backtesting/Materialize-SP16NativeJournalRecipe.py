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
calibration=repo/".artifacts/sp12/morning-bull-native-calibration-v1/calibration.json"
wrapper=repo/"tools/backtesting/Invoke-SP16NativeJournalPrivate.ps1";pg=repo/".artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin"
files={}
def add(p):x=pin(p);old=files.get(x["Path"]);assert old is None or old==x;files[x["Path"]]=x;return x
for p in controller.rglob("*"):
 if p.is_file():add(p)
for folder in [Path("C:/Program Files/dotnet/shared/Microsoft.NETCore.App/11.0.1"),Path("C:/Program Files/dotnet/shared/Microsoft.AspNetCore.App/11.0.1")]:
 for p in folder.iterdir():
  if p.is_file():add(p)
for p in [native,source,calibration,normal_profile,template["PhysicalProfile"]["Path"],request["Executable"]["Path"],request["Archive"]["Path"],request["OriginalDefinitions"]["Path"],request["PreparedDefinitions"]["PreparedPath"],wrapper,repo/"tools/backtesting/Invoke-W04PrivatePostgres.ps1",repo/"tools/backtesting/BoundedRootConsoleCapture.cs"]:add(p)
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
component_inputs.append(repo/".artifacts/sp16/normal-ingress-meters-v1/sealed-20261220T084749034479Z/qualification.json")
expected_components.append("7b57d24288ace1d15aa4f79e3da622a546b952be32b18df34160919d4721484a")
component_inputs.append(repo/".artifacts/sp16/control-fence-head-reuse-v1/sealed-20261220T091339820732Z/qualification.json")
expected_components.append("a4562d4be4dacacc2b41214c49dad0d51b3176bf8d7aa2d17739c9d6c8e73696")
component_inputs.append(repo/".artifacts/sp16/control-owner-path-proof-v1/sealed-20261220T094015292499Z/qualification.json")
expected_components.append("e4b77c7d8b2aead3405307be1e2a623784137aac46dfeb4c2806675622057bb5")
component_inputs.append(repo/".artifacts/sp16/full-source-admission-and-cleanup-v1/sealed-20261220T101243487128Z/qualification.json")
expected_components.append("4e9c5c5809a759351baf1f3f56c7d87535473ecd913235779877634ad9176bf0")
component_inputs.append(repo/".artifacts/sp16/immediate-drain-and-cancelled-wait-v2/sealed-20261220T104242702486Z/qualification.json")
expected_components.append("e633e7e25b0a9c0cdb1e81b1437a0cfe8f3bc9c278507967e685e6c00ec4e32b")
component_inputs.append(repo/".artifacts/sp16/source-observation-full-volume-v1/sealed-110030126309/qualification.json")
expected_components.append("5528e0f7d263794a6b91a5678b9756cf99f3a22bcce66c6c3efcfc2dd97aeb72")
for p,expected in zip(component_inputs,expected_components):
 assert pin(p)["Sha256"]==expected;add(p)
composite=dest/"source-composition-qualification.json"
save(composite,{"Schema":"SP16.NativeSourceControllerComposition.v1","ComponentOnly":True,"ActualSourceInvocationQualified":False,"Components":[pin(p)for p in component_inputs],"SelectedModules":[pin(p)for p in controller.glob("*.dll")],"OriginalV3Unchanged":True,"ProducerOverride":"7035d975f95029c3f5eb85ada985a6c0272aa179c804ed3fc02b3026f711a7c7","ControllerOnlyDeltas":["Exact source projector NATS access","Opaque owned administrative readonly observer"],"FinancialExecutionPermitted":False,"StrategyReplayPermitted":False})

# Full-source157 checks bind this exact compatible five-leaf graph, not the old V3 ABI.
required_modules={
 "TomasAI.IFM.Framework.Messaging.Nats.dll":"a15eaa680d5038549bfc8cb4b5c0f2721a7effb8a0f7a3baaa86d1062aa8ea1e",
 "SnapshotNativeJournalOwner.dll":"7fb257ffa8fe4c10bbe3c304d5987530a5c8f8213122da9720d6c5cc4effaf85",
 "SnapshotNativeFeedDriver.dll":"ca987c3be262dadd1d8c6182b2a77dcd07653723c9eabf32bb6349dc0a29d501",
 "SnapshotFinancialNativeJournal.dll":"6447c3bdc9b44595bcb42944ba21f4a9b8b49b95e7b89a688cb13df5892e234d",
 "SnapshotNativeJournalRoot.dll":"51e2949a0de7400e86e3cd5d137f9dccb462d7d6275775ac90a73c867b949a46",
 "SnapshotNativeJournalControllerObservation.dll":"8bdc78447309c37cbd4d74c461882db2a4cc109af293b2f650fd374465d00723",
 "SnapshotNativeJournalProducer.dll":"7035d975f95029c3f5eb85ada985a6c0272aa179c804ed3fc02b3026f711a7c7",
 "SnapshotNativeFeedOwner.dll":"27ff389bb48a5f13a81829bfd59a8118fbddbefc2415b6fdec1de3aa853f90eb",
 "TomasAI.IFM.Application.Backtesting.CaseAccess.dll":"8d0069763d55c206064abbd02efc0f9519d41bf3512b5a40de52eeb322f44dae"}
for name,expected in required_modules.items():
 assert pin(controller/name)["Sha256"]==expected,"Full source ABI closure mismatch: "+name

source=composite;add(source)
a={"Schema":"IFM.SP16.NativeJournalRootAdmission.v1","Admitted":False,"ProbeAssembly":pin(controller/"SnapshotNativeJournalOwner.dll"),"SourceQualification":pin(source),"Pins":list(files.values()),"MaximumPrivateBytes":4294967296,"MaximumProbeMilliseconds":240000,"MaximumControllerMilliseconds":300000,"MaximumInfrastructureMilliseconds":420000,"NativeInvocation":pin(native),"Calibration":pin(calibration),"NormalComponentProfile":pin(normal_profile),"NatsExecutable":pin(infra["Nats"]["Path"]),"ConsoleSignal":pin(infra["ConsoleSignal"]["Path"]),"ConsoleDependencies":[pin(x["Path"])for x in infra["ConsoleDependencies"]],"ControllerExecutable":pin(controller/"SnapshotNativeJournalController.exe"),"Wrapper":pin(wrapper),"PrivatePostgresHelper":pin(repo/"tools/backtesting/Invoke-W04PrivatePostgres.ps1"),"PostgresExecutable":pin(pg/"postgres.exe"),"PostgresControlExecutable":pin(pg/"pg_ctl.exe"),"ConsoleHelper":pin(repo/"tools/backtesting/BoundedRootConsoleCapture.cs"),"MaximumConsoleBytes":1048576,"ConsoleJoinMilliseconds":10000,"CleanupReserveMilliseconds":60000,"FinancialProfileEnabled":False,"DevelopmentStarted":False,"StrategyEvaluationAllowed":False,"NativeHistoryInitialization":"EmptyNativeHistoryForSourceJournal.v1","HistoryIndicatorReadinessGranted":False,"FullFeedIntegrationQualified":False,"PendingOriginalReserveBytes":301989888,"PendingOriginalReserveRationale":"Two 128MiB bounded source SQL/archive representations plus32MiB metadata reserve; actual original-retention watchdog remains512MiB, reserve clears only after actual decode receipt. No profile growth.","DynamicSubstitutions":["Fresh W04 run/generation/controller epoch/request identity/mutable directory","Clock-derived actual native epoch and fresh source journal epoch","Run-owned source request/admission; fixed input files and source economics unchanged"],"CalibrationClassification":"SyntheticControlled ATR held from original declared inputs; not historical indicator publication"}
if len(a["Pins"])>4096 or sum(x["Length"]for x in a["Pins"])>1073741824:raise ValueError("Finite pin roster/bytes exceeded")
save(dest/"root-admission-DRAFT.json",a)
sources=[]
for folder in ["SnapshotNativeJournalController","SnapshotNativeJournalController.GuardTests"]:
 for p in (repo/"tools/backtesting"/folder).glob("*"):
  if p.is_file()and p.suffix in [".cs",".csproj"]:
   out=dest/"source"/folder/p.name;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(read(p));sources.append(pin(out))
for name in ["Invoke-SP16NativeJournalPrivate.ps1","Test-SP16NativeJournalWrapperCleanup.ps1","Materialize-SP16NativeJournalRecipe.py"]:
 p=repo/"tools/backtesting"/name;out=dest/"source"/name;out.parent.mkdir(parents=True,exist_ok=True);out.write_bytes(read(p));sources.append(pin(out))
q={"Schema":"IFM.SP16.NativeJournalOwnedController.Component.v1","RootAdmitted":False,"ActualSourceInvocationQualified":False,"FinancialReadinessGranted":False,"SourceQualification":pin(source),"Admission":pin(dest/"root-admission-DRAFT.json"),"Sources":sources,"ControllerPins":[pin(p)for p in controller.rglob("*")if p.is_file()],"PendingOriginalReserveBytes":301989888,"OriginalPhysicalSourceProfileUnchanged":True,"Scope":"One owned source-only native/normal producer/actor/PG journal/ACK qualification; no strategy or financial lifecycle"};save(dest/"qualification-DRAFT.json",q)
print(json.dumps({"Recipe":str(dest),"Admission":pin(dest/"root-admission-DRAFT.json"),"Pins":len(a["Pins"]),"TotalPinnedBytes":sum(x["Length"]for x in a["Pins"])}))
