"""Read-only recovery archive verification. Never changes a resident session."""
import argparse,hashlib,json,pathlib,zipfile
from decimal import Decimal

def require(ok,message):
    if not ok: raise ValueError(message)
def digest(data): return hashlib.sha256(data).hexdigest()
def blob(value):
    require(isinstance(value,str) and value.startswith('\\x'),'Missing bytea')
    return bytes.fromhex(value[2:])
def validate(read):
    before,after,output,audit=[json.loads(read(p)) for p in ('status-before.json','status-after.json','output.json','source-owned-audit.json')]
    run=before['currentRun']
    require(run==after['currentRun']==output['run'] and run['isTerminal'],'Terminal run changed')
    require(audit['database']=='ifm_ram_'+run['runId'].replace('-',''),'Wrong database')
    f,a=output['financialStatus'],output['auditStatus']
    require(all(f[x] for x in ('flat','drained','joined','releaseQualified')) and f['runId']==run['runId'],'Financial scope not released')
    require(a['phase']=='Complete' and a['dropped']==a['unconfirmed']==0,'Incomplete audit')
    signals,decisions,groups=audit['signals'],audit['decisions'],audit['groups']
    require(len(signals)==a['finalizedSnapshots'] and len(decisions)==5*len(signals),'Missing snapshot/operator')
    ids={s['evaluation_id']:s for s in signals}
    gids={g['group_id'] for g in groups}
    require(len(ids)==len(signals) and len(gids)==len(groups) and len(signals)==4*len(groups),'Duplicate/missing group')
    require({s['scope_id'] for s in signals}=={run['runId']},'Mixed/wrong run scope')
    require({s['source_epoch'] for s in signals}=={f['sourceEpoch']},'Wrong snapshot source epoch')
    for s in signals:
        require(s['group_id'] in gids and s['recording_state']=='Complete','Unfinalized snapshot')
        require(digest(blob(s['snapshot_canonical']))==s['snapshot_hash'],'Snapshot canonical hash mismatch')
        require(s['snapshot_data']['identity']['evaluationId']==s['evaluation_id'] and s['snapshot_data']['snapshotHash']==s['snapshot_hash'],'Snapshot JSON mismatch')
        require(s['snapshot_data']['identity']['evaluationScopeId']==run['runId'],'Snapshot JSON run mismatch')
    slots=set()
    for d in decisions:
        require(d['evaluation_id'] in ids and d['snapshot_hash']==ids[d['evaluation_id']]['snapshot_hash'],'Foreign decision')
        require(digest(blob(d['result_canonical']))==d['content_hash'],'Decision canonical hash mismatch')
        slot=(d['evaluation_id'],d['operator_ordinal'])
        require(slot not in slots and 1<=slot[1]<=5,'Duplicate operator')
        require(d['result_data']['decisionId']==d['decision_id'],'Decision JSON mismatch')
        require(d['result_data']['identity']==ids[d['evaluation_id']]['snapshot_data']['identity'],'Decision JSON snapshot identity mismatch')
        slots.add(slot)
    for g in groups:
        require(digest(blob(g['group_canonical']))==g['content_hash'],'Group canonical hash mismatch')
        members=[s for s in signals if s['group_id']==g['group_id']]
        require(len(members)==4 and len({s['strategy_code'] for s in members})==4,'Group strategy omission')
    events=audit['projectionEvents']
    require(len(events)==a['committedEvents']==len(audit['committedEvents']),'Committed event omission')
    require(len({e['event_identity'] for e in events})==len(events),'Duplicate event')
    streams={e['stream'] for e in events}
    require(streams and streams=={e['stream'] for e in audit['projectionSources']}=={e['stream'] for e in audit['committedEvents']},'Source stream coverage gap')
    require(len(audit['projectionSources'])==len(streams),'Duplicate projection source')
    payloads={}
    for e in events:
        require(e['projection_state']=='Projected','Projection issue')
        require(digest(blob(e['payload_utf8']))==e['payload_hash'],'Source payload hash mismatch')
        p=json.loads(blob(e['payload_utf8']))
        require(p['eventId']==e['event_identity'] and p['schema']['name']==e['schema_name'],'Source event payload identity/schema mismatch')
        payloads[e['event_identity']]=p
    for s in signals:
        require(payloads[s['origin_event']]['snapshot']==s['snapshot_data'],'Projected/source snapshot mismatch')
        require(s['finalized_data']['identity']==s['snapshot_data']['identity'],'Finalized snapshot identity mismatch')
        require(payloads[s['finalized_data']['eventId']]==s['finalized_data'],'Projected/source finalization mismatch')
    for d in decisions:
        require(payloads[d['origin_event']]['result']==d['result_data'],'Projected/source decision mismatch')
    for g in groups:
        require(payloads[g['origin_event']]['result']['groupEvidence']==g['group_evidence'],'Projected/source group mismatch')
    for source in audit['projectionSources']:
        revs=sorted(e['revision'] for e in events if e['stream']==source['stream'])
        require(revs==list(range(1,source['revision']+1)),'Audit revision gap')
        require(sorted(e['streamversion'] for e in audit['committedEvents'] if e['stream']==source['stream'])==revs,'Committed revision mismatch')
    join=json.loads(read('source-join.json'));runtime=json.loads(read('resident-runtime-identity.json'));ledger=json.loads(read('emulator-ledger.json'));charts=json.loads(read('charts.json'))
    require(join['RunId']==run['runId'] and join['SourceEpoch']==f['sourceEpoch'] and join['FinancialRetired'],'Source join scope mismatch')
    require(not join['QuotesSynthesized'] and not join['StrategyReplay'],'Synthetic/replayed source')
    require(join['AdmittedRows']==charts['metrics']['consumedSourceRows'] and join['MonitoringObservations']==charts['metrics']['publishedPoints'],'Source observation omission')
    require(runtime['Boundary']=='RunJoined/'+run['runId'].replace('-','') and runtime['Operations']['ActorReset']==0,'Runtime identity/reset mismatch')
    require(ledger['IsolationScope']=='backtesting/'+run['runId'].replace('-','')+'/'+str(run['generation']),'Ledger run/generation mismatch')
    fv=output['financialView']
    require(fv['runId']==run['runId'] and fv['sourceEpoch']==f['sourceEpoch'] and fv['complete'] and fv['retired'],'Financial view scope mismatch')
    require(ledger['AccountAlias']==fv['accountAlias'] and ledger['Cash']==fv['cashBalance'] and not ledger['Positions'],'Ledger account/cash/position mismatch')
    require(all(o['Filled'] or o['Cancelled'] for o in ledger['Orders']),'Ledger pending order')
    return dict(runId=run['runId'],generation=run['generation'],revision=run['revision'],sourceEpoch=f['sourceEpoch'],snapshots=len(signals),decisions=len(decisions),groups=len(groups),committedEvents=len(events),originalSaveState=output['saveState'])
