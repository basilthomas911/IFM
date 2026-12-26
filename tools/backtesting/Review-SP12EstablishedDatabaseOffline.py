import pathlib,json,hashlib,sys,subprocess,re
root=pathlib.Path(sys.argv[1]).resolve();output=pathlib.Path(sys.argv[2]).resolve();assert not output.exists();pins=[];checks=[]
def read(p):p=pathlib.Path(p).resolve();b=pathlib.Path("\\\\?\\"+str(p)).read_bytes();pins.append({"Path":str(p),"Bytes":len(b),"Sha256":hashlib.sha256(b).hexdigest()});return b
def node(p):return json.loads(read(p))
def require(v,name):
 if not v:raise AssertionError(name)
 checks.append(name)
e=node(root/"established-database-evidence.json");w=node(root/"root-invocation.json");a=node(w["AdmissionPath"])
require(pins[-1]["Sha256"]==w["AdmissionSha256"] and a["Admitted"],"ExactReviewedAdmission")
for pin in a["Pins"]:
 b=read(pin["Path"]);require(len(b)==pin["Length"]and hashlib.sha256(b).hexdigest()==pin["Sha256"],"ConsumedPin")
require(pathlib.Path(w["ComponentRoot"]).resolve()==root,"ExactOwnedRoot")
require(e["Status"]=="Passed"and e["ProbeJoined"]and not e["FinancialLifecycleExecuted"]and not e["BrokerOrFinancialOwnerStarted"]and not e["StrategyEvaluated"]and not e["OriginalClusterStarted"],"ActualScopeAndJoin")
require(w["ControllerExitCode"]==0 and w["ControllerJoined"]and w["ConsoleJoined"]and w["PrimaryFailure"]is None and not w["CleanupFailures"]and not w["UncertainResourcesRetained"],"OriginalControllerAndConsoleJoined")
ret=e["Retirement"];run=ret["RunId"];gen=ret["Generation"];require(ret["Step"]=="retired"and ret["Facts"]["databaseRemoved"]and ret["Facts"]["principalRemoved"],"ActualRetirement")
preserved=root/"runtime/preserved"/run.replace("-","");m=node(preserved/"preservation-manifest.json");require(pins[-1]["Sha256"]==ret["Facts"]["preservationManifestSha256"]and m["RunId"]==run and m["Generation"]==gen and m["WorkerJoined"]and m["AdmissionClosed"]and not m["NoBusinessAdmission"]and not m["PendingObligations"],"PreservedBusinessAdmissionAndSubject")
for x in m["Originals"]:
 b=read(x["Path"]);require(len(b)==x["Bytes"]and hashlib.sha256(b).hexdigest()==x["Sha256"],"OriginalPreservationPin")
c=node(preserved/"actual-database-component.json");r=node(preserved/"actual-canary-readback.json");f=node(preserved/"actual-effect-proof.json");s=c["OriginalSupervisor"]
require(c["RunId"]==run and c["Generation"]==gen and len(c["Checks"])==31 and c["ActualSqlDelegateEntries"]==9 and c["FinalCanaryValue"]==2,"Actual31MechanicsChecks")
require(s["Failure"]is None and s["UnjoinedEffects"]==0 and s["CompletedFaultedEffects"]==0 and not s["UntrackedPhysicalEffects"]and s["OwnedExpectedWaits"]==0,"OriginalSupervisorClean")
require(c["ProtocolMode"]=="ProtocolQualificationOnly"and not c["NormalApplicationStarted"]and not c["FinancialReadiness"]and c["DatabaseIdentity"]["ConnectionLimit"]==4 and not c["DatabaseIdentity"]["Superuser"],"RealKernelLimitedScopeAndRuntimeCap")
o=r["ActualReadonlyAdministratorObservation"];require(r["RunId"]==run and r["ActualTables"]==["public.ifm_established_db_canary"]and not r["FinancialTables"]and r["ActualFinalCanaryValue"]==2 and r["FinancialStateBeforeSha256"]==r["FinancialStateAfterSha256"],"ActualOnlyCanaryAndUnchangedFinancialDimension")
require(o["TransactionReadOnly"]and o["Isolation"]=="repeatable read"and not o["Pooling"]and o["RuntimeConnectionLimit"]==4 and o["RuntimePrincipal"]==c["DatabaseIdentity"]["Principal"]and o["ObserverPrincipal"]!=o["RuntimePrincipal"],"SeparateOwnedReadonlyObserver")
require(f["RunId"]==run and f["Generation"]==gen and not f["ExecutableFinancialCredentialsBound"]and not f["FinancialAdapterBound"]and f["FinancialEffectAttempts"]==0 and f["FinancialMutationsObserved"]==0 and f["FinancialStateBeforeSha256"]==r["FinancialStateBeforeSha256"]==f["FinancialStateAfterSha256"],"ActualNonfinancialProof")
backend=next((root/"claims/owned-backends").iterdir());dump=node(backend/"complete-postgres-original.manifest.json");b=read(dump["Path"]);require(len(b)==dump["Bytes"]and hashlib.sha256(b).hexdigest()==dump["Sha256"]and b[:5]==b"PGDMP"and dump["WholeDatabase"]and dump["ReadOnlySource"]and dump["SourceDatabase"]==o["Database"]and dump["SourceSystemIdentifier"]==o["SystemIdentifier"],"OriginalWholeDatabaseArchive")
decoded=node(backend/"complete-restore-output-decoded.observed.json");require(decoded["Facts"]["completeDecodeAndHelperJoined"]and decoded["Facts"]["decodedBytes"]>0,"OriginalCompleteDecodeJoined")
restore=next(x for x in a["Pins"]if pathlib.Path(x["Path"]).name=="pg_restore.exe");require(len(b)<1048576,"TinyCanaryArchiveBound")
command=subprocess.run([restore["Path"],"--data-only","--schema","public","--table","ifm_established_db_canary","--file","-",dump["Path"]],capture_output=True,timeout=30);require(command.returncode==0 and len(command.stdout)<262144 and re.search(rb"COPY public\.ifm_established_db_canary \(value\) FROM stdin;\r?\n2\r?\n\\\.",command.stdout),"IndependentOfflineArchiveCanaryTwo")
stop=node(next(root.glob("postgres-stop-*.json")));require(stop["PostmasterPidAbsent"]and stop["SelectedPortAbsent"]and stop["Stop"]["ExitCode"]==0,"OwnedPostgresStopped")
out={"Schema":"SP12.EstablishedPostgresOfflineReview.v1","Accepted":True,"RunId":run,"Generation":gen,"Checks":len(checks),"ActualMechanicsChecks":31,"ActualSqlDelegateEntries":9,"SqlStatementCount":"NotInstrumented","Pins":pins,"IndependentCanaryDecodeSha256":hashlib.sha256(command.stdout).hexdigest(),"FinancialReadinessGranted":False,"NormalContainerInstallationQualified":False,"Scope":"Actual nonfinancial original-work PostgreSQL/kernel ownership and retirement only; no normal broker/native/NATS lifecycle qualification"};output.write_text(json.dumps(out,indent=2)+"\n");print(json.dumps({k:v for k,v in out.items()if k!="Pins"}))
