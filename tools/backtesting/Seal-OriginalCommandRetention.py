from pathlib import Path
import json,hashlib,shutil,datetime,xml.etree.ElementTree as ET
b=Path.cwd();seal=b/'.artifacts/sp16/original-command-retention-v1'/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));seal.mkdir(parents=True)
def pin(p):return {'Path':str(p),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def cp(p,d):d.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,d);return pin(d)
module=cp(b/'tools/backtesting/SnapshotNativeJournalProducerRetention/bin/Debug/net11.0/SnapshotNativeJournalProducer.dll',seal/'module/SnapshotNativeJournalProducer.dll');sources=[]
projects=['SnapshotNativeJournalProducerRetention','SnapshotNativeJournalProducerRetention.UnitTests','SnapshotNativeJournalRetentionCompatibilityTests','SnapshotNativeJournalControllerObservation.UnitTests']
for project in projects:
 for p in (b/'tools/backtesting'/project).rglob('*'):
  if p.is_file() and not any(x in p.parts for x in ['bin','obj']) and p.suffix in ['.cs','.csproj']:sources.append(cp(p,seal/'source'/p.relative_to(b/'tools/backtesting')))
tests=[]
for name,project,trx,count in [('Producer15',projects[1],'retained-original-command15.trx',15),('OldSourceConsumers59',projects[2],'v3-source-root-owner59-new-producer.trx',59),('ReadonlyObserver23',projects[3],'observer23-new-producer.trx',23)]:
 original=b/'.artifacts/sp16/original-command-retention-v1/test-results'/trx;c=ET.parse(original).find('.//{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}Counters').attrib
 if c['passed']!=str(count) or c['failed']!='0':raise Exception(c)
 closure=[cp(p,seal/'test-closures'/name/p.name) for p in (b/'tools/backtesting'/project/'bin/Debug/net11.0').glob('*') if p.is_file()]
 selected=next(x for x in closure if Path(x['Path']).name=='SnapshotNativeJournalProducer.dll')
 if selected['Sha256']!=module['Sha256']:raise Exception('wrong selected producer')
 tests.append({'Name':name,'Passed':count,'Evidence':cp(original,seal/'test-results'/trx),'Closure':closure})
q={'Schema':'IFM.SP16.ExactOriginalCommandRetentionDelta.v1','ComponentOnly':True,'RootAdmitted':False,'ActualNativeRuns':0,'ActualDatabaseOperations':0,'StrategyEvaluations':0,'FinancialExecutionPermitted':False,'Module':module,'Sources':sources,'Tests':tests,'PassingChecks':97,'Original70Rerun':70,'AddedRetentionChecks':4,'ReadonlyObserverChecks':23,'MaximumCommandBytes':1048576,'MaximumAggregateEncodedCommandBytes':67108864,'ProfileOriginalRetentionUnchanged':536870912,'OriginalV3':pin(b/'.artifacts/sp16/native-source-journal-component-v3/sealed-20261220T064605801072Z/qualification.json'),'Scope':'Exact existing frozen normal command bytes retained before actual consumer. Original receipt8-argument constructor ABI preserved with additive init material; no capture/calculator changes. Existing V3 root/owner/shim binaries remain unchanged; selected new producer must be explicitly pinned in a new role.'}
p=seal/'qualification.json';p.write_text(json.dumps(q,indent=2));print(json.dumps({'Qualification':pin(p),'Module':module,'Checks':97}))
