"""Prove fresh financial state/identities and unchanged prepared history between completed original archives."""
import argparse,hashlib,importlib.util,json,lzma
from pathlib import Path

def load(name,file):
    s=importlib.util.spec_from_file_location(name,Path(__file__).with_name(file));m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
P=load('common','Verify-MorningBullProfitQualification.py');H=load('history','Verify-MorningBullHistoryReuse.py')

def evidence(archive):
    manifest=P.read(archive/'original-artifacts-proof.json');original=lambda name:H.read_original(archive,manifest,name)
    P.require(manifest['allcopiesbyteidentical'] and manifest['originaldriverresult']=='Passed','Successful originals required.')
    history=original('history-reuse.json');fresh=original('fresh-trading-state.json');proof=original('single-actor-original-evidence.json')
    driver=next(x for x in manifest['files'] if Path(x['copy']).name=='standard-driver-report.json')
    driver_path=Path(driver['copy'])
    P.require(hashlib.sha256(driver_path.read_bytes()).hexdigest()==driver['sha256'],'Original driver report differs.')
    report=P.read(driver_path)
    P.require(history['runid']==history['historyscope']==fresh['runid']==manifest['runid']==report['accepted']['runid'],'Original ownership differs.')
    use=history['prepared']
    P.require(use['cachehits']==use['expectedsessions']==133 and use['historicalcalculations']==0 and use['originalfilesverified'],'Verified history reuse required.')
    P.require(fresh['initialcashusd']==50000 and fresh['orders']==fresh['positions']==fresh['priorsubmissionidentities']==0
        and fresh['priorfinancialbook'] is False and fresh['freshfinancialauthority'] is True,'Fresh empty pre-funding trading state required.')
    P.require(len(set(history['freshcompletioneventids']))==133 and history['freshcalibrationids'],'Complete fresh history identities required.')
    fixture=archive/'immutable/prepared-history-fixture.json'
    P.require(hashlib.sha256(fixture.read_bytes()).hexdigest()==use['fixturesha256'],'Collected history fixture differs.')
    pg=manifest['ownedpostgres'];pg_path=Path(pg['path'])
    with pg_path.open('rb') as f:pg_hash=hashlib.file_digest(f,'sha256').hexdigest()
    P.require(pg_hash==pg['compressedsha256'] and pg_path.stat().st_size==pg['compressedbytes'],'Collected PG snapshot changed.')
    with lzma.open(pg_path,'rt') as f:
        line=f.readline(32*1024*1024+1);P.require(len(line)<=32*1024*1024,'Oversized original PG bounds.');bounds=json.loads(line)
    P.require(bounds['SourceCount']==manifest['sourcesinspected'],'Original PG bounds differ.')
    return dict(manifest=manifest,history=history,fresh=fresh,proof=proof,report=report,database=bounds['Database'],role=bounds['Role'])

def compare(a,b):
    P.require(a['manifest']['runid']!=b['manifest']['runid'] and a['database']!=b['database'] and a['role']!=b['role'],'Independent run/database/principal required.')
    for name in ['key','fixturesha256','featuressha256','expectedsessions']:
        P.require(a['history']['prepared'][name]==b['history']['prepared'][name],'Prepared history changed: '+name)
    for name in ['importedfeaturessha256','guardvaluessha256','guards']:
        P.require(a['history'][name]==b['history'][name],'Imported history or guard values changed: '+name)
    for name in ['freshcompletioneventids','freshcalibrationids']:
        P.require(not set(a['history'][name])&set(b['history'][name]),'Prior history identity copied.')
    for name in ['grantid','ownergeneration']:
        P.require(a['proof']['grant'][name]!=b['proof']['grant'][name],'Prior grant/owner copied.')
    operations=[{o['request']['operationid'] for o in x['proof']['broker']['orders']} for x in [a,b]]
    P.require(not operations[0]&operations[1],'Prior broker operation reused.')
    settings=[dict(x['report']['output']['effectivesettings']) for x in [a,b]]
    for value in settings:value.pop('qualificationcase')
    P.require(settings[0]==settings[1],'Undeclared financial/execution policy change.')
    return dict(Version=1,Passed=True,RunId=b['manifest']['runid'],BaselineRunId=a['manifest']['runid'],
        PreparedHistoryFixtureSha256=b['history']['prepared']['fixturesha256'],CacheHits=133,HistoricalCalculations=0,
        EquivalentFeaturesAndGuards=True,FreshDatabaseAndPrincipal=True,FreshHistoryAndCalibrationIds=True,
        FreshPreFundingTradingState=True,FreshGrantAndBrokerOperations=True,InitialCapitalUsd=50000,FinancialAndExecutionSettingsUnchanged=True,ReadOnly=True)

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for name in ['baseline','originals','output']:p.add_argument('--'+name,type=Path,required=True)
    a=p.parse_args();result=compare(evidence(a.baseline),evidence(a.originals));a.output.write_text(json.dumps(result,indent=2)+'\n');print(json.dumps(result))