def verify(path,manifest_path=None,case_name=None):
    path=pathlib.Path(path)
    with zipfile.ZipFile(path) as z:
        m=json.loads(z.read('manifest.json'))
        require(m['schema']=='IFM.ResidentSourceOwnedRecoveryArchive.v1','Wrong schema')
        require(len(z.namelist())==len(set(z.namelist())),'Duplicate path')
        require(set(z.namelist())=={'manifest.json'}|{e['path'] for e in m['entries']},'Entry omission/addition')
        require(sum(i.file_size for i in z.infolist())<=537919488,'Expanded bound exceeded')
        for e in m['entries']:
            b=z.read(e['path'])
            require(len(b)==e['bytes'] and digest(b)==e['sha256'],'Entry hash/length mismatch')
        summary=validate(z.read)
        require(summary==m['summary'],'Summary mismatch')
        if manifest_path:
            cases=[c for c in json.loads(pathlib.Path(manifest_path).read_text(encoding='utf-8-sig'))['Cases'] if c['Case']==case_name]
            require(len(cases)==1,'Exactly one expected case required')
            case=cases[0];expected=case['SourcePreviewSummary'];out=json.loads(z.read('output.json'));join=json.loads(z.read('source-join.json'));request=json.loads(z.read('existing-evidence/start-request.json'))
            require(summary['groups']==expected['Groups'] and summary['snapshots']==4*expected['Groups'] and summary['decisions']==20*expected['Groups'],'Manifest expected group/output counts mismatch')
            require(join['AdmittedRows']==expected['SourceRows']==expected['ProcessedRows'],'Manifest expected source rows mismatch')
            require(out['strategies']==[case['Strategy']] and out['sessionDate']==case['Date'],'Manifest selected strategy/date mismatch')
            require(request['sourceManifestSha256']==request['strategyPresetSha256']==case['Payload']['Sha256'],'Manifest captured input hash mismatch')
            require(Decimal(str(out['financialView']['initialCash']))==Decimal(str(case['Expected']['InitialCashUsd'])) and Decimal(str(out['financialView']['cashBalance']))==Decimal(str(case['Expected']['FinalCashUsd'])),'Manifest financial cash oracle mismatch')
    return dict(verified=True,archive=str(path.resolve()),archiveBytes=path.stat().st_size,archiveSha256=digest(path.read_bytes()),summary=summary,sessionMutated=False,replayed=False)
def create(directory):
    directory=pathlib.Path(directory).resolve()
    summary=validate(lambda n:(directory/n).read_bytes())
    files=sorted(p for p in directory.rglob('*') if p.is_file() and p.name not in ('manifest.json','archive.zip','verification.json'))
    require(sum(p.stat().st_size for p in files)<=536870912,'Expanded 512MiB bound exceeded')
    m=dict(schema='IFM.ResidentSourceOwnedRecoveryArchive.v1',summary=summary,entries=[dict(path=p.relative_to(directory).as_posix(),bytes=p.stat().st_size,sha256=digest(p.read_bytes())) for p in files],provenance='Actual source-owned audit and GET/file evidence. No evaluation or financial action.',limitations='External archive, not original envelope or SaveState change. Unexposed RAM references, per-batch handoffs, frozen pre-save metadata are not invented; exposed evidence retained verbatim.')
    manifest=directory/'manifest.json';manifest.write_text(json.dumps(m,indent=2))
    archive=directory/'archive.zip'
    with zipfile.ZipFile(archive,'x',compression=zipfile.ZIP_DEFLATED,compresslevel=6) as z:
        for p in files+[manifest]: z.write(p,p.relative_to(directory).as_posix())
    result=verify(archive)
    (directory/'verification.json').write_text(json.dumps(result,indent=2));print(json.dumps(result))
if __name__=='__main__':
    p=argparse.ArgumentParser();g=p.add_mutually_exclusive_group(required=True)
    g.add_argument('--create');g.add_argument('--verify');p.add_argument('--manifest');p.add_argument('--case');a=p.parse_args()
    if a.create:create(a.create)
    else:print(json.dumps(verify(a.verify,a.manifest,a.case)))
