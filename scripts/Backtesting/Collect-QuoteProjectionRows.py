"""Read-only, bounded owned-Scylla quote-row evidence after synthetic completion.

No reset, provisioning, actor call, provider request or trading operation exists.
Run before the next reset retires the completed generation. Fixed SELECT-only CQL
uses an existing restricted reset-owner credentials FILE (no secret argv values).
Both complete reads must match the actual native expected application quote rows.
"""
import argparse
import hashlib
import importlib.util
import json
import os
import re
import subprocess
import threading
import tempfile
import uuid
from decimal import Decimal
from pathlib import Path

HERE=Path(__file__).resolve().parent
def module(name,file):
    spec=importlib.util.spec_from_file_location(name,HERE/file);value=importlib.util.module_from_spec(spec);spec.loader.exec_module(value);return value
common=module("quote_common","Compare-BacktestingChartRuns.py")
resources=module("quote_resources","Manage-BacktestingRunResources.py")
SCOPE="ActualPublicSyntheticControlledWorker_NotHistoricalReturns"
FIELDS=("source_sequence","source_event_timestamp_ns","source_receive_timestamp_ns","header_flags",
    "bid_price_raw","bid_price","bid_size","bid_count","ask_price_raw","ask_price","ask_size","ask_count")
NATIVE=("sourcesequence","eventtimestampnanoseconds","receivetimestampnanoseconds","headerflags",
    "bidpriceraw","bidprice","bidsize","bidcount","askpriceraw","askprice","asksize","askcount")


def canonical(row,native=False):
    keys=NATIVE if native else FIELDS
    common.require(set(row)==set(keys),"Unknown or missing raw quote field")
    result=[]
    for index,key in enumerate(keys):
        value=row[key]
        if index in (5,9):
            common.require(value is None or isinstance(value,(int,Decimal)) and not isinstance(value,bool),"Invalid raw quote decimal")
            result.append(None if value is None else format(Decimal(value).normalize(),"f"))
        else:
            common.require(type(value) is int,"Exact raw quote integers required")
            result.append(value)
    return result


def digest_rows(rows):
    digest=hashlib.sha256()
    for row in rows:digest.update(json.dumps(row,separators=(",",":"),ensure_ascii=True).encode()+b"\n")
    return digest.hexdigest()


def parse_cql_lines(lines):
    """Bounded streaming parser; cqlsh pads every cell to the widest JSON row.
    Presentation padding is not source data and must not inflate retained memory.
    """
    result=[]
    semantic_bytes=0;physical_bytes=0;declared=None
    for line in lines:
        physical_bytes+=len(line.encode())
        common.require(len(line.encode())<=1024*1024 and physical_bytes<=256*1024*1024,"Formatted CQL output exceeded bound")
        line=line.strip()
        semantic_bytes+=len(line.encode())
        common.require(semantic_bytes<=32*1024*1024,"Canonical CQL evidence exceeded bound")
        if re.fullmatch(r"\(\d+ rows?\)",line):
            common.require(declared is None,"Ambiguous CQL row counts")
            declared=int(line[1:].split()[0])
        if line.startswith("{"):
            try:value=json.loads(line,parse_float=Decimal)
            except json.JSONDecodeError:
                # cqlsh displays backslashes in its single TEXT [json] column
                # escaped once more. Only the fixed owner-marker SELECT has
                # nested JSON text; never reinterpret raw quote source fields.
                common.require(line.startswith('{"owner":'),"Malformed raw quote JSON")
                value=json.loads(line.replace("\\\\","\\"),parse_float=Decimal)
                common.require(set(value)=={"owner"} and isinstance(value["owner"],str),"Malformed owner marker presentation")
                nested=json.loads(value["owner"])
                common.require(isinstance(nested,dict),"Owner marker is not an object")
            result.append(value)
    common.require(declared is not None and declared==len(result),"Incomplete or inconsistent CQL result")
    common.require(len(result)<=20001,"CQL row count exceeded bound")
    return result


def parse_cql(text):
    return parse_cql_lines(text.splitlines())


def flatten(segments,contract,date,publisher,instrument):
    common.require(0<len(segments)<=20000,"Quote partition is empty or exceeds controlled bound")
    rows=[];previous=None
    for segment in segments:
        common.require(segment["asset_type_id"]==1 and segment["contract_id"]==contract and segment["value_date"]==date
            and segment["dataset"]=="GLBX.MDP3" and segment["publisher_id"]==publisher and segment["instrument_id"]==instrument,
            "Foreign stored quote segment")
        order=(segment["aggregation_time"],segment["sequence_id"])
        common.require(previous is None or previous<order,"Stored quote segment ordering is invalid")
        previous=order;batch=segment["quote_data"]
        common.require(type(segment["quote_count"]) is int and segment["quote_count"]==len(batch) and 1<=len(batch)<=512,
            "Stored quote count/lease is inconsistent")
        rows.extend(canonical(row) for row in batch)
    common.require(len(rows)<=200000,"Raw quote row bound exceeded")
    common.require(all(max(a[1],a[2])<=max(b[1],b[2]) for a,b in zip(rows,rows[1:])),"Raw source availability regressed")
    return rows


