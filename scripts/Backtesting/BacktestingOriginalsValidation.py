"""Shared success-only originals validation. No lifecycle actions or repair paths.
State/target ownership remains the explicitly supported isolated Backtesting profile.
"""
import hashlib,importlib.util,json,re,uuid
from pathlib import Path
STATE=Path('E:/IFM/Backtesting').resolve()
WORKSPACE=Path(__file__).resolve().parents[2]

def require(value,message):
    if not value:raise ValueError(message)

def lower(value):
    if isinstance(value,dict):return {k.lower():lower(v)for k,v in value.items()}
    if isinstance(value,list):return [lower(v)for v in value]
    return value

def inside(path,root):
    result=Path(path).resolve();require(result.is_relative_to(Path(root).resolve()),'Path escaped owned root');return result

def read(path,limit=8*1024*1024):
    with Path(path).open('rb')as f:raw=f.read(limit+1)
    require(len(raw)<=limit,'Read byte bound');return raw

def sha(raw):return hashlib.sha256(raw).hexdigest()

def load_resources():
    spec=importlib.util.spec_from_file_location('owned_resources',WORKSPACE/'scripts/Backtesting/Manage-BacktestingRunResources.py')
    module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module);return module

def validate(report_path,expected_run):
    raw=read(report_path);report=lower(json.loads(raw));accepted=report['accepted'];run=str(uuid.UUID(expected_run))
    require(report['result']=='Passed'and report['workerjoined']is True,'Original successful standard driver+join required')
    require(report.get('paiddata')is False and report.get('liveorders')is False,'Offline scope required')
    require(accepted['runid']==run and type(accepted['generation'])is int and accepted['generation']>0,'Accepted identity differs')
    output=report['output'];require(output['worker']is None,'Supervisor worker has not joined')
    for item in [report['terminal'],output['run'],output['readiness'],output['completion']]:
        require(all(item[k]==accepted[k]for k in ['runid','generation','requestsha256','targetregistrysha256']),'Actual evidence identity differs')
    require(output['run']['stage']=='Completed'and output['run']['isterminal']is True,'Completed current run required')
    completion=output['completion'];require(completion['outcome']=='Completed'and all(completion[k]is True for k in ['admissionstopped','causalworkdrained','financialreconciled']),'Strict actual completion required')
    control=STATE/'control/workers'/uuid.UUID(run).hex
    inv=json.loads(read(control/'invocation.json'));mutable=inside(inv['MutableDirectory'],STATE/'runs')
    require(mutable.parent==STATE/'runs'and re.fullmatch('[0-9a-f]{32}',mutable.name),'Exact mutable root required')
    require(inv['Run']['Id']['Value']==run and inv['Run']['Generation']==accepted['generation']and inv['Run']['RequestSha256']==accepted['requestsha256']and inv['Run']['TargetRegistrySha256']==accepted['targetregistrysha256'],'Invocation identity differs')
    readiness=output['readiness'];require(Path(readiness['evidencepath']).resolve()==mutable/'readiness-evidence.json'and sha(read(readiness['evidencepath']))==readiness['evidencesha256'],'Readiness original differs')
    require(Path(completion['evidencepath']).resolve()==mutable/'completion-evidence.json'and sha(read(completion['evidencepath']))==completion['evidencesha256'],'Completion original differs')
    worker=json.loads(read(mutable/'worker-execution.json'));shutdown=worker['Shutdown']
    require(worker['Status']=='Passed'and shutdown['Complete']is True and shutdown['OutstandingCausalWork']==0 and shutdown.get('PendingBusinessFailure')is None,'Actual joined successful worker required')
    native=json.loads(read(mutable/'market-data-process.json'));resources=load_resources()
    require(native['RunId']==run and native['Generation']==accepted['generation'],'Native process metadata differs')
    for identity in [native['Controller'],native['Worker']]:require(resources.process_identity_is_proven_absent(identity),'Original writer identity not proven absent')
    results=output['results'];financial=results['financial'];required=results['requiredprojections'];subs=results['subscriptions']
    require(financial['reconciled']is True and subs['reconciled']is True and required['reconciled']is True,'Independent strict audits required')
    require(financial['closedtrades']>=1 and financial['establishedtrades']==financial['closedtrades']and financial['brokerfills']>=2,'Nonempty fully closed trading evidence required')
    require(all(financial[k]==0 for k in ['openpositions','heldcapacityrows','workingcapacityrows','positioncapacityrows']),'Financial flat evidence required')
    require(financial['ledgercashusd']==financial['emulatorcashusd'],'Actual cash differs')
    artifact=completion.get('resultsarchive');require(artifact and artifact.get('qualifier')is None,'Fully qualified FINAL Results artifact required; fallback is not full feature acceptance')
    return raw,report,accepted,output,inv,mutable,control,resources
