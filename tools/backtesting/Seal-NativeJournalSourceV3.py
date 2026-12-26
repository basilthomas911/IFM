from pathlib import Path
import json,hashlib,shutil,datetime,xml.etree.ElementTree as ET
b=Path.cwd(); ref=b/'.artifacts/sp16/native-source-journal-reference-v2/reference-receipt.json';r=json.loads(ref.read_text());expected={Path(x['Copy']['Path']).name:x['Copy']['Sha256'] for x in r['Files']}
names=['SnapshotNativeJournalProducer','SnapshotNativeJournalRoot','SnapshotNativeJournalOwner','SnapshotNativeJournalProducer.UnitTests','SnapshotNativeJournalRoot.UnitTests','SnapshotNativeJournalOwner.UnitTests'];outputs=[b/'tools/backtesting'/p/'bin-v2/Debug/net11.0' for p in names]
for directory in outputs:
 for name,h in expected.items():
  p=directory/name
  if not p.exists() or hashlib.sha256(p.read_bytes()).hexdigest()!=h:raise Exception('Dependency mismatch '+str(p))
seal=b/'.artifacts/sp16/native-source-journal-component-v3'/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));seal.mkdir(parents=True)
def pin(p):return {'Path':str(p),'Bytes':p.stat().st_size,'Sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
def cp(p,d):d.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(p,d);return pin(d)
modules=[cp(p,seal/'closure'/p.name) for p in sorted(outputs[2].glob('*')) if p.is_file()];sources=[]
for directory in names:
 for p in sorted((b/'tools/backtesting'/directory).glob('*')):
  if p.suffix in ['.cs','.csproj','.md']:sources.append(cp(p,seal/'source'/directory/p.name))
for p in [b/'TomasAI.IFM.Application.Storage/EventSourceDb/Schema/EventSourceActorSchemaSql.cs',b/'TomasAI.IFM.Application.Storage/SecuritiesDb/Schema/SecuritiesSchemaSql.cs',b/'TomasAI.IFM.Application.Storage/SecuritiesDb/SecuritiesDbContextExtensions.cs']:sources.append(cp(p,seal/'owning-source'/p.name))
tests=[]
for i,(label,trx) in enumerate([('Producer11','producer11-corrected-normal-owners.trx'),('Root14','root14-corrected-normal-owners.trx'),('Owner45','owner45-actual-command-metadata.trx')]):
 original=b/'.artifacts/sp16'/('native-source-journal-component-v3/test-results' if i==2 else 'native-source-journal-component-v2/test-results')/trx;c=ET.parse(original).find('.//{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}Counters').attrib
 if c['failed']!='0' or c['notExecuted']!='0':raise Exception(c)
 closure=[cp(p,seal/'test-closures'/label/p.name) for p in sorted(outputs[i+3].glob('*')) if p.is_file()];tests.append({'Name':label,'Passed':int(c['passed']),'Evidence':cp(original,seal/'test-results'/trx),'Closure':closure})
proof={'Schema':'IFM.SP16.NativeSourceJournalComponent.v3','ComponentOnly':True,'RootAdmitted':False,'ActualNativeRuns':0,'ActualDatabaseOperations':0,'StrategyEvaluations':0,'FinancialLifecycleExecuted':False,'FullFeedIntegrationQualified':False,'ReferenceReceipt':pin(ref),'PreservedV1':pin(b/'.artifacts/sp16/native-source-journal-component-v1/sealed-20261220T062849833788Z/qualification.json'),'OriginalNormalRole':pin(b/'.artifacts/sp11b/normal-shared-reference-v1/20261220T060830980100Z/qualification/qualification.json'),'Modules':modules,'Sources':sources,'Tests':tests,'ReferenceCopiesChecked':len(expected)*6,'Scope':'Exact corrected normal owners in source libraries/test closures. Genuine two-actor source-only root, normal command/journal/ACK adapters and strict bounded independent mixed-event/source-reference SQL observer. Actual W04/native/actor invocation remains pending.'}
proof['PreservedV2']=pin(b/'.artifacts/sp16/native-source-journal-component-v2/sealed-20261220T064131661265Z/qualification.json');proof['Delta']='Correct source command_log metadata to genuine normal CommandAuditPreparation route semantics; exact command and stream restrictions retained. Same normal source producer, actor root, economic owners and bounded source-only SQL proof.';proof['ActualCommandMetadataWriterSource']=cp(b/'TomasAI.IFM.Application.EventSourcing.Persistence/Command/CommandAuditPreparation.cs',seal/'owning-source/CommandAuditPreparation.cs');p=seal/'qualification.json';p.write_text(json.dumps(proof,indent=2));print(json.dumps({'Qualification':pin(p),'Tests':sum(t['Passed'] for t in tests),'Modules':len(modules),'Sources':len(sources),'DependencyComparisons':len(expected)*6}))
