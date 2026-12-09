"""Controlled transport-boundary tests; no Docker, database or replay executes."""
import copy
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
import uuid

SPEC=importlib.util.spec_from_file_location("technical_zero_orders",Path(__file__).resolve().parents[1]/"Read-BacktestingTechnicalZeroOrders.py")
M=importlib.util.module_from_spec(SPEC);SPEC.loader.exec_module(M)


class TechnicalZeroOrdersTests(unittest.TestCase):
    def setUp(self):
        temp=tempfile.TemporaryDirectory();self.addCleanup(temp.cleanup);self.root=Path(temp.name).resolve()
        old=M.resources.WORK_ROOT;M.resources.WORK_ROOT=self.root;self.addCleanup(setattr,M.resources,"WORK_ROOT",old)
        self.run=str(uuid.uuid4());self.instance=uuid.uuid4().hex;self.operation=str(uuid.uuid4());self.request="a"*64
        target=M.resources.targets(self.instance,self.run,1);self.target=target;self.mutable=Path(target["MutableDirectory"])
        self.manifest={"Version":1,"Targets":{"Identity":{"RunId":self.run,"Generation":1},"InfrastructureInstance":self.instance,
            **{k:target[k] for k in ("PostgresDatabase","ScyllaKeyspace","RuntimePrincipal","NatsAccount","MutableDirectory")}},
            "Containers":{k:"b"*64 for k in M.resources.infra_module.NAMES},"PreviousRun":None}
        manifest=self.write("control/manifests/"+uuid.UUID(self.run).hex+".json",self.manifest);self.digest=hashlib.sha256(manifest.read_bytes()).hexdigest()
        credential=self.write("infrastructure/secrets/credentials.json",{"instance":self.instance})
        self.password="unit-test-not-a-real-secret"
        metadata=self.write("infrastructure/secrets/runtime/"+target["Key"]+".json",{"Owner":json.dumps({"Instance":self.instance,"RunId":self.run,"Generation":1,"TargetSha256":self.digest}),"Secrets":{"pg":self.password}})
        self.config={"StateRoot":str(self.root),"CredentialsPath":str(credential)}
        self.inv={"Run":{"Id":{"Value":self.run},"Generation":1,"OperationId":self.operation,"RequestSha256":self.request,"TargetRegistrySha256":self.digest},
            "TargetManifestPath":str(manifest),"GenerationMetadataPath":str(metadata),"MutableDirectory":str(self.mutable)}
        shutdown={k:True for k in ("Complete","SourceAdmissionClosed","ActorsJoined","SupervisorStopped","ApplicationStopped","NativeJoined","ResourcesReleased")};shutdown["OutstandingCausalWork"]=0
        self.write(self.mutable/"worker-execution.json",{"Status":"Passed","Shutdown":shutdown})
        evidence=self.write(self.mutable/"completion-evidence.json",{"Technical":True})
        self.write(self.mutable/"resolved-financial-input.json",{"Baseline":{"Portfolio":{"PortfolioId":101},"Fund":{"FundId":701},"Ledger":{"Book":{"ExecutionAccountReference":"technical-account"}}}})
        self.ledger={"Orders":[],"Positions":[],"Observations":[],"Journal":[],"AccountAlias":"technical-account","IsolationScope":f"backtesting/{uuid.UUID(self.run).hex}/1"}
        self.write(self.mutable/"emulator-ledger.json",self.ledger)
        self.output={"run":{"runId":{"value":self.run},"operationId":self.operation,"generation":1,"requestSha256":self.request,"targetRegistrySha256":self.digest,"stage":"Completed","isTerminal":True},
            "worker":None,"failure":None,"completion":{"runId":self.run,"generation":1,"operationId":M.replay_operation_id(self.run,1,self.digest),"requestSha256":self.request,"targetRegistrySha256":self.digest,
                "outcome":"Completed","admissionStopped":True,"causalWorkDrained":True,"financialReconciled":True,"evidencePath":str(evidence),"evidenceSha256":hashlib.sha256(evidence.read_bytes()).hexdigest()}}
        self.counts={k:0 for k in ("TradeOrders","OrderExecutions","ExecutionFills","EstablishedTrades","Positions","PortfolioOrders","AcceptedOrders","ScopedTradeOrders","ScopedPortfolioOrders")}
        self.calls=[];self.error=False

    def write(self,path,value):
        path=Path(path);path=path if path.is_absolute()else self.root/path;path.parent.mkdir(parents=True,exist_ok=True);path.write_text(json.dumps(value));return path

    def command(self,args,**kwargs):
        self.calls.append((args,kwargs))
        if args[1]=="inspect":return subprocess.CompletedProcess(args,0,json.dumps([{"Id":"b"*64,"State":{"Running":True},"Config":{"Labels":{M.resources.infra_module.OWNER:self.instance}}}]),"")
        return subprocess.CompletedProcess(args,1 if self.error else 0,json.dumps(self.counts),"sensitive transport text must not escape")

    def audit(self):return M.audit(self.config,self.inv,self.output,run_command=self.command)

    def test_actual_zero_counts_with_read_only_transaction_and_password_never_in_argv_or_output(self):
        result=self.audit();self.assertEqual(result["Counts"],self.counts);self.assertTrue(result["ReadOnly"])
        args,options=self.calls[1];self.assertNotIn(self.password,str(args));self.assertEqual(options["env"]["PGPASSWORD"],self.password)
        self.assertIn("REPEATABLE READ READ ONLY",options["input"]);self.assertIn("statement_timeout='1500'",options["input"])
        self.assertNotIn(self.password,json.dumps(result));self.assertIn("EmulatorFileBytesSha256",result)

    def test_foreign_stale_nonterminal_unjoined_unreconciled_output_refused_before_commands(self):
        original=copy.deepcopy(self.output)
        for mutate in (lambda x:x["run"].update(generation=2),lambda x:x["run"].update(requestSha256="c"*64),
            lambda x:x["run"].update(stage="Failed"),lambda x:x.update(worker={"runId":self.run}),lambda x:x["completion"].update(financialReconciled=False),
            lambda x:x["completion"].update(runId=str(uuid.uuid4())),lambda x:x["completion"].update(evidenceSha256="f"*64)):
            self.output=copy.deepcopy(original);mutate(self.output)
            with self.assertRaises(ValueError):self.audit()
        self.assertEqual([],self.calls)

    def test_owner_and_target_tampering_refused(self):
        path=Path(self.inv["GenerationMetadataPath"]);value=json.loads(path.read_text());value["Owner"]=json.dumps({"Instance":self.instance,"RunId":str(uuid.uuid4()),"Generation":1,"TargetSha256":self.digest});self.write(path,value)
        with self.assertRaises(ValueError):self.audit()
        self.assertEqual([],self.calls)

    def test_nonzero_each_database_category_refused(self):
        for name in self.counts:
            self.counts={k:int(k==name) for k in self.counts}
            with self.assertRaises(ValueError):self.audit()

    def test_nonzero_emulator_and_pending_work_refused_before_database(self):
        for name in ("Orders","Positions","Observations","PendingReplayOperations"):
            value=copy.deepcopy(self.ledger);value[name]=[{}];self.write(self.mutable/"emulator-ledger.json",value)
            with self.assertRaises(ValueError):self.audit()
        self.assertEqual([],self.calls)

    def test_query_failure_never_becomes_zero_counts_or_leaks_transport_details(self):
        self.error=True
        with self.assertRaisesRegex(ValueError,"Restricted read-only") as error:self.audit()
        self.assertNotIn("sensitive",str(error.exception));self.assertNotIn(self.password,str(error.exception))

    def test_actual_worker_join_is_required(self):
        self.write(self.mutable/"worker-execution.json",{"Status":"Passed","Shutdown":{"Complete":True,"OutstandingCausalWork":1}})
        with self.assertRaises(ValueError):self.audit()
        self.assertEqual([],self.calls)

    def test_real_product_replaying_effect_vector_is_distinct_from_start_operation(self):
        # Actual f3ed public controller/worker completion, independently derived
        # by BacktestingRunEffect.Create in the owning C# control product.
        expected="959667bc-7b0d-7190-db71-4b1429e3fc8b"
        self.assertEqual(expected,M.replay_operation_id("f3ed8ad1-f2cb-7f5b-31b3-b5313a80c265",1,
            "fd7a59deff25864241013e77dcbd46fc28761f3820c3b56074c3e534d6cd3bbe"))
        self.assertNotEqual("422c9827-1d0f-4b8c-a55f-a29cbcb3a78d",expected)

    def test_wrong_role_foreign_completion_and_changed_start_operation_fail_before_commands(self):
        original=copy.deepcopy(self.output)
        for mutate in (lambda x:x["completion"].update(operationId=self.operation),
            lambda x:x["completion"].update(operationId=str(uuid.uuid4())),
            lambda x:x["run"].update(operationId=str(uuid.uuid4()))):
            self.output=copy.deepcopy(original);mutate(self.output)
            with self.assertRaises(ValueError):self.audit()
        self.assertEqual([],self.calls)

    def test_replay_effect_scope_rejects_noncanonical_or_invalid_identity(self):
        for run,generation,target in ((str(uuid.UUID(int=0)),1,self.digest),(self.run,True,self.digest),
            (self.run,0,self.digest),(self.run,1,"F"*64),(self.run,1,"a"*63)):
            with self.assertRaises(ValueError):M.replay_operation_id(run,generation,target)


if __name__=="__main__":unittest.main()