def save_actual_rows(path,rows,scope):
    expected={"RunId","Generation","RequestSha256","TargetRegistrySha256","SourceManifestSha256","Contract","ValueDate"}
    common.require(set(scope)==expected and type(scope.get("Generation")) is int and scope["Generation"]>0,
        "Exact actual row artifact identity required")
    common.require(isinstance(scope["RunId"],str) and uuid.UUID(scope["RunId"]).int>0
        and all(isinstance(scope[key],str) and re.fullmatch(r"[0-9a-f]{64}",scope[key]) for key in
            ("RequestSha256","TargetRegistrySha256","SourceManifestSha256"))
        and re.fullmatch(r"ES\d{8}",scope["Contract"]) and re.fullmatch(r"\d{4}-\d{2}-\d{2}",scope["ValueDate"]),
        "Foreign or missing actual raw row provenance")
    common.require(0<len(rows)<=200000 and all(len(row)==len(FIELDS) for row in rows),"Complete bounded canonical source rows required")
    value={"Version":1,"Scope":"ActualOwnedScyllaCanonicalRawQuoteRows_BeforeReset_NotWireBytes",
        **scope,"Fields":list(FIELDS),"Rows":rows,"RawQuoteRowCount":len(rows),"RawQuoteRowsSha256":digest_rows(rows),
        "NumericCanonicalization":"Exact integer source fields; decimal price fields normalized to strings; no source field omitted.",
        "DatabaseWrites":False,"ActorsCalled":False}
    raw=(json.dumps(value,separators=(",",":"))+"\n").encode()
    common.require(len(raw)<=32*1024*1024,"Canonical row artifact exceeded bound")
    with Path(path).open("xb") as stream:stream.write(raw)
    common.require(Path(path).read_bytes()==raw,"Retained canonical row artifact changed during write")
    return {"Path":str(Path(path).resolve()),"Bytes":len(raw),"Sha256":hashlib.sha256(raw).hexdigest()}


def require_run_target(report,invocation,target):
    run=invocation["Run"];identity=report["terminal"]
    common.require(target["RunId"]==identity["runid"] and target["Generation"]==identity["generation"]
        and Path(target["MutableDirectory"]).resolve()==Path(invocation["MutableDirectory"]).resolve(),
        "Target generation differs from actual completed run")
    for key,field in (("RequestSha256","requestsha256"),("TargetRegistrySha256","targetregistrysha256")):
        common.require(run[key]==report["output"]["run"].get(field),
            "Worker invocation request/target differs from actual output")


