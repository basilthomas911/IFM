"""Bounded independent daily research processes; no development or financial host."""
import argparse, concurrent.futures, datetime, hashlib, json, shutil, subprocess, time
from pathlib import Path

def digest(p):
    with Path(p).open('rb') as f: return hashlib.file_digest(f,'sha256').hexdigest()
def read(p): return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def write_new(p,x):
    with Path(p).open('x',encoding='utf-8') as f: json.dump(x,f,indent=2)
def pin(p):
    p=Path(p).absolute();return dict(path=str(p),bytes=p.stat().st_size,sha256=digest(p))
def valid_pin(x): return Path(x['path']).stat().st_size==x['bytes'] and digest(x['path'])==x['sha256']
def validate_result(output,date,config=None,modules=None):
    result=read(output/'result.json'); assert result['completed']
    assert len(result['sessions'])==1
    s=result['sessions'][0];assert s['input']['valueDate']==date and s['tapeState']=='CompleteFlat'
    h=s['health'];assert h['missingDecisions']==0
    profile=config.get('sourceReadinessProfile') if config is not None else None
    if profile is None:
        assert result['healthy'] and h['technicalStops']==0
    else:
        assert result['executionQualified'] and result['healthy']==(h['technicalStops']==0)
        q=read((output/(date+'-'+s['input']['contract']))/'source-readiness-qualification.json')
        assert q==s['sourceReadiness'] and q['contract']=='ResearchColdSourceReadinessQualification.v1'
        assert q['profile']==result['readinessProfile'] and q['profile']['sha256']==profile['sha256'] and Path(q['profile']['path']).absolute()==Path(profile['path']).absolute()
        qualified_profile=q['profile']
        assert q['executionQualified'] and q['unexpectedTechnicalStops']==q['missingDecisions']==0 and not q['financialEffectsObserved']
        assert q['rawTechnicalStops']==h['technicalStops'] and q['expectedSourceUnavailableRecords']==h['technicalStops']==len(q['records'])
        assert len({r['decisionId'] for r in q['records']})==len(q['records'])
        assert all(r['rawSourceSha256']==s['input']['scope']['tradesSha256'] and len(r['rawDecisionSha256'])==64 and len(r['snapshotHash'])==64 and r['absentEmaSeeds'] in [['EMA200'],['EMA50','EMA200'],['EMA20','EMA50','EMA200']] for r in q['records'])
        assert all(r['capturedValid'] is True and r['capturedWarm'] is False and r['barEndNs']+1000000000==r['publishedNs']<=r['knowledgeCutNs'] for r in q['records'])
    assert not s['health']['financialEffectsObserved'] and not result['financialActionsPerformed']
    assert not result['developmentStarted'] and not result['ownedProfileQualified']
    case=output/(date+'-'+s['input']['contract']); q=read(case/'entry-dispatch-final.json')
    assert q['joined'] and q['maximumInFlightEntryBatches']<=1
    assert all(q['status'][k]==0 for k in ('ownedBatches','declaredBytes','rejected','expired','failed'))
    assert q['status']['completed']==s['groups']
    fmt=read(case/'trace-format.json');assert fmt['Contract']=='ResearchTrace.LosslessGzipUtf8Ndjson.v1' and fmt['FooterSealed']
    assert fmt.get('Complete',True) and not fmt.get('PartialTrace',False)
    assert fmt['UncompressedBytes']==s['workflowTraceBytes'] and (case/'workflow.ndjson.gz').stat().st_size==fmt['CompressedBytes']
    e=read(case/'execution.json');assert e['completeFlat'] and not e['hasOpenPosition'] and not e['hasPendingEntry']
    assert not (output/'failure.json').exists()
    if config is not None:
        b=read(output/'run-bindings.json')
        for key,p in zip(('manifest','baseModel','creationSupplement','authenticDefinitions'),config['inputs']):
            assert b[key]['sha256']==p['sha256'] and Path(b[key]['path']).absolute()==Path(p['path']).absolute()
        if profile is not None:assert b['sourceReadinessProfile']==qualified_profile
        known={x['path']:x for x in modules}
        for loaded in b['modules']:
            assert loaded['path'] in known and loaded['sha256']==known[loaded['path']]['sha256'],'Unexpected loaded module'
    return s

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--config',type=Path,required=True);ap.add_argument('--output',type=Path,required=True)
    ap.add_argument('--workers',type=int,default=4);ap.add_argument('--resume',action='store_true')
    a=ap.parse_args();assert 1<=a.workers<=12
    config=read(a.config);assert len(config['inputs'])==4;root=a.output.absolute();allowed=Path('D:/IFM-Research/codex-runs').absolute()
    assert root.is_relative_to(allowed) and root!=allowed,'Dedicated new research directory required'
    for x in config['inputs']: assert valid_pin(x),'Pinned input changed'
    if config.get('sourceReadinessProfile') is not None:
        assert config['sourceReadinessProfile']['sha256']=='11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a' and valid_pin(config['sourceReadinessProfile']),'Unqualified source-readiness profile'
    manifest=read(config['inputs'][0]['path']);dates=[x['ValueDate'] for x in manifest['Sessions']]
    assert len(dates)==499 and len(set(dates))==499
    selected=config.get('dates',dates);assert selected and len(set(selected))==len(selected) and set(selected)<=set(dates)
    runner=Path(config['runner']).absolute();modules=config['runtimeFiles']
    assert {x['path'] for x in modules}=={str(p.absolute()) for p in runner.parent.glob('*') if p.is_file()}
    assert all(valid_pin(x) for x in modules),'Qualified runtime changed'
    binding=dict(contract='ResearchDailyCorpusController.v1',config=pin(a.config),controller=pin(__file__),modules=modules,dates=selected,
                 capital='FreshIndependentDailySessions.v1.NotContinuousCorpusAccount',financialActions=False)
    if a.resume:
        assert read(root/'controller-binding.json')==binding,'Resume requires identical immutable controller/config/runtime'
    else:
        assert not root.exists();root.mkdir(parents=True);write_new(root/'controller-binding.json',binding)
    (root/'logs').mkdir(exist_ok=True);(root/'sessions').mkdir(exist_ok=True);(root/'receipts').mkdir(exist_ok=True)
    completed={};pending=[]
    for date in selected:
        receipt=root/'receipts'/(date+'.json')
        if receipt.exists():
            r=read(receipt);assert all(valid_pin(x) for x in r['files']),'Completed immutable session changed'
            assert r['date']==date and r['bindingSha256']==digest(root/'controller-binding.json')
            validate_result(Path(r['output']),date,config,modules);completed[date]=True
        else:
            assert not list((root/'sessions').glob(date+'-attempt-*')),'Interrupted/failed session retained; use a fresh successor run config, no automatic retry'
            pending.append(date)
    def execute(date):
        assert shutil.disk_usage(root).free>=50*1024**3,'D headroom below50GiB'
        assert all(valid_pin(x) for x in modules),'Qualified runtime changed before child launch'
        assert all(valid_pin(x) for x in config['inputs']),'Qualified inputs changed before child launch'
        if config.get('sourceReadinessProfile') is not None:assert valid_pin(config['sourceReadinessProfile']),'Source-readiness profile changed before launch'
        output=root/'sessions'/(date+'-attempt-0001');log=root/'logs'/(date+'.log')
        args=['dotnet',str(runner)]
        for x in config['inputs']:args.extend([x['path'],x['sha256']])
        args.extend([str(output),date]);started=datetime.datetime.now(datetime.timezone.utc).isoformat()
        if config.get('sourceReadinessProfile') is not None:args.extend(['--source-readiness-profile',config['sourceReadinessProfile']['path'],config['sourceReadinessProfile']['sha256']])
        with log.open('x',encoding='utf-8') as stream:
            process=subprocess.Popen(args,stdout=stream,stderr=subprocess.STDOUT,cwd=config['cwd'],creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
            write_new(root/'logs'/(date+'.process.json'),dict(pid=process.pid,args=args,startedUtc=started))
            code=process.wait()
        if code: raise RuntimeError(f'{date} research child exit{code}; originals retained at{output}')
        summary=validate_result(output,date,config,modules)
        r=dict(date=date,output=str(output),exitCode=code,bindingSha256=digest(root/'controller-binding.json'),summary=summary,
               files=[pin(p) for p in sorted(output.rglob('*')) if p.is_file()])
        write_new(root/'receipts'/(date+'.json'),r);return r
    active={};failure=None
    with concurrent.futures.ThreadPoolExecutor(max_workers=a.workers) as pool:
        while pending or active:
            while pending and len(active)<a.workers and not failure and not (root/'STOP-ADMISSION').exists():
                date=pending.pop(0);active[pool.submit(execute,date)]=date
            if not active: break
            done,_=concurrent.futures.wait(active,timeout=10,return_when=concurrent.futures.FIRST_COMPLETED)
            for future in done:
                date=active.pop(future)
                try:future.result();completed[date]=True;print(json.dumps(dict(completed=len(completed),total=len(selected),date=date)),flush=True)
                except Exception as error:
                    failure=dict(date=date,error=str(error));print(json.dumps(failure),flush=True)
    final=dict(contract='ResearchDailyCorpusControllerResult.v1',requested=len(selected),completed=len(completed),allCompleted=len(completed)==len(selected),
               failure=failure,pending=pending,workerBound=a.workers,financialActions=False,developmentStarted=False,
               fullLegacyParityQualified=False,dates=sorted(completed))
    write_new(root/('controller-result-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')+'.json'),final)
    print(json.dumps(final),flush=True);return 0 if final['allCompleted'] and not failure else 3

if __name__=='__main__':raise SystemExit(main())
