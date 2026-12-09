"""Bounded read-only evidence for an already completed technical replay.
No lifecycle, actor, source acquisition or business mutation capabilities.
"""
from __future__ import annotations
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import uuid

_SPEC=importlib.util.spec_from_file_location("technical_readonly_resources",Path(__file__).with_name("Manage-BacktestingRunResources.py"))
resources=importlib.util.module_from_spec(_SPEC)
_SPEC.loader.exec_module(resources)


def _read(path: Path, maximum=8*1024*1024):
    with path.open("rb") as stream:
        raw=stream.read(maximum+1)
    if len(raw)>maximum: raise ValueError("Technical evidence exceeded its explicit read bound")
    return raw,json.loads(raw)


def _id(value):
    if isinstance(value,dict): value=value.get("value")
    result=str(uuid.UUID(value))
    if uuid.UUID(result).int==0: raise ValueError("Empty run identity")
    return result


def _inside(value,root):
    path=Path(value).resolve()
    if not path.is_relative_to(root.resolve()): raise ValueError("Evidence path escaped its owning directory")
    return path


def replay_operation_id(run_id, generation, target_sha256):
    """Exact BacktestingRunEffect.Create(run, 'Replaying') identity.
    The Start operation is a separate command; completion owns this phase effect.
    .NET Guid(ReadOnlySpan<byte>) uses the mixed-endian GUID byte layout.
    """
    run_id=_id(run_id)
    if type(generation)is not int or generation<1 or not isinstance(target_sha256,str) or len(target_sha256)!=64 or any(c not in "0123456789abcdef" for c in target_sha256):
        raise ValueError("Invalid replay effect identity scope")
    text=f"IFM.Backtesting.Effect.v1:{uuid.UUID(run_id).hex}:{generation}:{target_sha256}:Replaying"
    return str(uuid.UUID(bytes_le=hashlib.sha256(text.encode("utf-8")).digest()[:16]))


