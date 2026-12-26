"""File-only B3 authoring from the declared controlled case, never an oracle."""
import argparse, copy, datetime, hashlib, json, pathlib, re, struct

def pin(path):
    path = pathlib.Path(path).resolve(); data = path.read_bytes()
    return dict(Path=str(path), Bytes=len(data), Sha256=hashlib.sha256(data).hexdigest())

def camel(value):
    def key(k):
        k = re.sub(r'^[A-Z]+(?=[A-Z][a-z]|$)', lambda m:m[0].lower(), k)
        return k[:1].lower()+k[1:]
    if isinstance(value, dict): return {key(k):camel(v) for k,v in value.items()}
    if isinstance(value, list): return [camel(v) for v in value]
    return value

def main():
    p=argparse.ArgumentParser()
    for name in ('startup','case','funding','profile-sha','output'):p.add_argument('--'+name,required=True)
    p.add_argument('--declared-evidence-upper-bound-ns',required=True,type=int)
    a=p.parse_args(); out=pathlib.Path(a.output).resolve(); out.mkdir(exist_ok=False)
    startup=json.loads(pathlib.Path(a.startup).read_text(encoding='utf-8-sig'))
    case=json.loads(pathlib.Path(a.case).read_text(encoding='utf-8-sig'))
    snapshots=case['snapshots']; bull=next(x for x in snapshots if x['identity']['strategyCode']=='MorningBull')
    g=bull['morningBull']['value']['guard']['value']; req=copy.deepcopy(startup['PreparedHistory']['DeploymentTemplate']['Request'])
    subject=startup['SourceBinding']; req['SessionId']=copy.deepcopy(subject['Session']); req['Portfolio']['ParameterSetId']=subject['RunId']
    req['Activation']=copy.deepcopy(startup['SourceActivation']['Activation']); req['Activation']['CaptureOnly']=True
    req['GuardCalculation']=None; req['PreparedConfiguration']=None
    def value(k): return g[k]['value']
    def number(k):
        n=value(k)
        return struct.unpack('>d',bytes.fromhex(n['bitsHex']))[0] if n['numericType']=='Float64' else int(n['exactText'])
    month=value('forecastMonth')+'-01'
    month_ns=int(datetime.datetime.fromisoformat(month).replace(tzinfo=datetime.timezone.utc).timestamp())*1_000_000_000
    if not 0<a.declared_evidence_upper_bound_ns<month_ns:raise ValueError('Explicit controlled evidence bound must precede month')
    cp=pin(a.case)
    guard=dict(ParameterSetId=req['GuardSetId'],Version=req['GuardVersion'],SchemaVersion=1,Scope=req['Portfolio']['Scope'],Policy='Q40_S80_E15_GDownsideT60',ForecastMonth=month,HistoryStart=value('historyStartDate'),HistoryEndExclusive=value('historyEndDateExclusive'),HistoryFenceHash=cp['Sha256'],CalculationEventId='00000000-0000-0000-0000-000000000000',SourceLineage=req['SessionId']['SourceLineage'],HistoryWaves=number('atrSamples'),Signal15Samples=number('atrSamples'),MaximumEvidenceNs=a.declared_evidence_upper_bound_ns,**{k[:1].upper()+k[1:]:number(k) for k in ('atrQ40','efficiencyQ40','vwapQ80','rthReturnQ80','downsideQ60')})
    def write(name,obj):
        target=out/name
        with target.open('x',encoding='utf-8') as f:json.dump(obj,f,indent=2)
        return pin(target)
    body=write('prepared-deployment-body.json',camel(dict(Request=req,Guard=guard)))
    req['PreparedConfiguration']=dict(RunId=subject['RunId'],ControlGeneration=subject['ControlGeneration'],ClockGeneration=subject['WorkerGeneration'],ResourceScopeSha256=a.profile_sha,CaseSha256=cp['Sha256'],PreparedDataSha256=body['Sha256'],Guard=guard)
    command=copy.deepcopy(startup['PreparedHistory']['DeploymentTemplate']);command['Request']=req
    command_pin=write('prepared-deployment-command.json',command)
    source=write('prepared-readonly-sources.json',dict(Version=1,Contract='NormalPreparedHistory.ReadOnlyOriginals.v1',Files=[cp,body],ExternalImmutableSourceBytes=cp['Bytes']+body['Bytes'],MaximumFileBytes=max(cp['Bytes'],body['Bytes']),MaximumSourceHandles=2,StreamingBytes=131072,MaximumNewMutableEvidenceBytes=1048576,CopyInputs=False,FinancialEffects=False,StrategyEvaluation=False))
    opening=int(bull['observationCut']['value']['sourceOrdinal']['value']['exactText'])
    startup['PrefixLastRawOrdinal']=opening-1
    startup['PreparedConfiguration']=dict(ReadOnlySources=source,DeploymentBody=body,DeploymentCommand=command_pin,FundingRecipe=pin(a.funding),MaximumWaitSeconds=30)
    result=write('startup-prepared.json',startup)
    write('authoring-receipt.json',dict(Contract='B3.PreparedConfigurationAuthoring.v1',Case=cp,OriginalStartup=pin(a.startup),Startup=result,Classification='SyntheticControlled',DeclaredEvidenceUpperBoundNs=a.declared_evidence_upper_bound_ns,ObservedHistoricalMaximumClaimed=False,SourceData='Guard cutoffs and samples retained from supplied snapshot; missing evidence bound explicitly authored as scenario data',PrefixRule='Opening source ordinal minus one; configuration one-minute binding must remain valid at opening; not a universal native warmup minimum',OracleRead=False,FinancialEffects=False))
    print(json.dumps(result))

if __name__=='__main__':main()
