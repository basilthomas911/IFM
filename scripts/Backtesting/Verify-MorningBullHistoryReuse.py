"""Verify two collected successful Morning Bull runs reused one fixture and owned fresh trading state. Read-only."""
import argparse
import hashlib
import importlib.util
import json
import lzma
from pathlib import Path

DIRECTORY=Path(__file__).resolve().parent
spec=importlib.util.spec_from_file_location('profit',DIRECTORY/'Verify-MorningBullProfitQualification.py')
P=importlib.util.module_from_spec(spec);spec.loader.exec_module(P)

def read_original(archive,manifest,name):
    path=archive/'mutable'/name
    row=next(x for x in manifest['files'] if Path(x['copy']).resolve()==path.resolve())
    if hashlib.sha256(path.read_bytes()).hexdigest()!=row['sha256']:raise ValueError('Collected original changed: '+name)
    return P.read(path)

def verify(reports,archives):
    items=[]
    for report,archive in zip(reports,archives):
        archive=Path(archive);manifest=P.read(archive/'original-artifacts-proof.json')
        P.require(manifest['allcopiesbyteidentical'] is True and manifest['originaldriverresult']=='Passed','Completed original collection required.')
        r=P.read(report);proof=read_original(archive,manifest,'single-actor-original-evidence.json');ledger=read_original(archive,manifest,'emulator-ledger.json')
        profit=P.qualify(r,proof,ledger)
        driver=next(x for x in manifest['files'] if Path(x['copy']).name=='standard-driver-report.json')
        P.require(hashlib.sha256(Path(report).read_bytes()).hexdigest()==driver['sha256'],'Report differs from collected original.')
        history=read_original(archive,manifest,'history-reuse.json');fresh=read_original(archive,manifest,'fresh-trading-state.json')
        run=r['accepted']['runid'];P.require(run==manifest['runid']==history['runid']==history['historyscope']==fresh['runid'],'Run ownership differs.')
        h=history['prepared'];P.require(h['expectedsessions']>0 and h['cachehits']==h['expectedsessions'] and h['historicalcalculations']==0 and h['originalfilesverified'] is True,'Every historical session must be a verified cache hit with zero calculations.')
        ids=history['freshcompletioneventids'];P.require(len(ids)==len(set(ids))==h['cachehits'],'Fresh complete history source identities required.')
        P.require(history['freshcalibrationids'] and history['guards'],'Fresh guard calculation required.')
        P.require(fresh['initialcashusd']==50000 and fresh['orders']==fresh['positions']==fresh['priorsubmissionidentities']==0 and fresh['priorfinancialbook'] is False and fresh['freshfinancialauthority'] is True,'Trading state was not fresh before funding and grant activation.')
        # Actual restricted database identity from the collected read-only PostgreSQL snapshot, not a claimed target string.
        with lzma.open(manifest['ownedpostgres']['path'],'rt') as stream:
            line=stream.readline(32*1024*1024+1);P.require(len(line)<=32*1024*1024,'Oversized original header.');bounds=json.loads(line)
        P.require(bounds['Kind']=='Bounds' and bounds['SourceCount']==manifest['sourcesinspected'],'Original database bounds differ.')
        items.append(dict(report=r,history=history,fresh=fresh,execution=proof,profit=profit,database=bounds['Database'],role=bounds['Role']))
    a,b=items
    P.require(a['profit']['RunId']!=b['profit']['RunId'] and a['database']!=b['database'] and a['role']!=b['role'],'Independent run/database/principal identities required.')
    inputs=[dict(x['report']['input']) for x in items]
    operations=[x.pop('operationid') for x in inputs]
    P.require(operations[0]!=operations[1],'Each repeat requires a fresh controller operation identity.')
    P.require(inputs[0]==inputs[1],'Both repeats must use the exact same frozen case inputs.')
    for key in ['key','fixturesha256','featuressha256','expectedsessions']:
        P.require(a['history']['prepared'][key]==b['history']['prepared'][key],'Prepared history identity differs: '+key)
    for key in ['importedfeaturessha256','guardvaluessha256','guards']:
        P.require(a['history'][key]==b['history'][key],'Freshly imported features or calculated guards differ: '+key)
    for key in ['freshcompletioneventids','freshcalibrationids']:
        P.require(not set(a['history'][key])&set(b['history'][key]),'Prior-run history ownership was copied.')
    for key in ['grantid','ownergeneration']:
        P.require(a['execution']['grant'][key]!=b['execution']['grant'][key],'Standing grant ownership was reused.')
    operations=[{x['request']['operationid'] for x in item['execution']['broker']['orders']} for item in items]
    P.require(not operations[0]&operations[1],'Broker operations were copied between runs.')
    for key in ['ExitReason','OpeningPrice','ClosingPrice','GrossPnlUsd','CommissionsUsd','NetPnlUsd','FinalCashUsd']:
        P.require(a['profit'][key]==b['profit'][key],'Profitable lifecycle changed: '+key)
    return dict(Version=1,Passed=True,Case='MorningBullProfit.SingleActor.v1',Runs=[x['profit']['RunId'] for x in items],
        FixtureKey=a['history']['prepared']['key'],FixtureSha256=a['history']['prepared']['fixturesha256'],
        HistoricalSessions=a['history']['prepared']['expectedsessions'],HistoricalCalculationsPerRepeat=[0,0],
        HistoricalImportMilliseconds=[float(x['history']['prepared']['historicalimportmilliseconds']) for x in items],
        ColdPreparationMilliseconds=float(a['history']['prepared']['coldpreparationmilliseconds']),
        EquivalentFeaturesAndGuards=True,FreshDatabases=True,FreshHistoryEvents=True,FreshFinancialBooks=True,
        FreshGrantsAndBrokerOperations=True,NetPnlUsdPerRepeat=[x['profit']['NetPnlUsd'] for x in items],ReadOnly=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--reports',nargs=2,required=True,type=Path);parser.add_argument('--originals',nargs=2,required=True,type=Path);parser.add_argument('--output',required=True,type=Path)
    args=parser.parse_args();result=verify(args.reports,args.originals);args.output.write_text(json.dumps(result,indent=2)+'\n');print(json.dumps(result))