def collect(report_path,invocation_path,expected_path,secrets_path,*,raw_rows_path=None):
    report=common.read_json(report_path);effective,results=common.completed(report,expected_scope=SCOPE)
    common.require(report.get("workerjoined") is True,"Actual public driver supervisor-join receipt required")
    module("quote_projection_nonempty","Compare-QuoteProjectionRuns.py").require_morning_roundtrip(results,effective["initialcapitalusd"])
    invocation=json.loads(Path(invocation_path).read_bytes());run=invocation["Run"]
    common.require(str(run["Id"]["Value"]).lower()==report["terminal"]["runid"] and run["Generation"]==report["terminal"]["generation"],"Foreign worker invocation")
    manifest_raw=Path(invocation["TargetManifestPath"]).read_bytes();target_sha=hashlib.sha256(manifest_raw).hexdigest()
    common.require(target_sha==run["TargetRegistrySha256"],"Target registry hash differs")
    document=json.loads(manifest_raw);secrets_file=secrets_path/"credentials.json"
    common.require(secrets_file.is_file(),"Existing owned infrastructure credentials required; provisioning is forbidden")
    credentials=json.loads(secrets_file.read_bytes());instance=credentials["instance"]
    target=resources.validate_manifest(document,instance)
    require_run_target(report,invocation,target)
    worker=json.loads((Path(target["MutableDirectory"])/"worker-execution.json").read_bytes())
    shutdown=worker.get("Shutdown",{})
    common.require(worker.get("Status")=="Passed" and shutdown.get("Complete") is True
        and shutdown.get("OutstandingCausalWork")==0 and shutdown.get("PendingBusinessFailure") is None
        and report["output"].get("worker") is None,"Actual terminal worker must be joined before raw-row evidence")
    expected=common.read_json(expected_path)
    common.require(expected.get("scope")=="OfflineNativeExpectedApplicationQuoteRows_NotStoredEvidence"
        and expected.get("sourcemanifestsha256")==effective["sourcemanifestsha256"],"Expected native row proof is foreign")
    dataset=common.verified_json(invocation["SourceManifestPath"],effective["sourcemanifestsha256"])
    contract,date=dataset["contract"],dataset["valuedate"]
    common.require(re.fullmatch(r"ES\d{8}",contract) and re.fullmatch(r"\d{4}-\d{2}-\d{2}",date),"ES/Daily partition required")
    name="ifm-backtest-scylla"
    inspected=subprocess.run(["docker","inspect",name],check=True,capture_output=True,text=True,timeout=30)
    container=json.loads(inspected.stdout)[0]
    common.require(container["Id"]==document["Containers"][name] and container["State"]["Running"]
        and container["Config"]["Labels"].get("com.tomasai.ifm.instance")==instance,"Dedicated Scylla container ownership differs")
    def select(query):
        common.require(query.startswith("PAGING OFF;\nSELECT JSON ") and not any(word in query.upper() for word in ("INSERT ","UPDATE ","DELETE ","DROP ","ALTER ","CREATE ")),
            "Only fixed read-only evidence SELECTs are permitted")
        command=["docker","exec","-i",name,"cqlsh","--no-color","--credentials","/run/ifm-clients/scylla-reset.credentials",name,"9042"]
        # Stream padded CLI lines instead of buffering hundreds of MB of
        # presentation spaces for a few MB of actual canonical source rows.
        with tempfile.TemporaryFile(mode="w+t",encoding="utf-8") as errors:
            process=subprocess.Popen(command,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=errors,text=True)
            deadline=threading.Timer(90,process.kill);deadline.start()
            try:
                process.stdin.write(query);process.stdin.close()
                result=parse_cql_lines(iter(lambda:process.stdout.readline(1024*1024+1),""))
                process.wait(timeout=5);errors.seek(0);error=errors.read(65537)
                common.require(process.returncode==0 and len(error)<=65536 and not any(value in error for value in
                    ("Error from server:","SyntaxException","InvalidRequest:")),"Owned Scylla evidence SELECT failed")
                return result
            finally:
                deadline.cancel();deadline.join(timeout=1)
                if process.poll() is None:process.kill()
                process.wait(timeout=5)
                process.stdout.close()

    keyspace=target["ScyllaKeyspace"]
    marker=select(f"PAGING OFF;\nSELECT JSON owner FROM {keyspace}.backtesting_owner WHERE id=1;\n")
    common.require(len(marker)==1,"Run keyspace owner marker missing")
    owner=json.loads(marker[0]["owner"])
    common.require(owner=={"Instance":instance,"RunId":target["RunId"],"Generation":target["Generation"],"TargetSha256":target_sha},"Foreign keyspace owner marker")
    query=f"PAGING OFF;\nSELECT JSON asset_type_id,contract_id,value_date,sequence_id,aggregation_time,quote_count,dataset,publisher_id,instrument_id,quote_data FROM {keyspace}.tick_quote_data WHERE asset_type_id=1 AND contract_id='{contract}' AND value_date='{date}' LIMIT 20001;\n"
    first=select(query);second=select(query)
    after_owner=select(f"PAGING OFF;\nSELECT JSON owner FROM {keyspace}.backtesting_owner WHERE id=1;\n")
    common.require(after_owner==marker,"Run keyspace ownership changed during complete reads")
    rows=flatten(first,contract,date,dataset["publisher"],dataset["instrument"])
    again=flatten(second,contract,date,dataset["publisher"],dataset["instrument"])
    native=[canonical(row,True) for row in expected["rows"]]
    common.require(rows==again,"Stored quote rows changed during complete reads")
    common.require(rows==native,"Actual stored quote rows differ from exact native expected source rows")
    result={"Version":1,"Scope":"ActualOwnedScyllaRawQuoteRows_SyntheticControlled","RunId":target["RunId"],"Generation":target["Generation"],
        "RequestSha256":run["RequestSha256"],"TargetRegistrySha256":target_sha,"SourceManifestSha256":effective["sourcemanifestsha256"],
        "Contract":contract,"ValueDate":date,"SegmentCount":len(first),"RawQuoteRowCount":len(rows),"RawQuoteRowsSha256":digest_rows(rows),
        "ExpectedRawQuoteRowCount":len(native),"ExpectedRawQuoteRowsSha256":digest_rows(native),"ScannedCompletely":True,"StableDoubleRead":True,
        "MatchesExpectedNativeRows":True,"ExpectedNativeProofSha256":hashlib.sha256(Path(expected_path).read_bytes()).hexdigest(),
        "DatabaseWrites":False,"ActorsCalled":False,"PaidData":False,"LiveOrders":False}
    if raw_rows_path is not None:
        path=Path(raw_rows_path).resolve()
        common.require(path.is_relative_to(resources.WORK_ROOT/"qualification"),"Raw rows must stay in dedicated qualification storage")
        result["ActualRawRowsEvidence"]=save_actual_rows(path,rows,{key:result[key] for key in
            ("RunId","Generation","RequestSha256","TargetRegistrySha256","SourceManifestSha256","Contract","ValueDate")})
    return result


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ("report","invocation","expected-native-quotes","secrets","output"):p.add_argument("--"+name,type=Path,required=True)
    p.add_argument("--raw-rows-output",type=Path)
    a=p.parse_args();result=collect(a.report,a.invocation,a.expected_native_quotes,a.secrets,raw_rows_path=a.raw_rows_output)
    with a.output.open("x",encoding="utf8") as stream:json.dump(result,stream,indent=2)
if __name__=="__main__":main()