def audit(configuration:dict,invocation:dict,output:dict,*,run_command=subprocess.run)->dict:
    """Returns actual zero counts only after strict completed-run/target fences.
    run_command is replaceable solely for focused transport-boundary unit tests.
    """
    root=Path(configuration["StateRoot"]).resolve()
    if root!=resources.WORK_ROOT: raise ValueError("Not the dedicated Backtesting state root")
    credentials_path=_inside(configuration["CredentialsPath"],root/"infrastructure"/"secrets")
    _,credentials=_read(credentials_path,65536)
    run=invocation["Run"];run_id=_id(run["Id"]["Value"]);generation=run["Generation"]
    request=run["RequestSha256"];operation=_id(run["OperationId"])
    if type(generation)is not int or generation<1 or len(request)!=64: raise ValueError("Invalid run scope")
    path=_inside(invocation["TargetManifestPath"],root/"control"/"manifests")
    if path!=root/"control"/"manifests"/(uuid.UUID(run_id).hex+".json"): raise ValueError("Foreign manifest path")
    manifest_raw,manifest=_read(path,65536);target=resources.validate_manifest(manifest,credentials["instance"])
    digest=hashlib.sha256(manifest_raw).hexdigest()
    if (target["RunId"],target["Generation"],digest)!=(run_id,generation,run["TargetRegistrySha256"]): raise ValueError("Manifest run/generation/hash differs")
    mutable=Path(target["MutableDirectory"]).resolve()
    if Path(invocation["MutableDirectory"]).resolve()!=mutable: raise ValueError("Mutable generation differs")
    metadata_path=_inside(invocation["GenerationMetadataPath"],root/"infrastructure"/"secrets"/"runtime")
    if metadata_path.name!=target["Key"]+".json": raise ValueError("Foreign runtime metadata")
    _,metadata=_read(metadata_path,65536);owner=json.loads(metadata["Owner"])
    if owner!={"Instance":credentials["instance"],"RunId":run_id,"Generation":generation,"TargetSha256":digest}: raise ValueError("Credential owner differs")
    current=output["run"];completion=output["completion"]
    if _id(current["runId"])!=run_id or _id(current["operationId"])!=operation or current["generation"]!=generation or current["requestSha256"]!=request or current["targetRegistrySha256"]!=digest:
        raise ValueError("Output run fence differs")
    if "worker"not in output or current["stage"]!="Completed" or current["isTerminal"]is not True or output.get("worker")is not None or output.get("failure")is not None:
        raise ValueError("Technical audit requires actual joined Completed output")
    replay_operation=replay_operation_id(run_id,generation,digest)
    if completion is None or _id(completion["runId"])!=run_id or completion["generation"]!=generation or _id(completion["operationId"])!=replay_operation or completion["requestSha256"]!=request or completion["targetRegistrySha256"]!=digest:
        raise ValueError("Completion identity differs")
    if completion["outcome"]!="Completed" or any(completion.get(k)is not True for k in ("admissionStopped","causalWorkDrained","financialReconciled")):
        raise ValueError("Completion does not prove causal/financial drain")
    _,worker=_read(mutable/"worker-execution.json")
    shutdown=worker.get("Shutdown",{})
    if worker.get("Status")!="Passed" or shutdown.get("PendingBusinessFailure")is not None or shutdown.get("OutstandingCausalWork")!=0 or any(shutdown.get(k)is not True for k in ("Complete","SourceAdmissionClosed","ActorsJoined","SupervisorStopped","ApplicationStopped","NativeJoined","ResourcesReleased")):
        raise ValueError("Actual worker is not completely joined")
    evidence_path=_inside(completion["evidencePath"],mutable)
    evidence_raw,_=_read(evidence_path)
    if hashlib.sha256(evidence_raw).hexdigest().lower()!=completion["evidenceSha256"].lower(): raise ValueError("Completion evidence bytes differ")
    _,financial=_read(mutable/"resolved-financial-input.json")
    portfolio=financial["Baseline"]["Portfolio"]["PortfolioId"];fund=financial["Baseline"]["Fund"]["FundId"]
    if any(type(x)is not int or x<=0 for x in (portfolio,fund)): raise ValueError("Invalid owning financial scope")
    ledger_raw,ledger=_read(mutable/"emulator-ledger.json",32*1024*1024)
    zero_arrays=("Orders","Positions","Observations")
    if any(not isinstance(ledger.get(k),list)or ledger[k] for k in zero_arrays): raise ValueError("Emulator contains orders, positions or observations")
    if ledger.get("PendingReplayOperations"): raise ValueError("Pending emulator operation")
    if ledger.get("AccountAlias")!=financial["Baseline"]["Ledger"]["Book"]["ExecutionAccountReference"] or ledger.get("IsolationScope")!=f"backtesting/{uuid.UUID(run_id).hex}/{generation}": raise ValueError("Emulator run/account differs")
    if any(x.get("Kind") not in ("Account",) for x in ledger.get("Journal",[])): raise ValueError("Emulator journal contains business order activity")
    environment=dict(os.environ);environment["PGPASSWORD"]=metadata["Secrets"]["pg"]
    # The password is inherited by docker's named environment forwarding. Its
    # value never appears in argv, SQL, stdout or an audit receipt.
    inspected=run_command(["docker","inspect","ifm-backtest-postgres"],capture_output=True,text=True,timeout=10,check=False)
    if inspected.returncode: raise ValueError("Dedicated PostgreSQL inspection failed")
    container=json.loads(inspected.stdout)[0]
    if container["Id"]!=manifest["Containers"]["ifm-backtest-postgres"] or not container["State"]["Running"] or container["Config"]["Labels"].get(resources.infra_module.OWNER)!=credentials["instance"]: raise ValueError("Dedicated PostgreSQL identity differs")
    tables={"TradeOrders":"trade.trade_order","OrderExecutions":"trade.order_execution","ExecutionFills":"trade.order_execution_fill",
        "EstablishedTrades":"trade.established_trade","Positions":"trade.strategy_position_current","PortfolioOrders":"portfolio.fund_order","AcceptedOrders":"portfolio.accepted_trade_order"}
    fields=[f"'{name}',(SELECT count(*) FROM {table})" for name,table in tables.items()]
    fields+=[f"'ScopedTradeOrders',(SELECT count(*) FROM trade.trade_order WHERE portfolioid={portfolio} AND fundid={fund})",
        f"'ScopedPortfolioOrders',(SELECT count(*) FROM portfolio.fund_order WHERE portfolio_id={portfolio} AND fund_id={fund})"]
    sql="BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY; SET LOCAL statement_timeout='1500'; SET LOCAL lock_timeout='1500'; SELECT json_build_object("+",".join(fields)+")::text; COMMIT;"
    command=["docker","exec","-i","-e","PGPASSWORD","ifm-backtest-postgres","psql","-X","-q","-v","ON_ERROR_STOP=1","-U",target["RuntimePrincipal"],"-d",target["PostgresDatabase"],"-At"]
    queried=run_command(command,input=sql,env=environment,capture_output=True,text=True,timeout=5,check=False)
    if queried.returncode: raise ValueError("Restricted read-only PostgreSQL zero-order audit failed")
    lines=[line for line in queried.stdout.splitlines() if line.startswith("{")]
    if len(lines)!=1: raise ValueError("Expected exactly one bounded owning snapshot")
    counts=json.loads(lines[0]);expected=set(tables)|{"ScopedTradeOrders","ScopedPortfolioOrders"}
    if set(counts)!=expected or any(type(x)is not int or x!=0 for x in counts.values()): raise ValueError("Actual database contains order/execution/fill/trade/position activity")
    return {"Version":1,"Verified":True,"Scope":"ActualCompletedTechnicalPrefix_ZeroOrders_NotStrategyPerformance","RunId":run_id,"Generation":generation,"RequestSha256":request,
        "StartOperationId":operation,"ReplayOperationId":replay_operation,
        "TargetRegistrySha256":digest,"PortfolioId":portfolio,"FundId":fund,"Counts":counts,
        "EmulatorOrderCount":0,"EmulatorPositionCount":0,"EmulatorObservationCount":0,"EmulatorFileBytesSha256":hashlib.sha256(ledger_raw).hexdigest(),
        "LedgerDigestKind":"SHA256 of original persisted file bytes; not EmulatorLedger.LedgerHash",
        "ActorQueries":False,"DatabaseWrites":False,"ReadOnly":True,"SnapshotIsolation":"RepeatableRead","StatementTimeoutMilliseconds":1500}
