from pathlib import Path
import json,hashlib,shutil,datetime
r=Path.cwd();root=r/'.artifacts/sp16/native-journal-event-codec-v1';d=root/('sealed-'+datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'));d.mkdir()
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Length=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
for src,name in [(r/'tools/backtesting/SnapshotNativeJournalEventDecode/bin/Debug/net11.0','decoder'),(r/'tools/backtesting/SnapshotNativeJournalEventDecode.UnitTests/bin/Debug/net11.0','test-closure'),(root/'test-results','test-results')]:shutil.copytree(src,d/name)
for folder in ['SnapshotNativeJournalEventDecode','SnapshotNativeJournalEventDecode.UnitTests']:
 t=d/'source'/folder;t.mkdir(parents=True)
 for p in (r/'tools/backtesting'/folder).iterdir():
  if p.suffix in ['.cs','.csproj']:shutil.copy2(p,t/p.name)
shutil.copy2(r/'tools/backtesting/Extract-SP16SourceEventsOfflineV2.py',d/'source/Extract-SP16SourceEventsOfflineV2.py')
for p in [r/'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Session/EsDailySessionCommands.cs',r/'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Session/EsDailySessionCommandState.cs',r/'TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/EsDailyNativeCommandFactory.cs',r/'TomasAI.IFM.Domain.Trade/Model/TradeHandoffIdentity.cs']:
 t=d/'source/owning-implementation';t.mkdir(exist_ok=True);shutil.copy2(p,t/p.name)
fixture=r/'.artifacts/sp16/native-journal-offline-verifier-v2-data-attempt2';readback=dict(Extraction=pin(fixture/'extraction.json'),TypedDecodedEvents=pin(fixture/'decoded-original-source-events-logical-order.json'),OriginalEnvelopes=pin(fixture/'original-event-envelopes.jsonl'),SourceSemanticAcceptance=False,TypedPayloadRoundTrips=3413,LogicalStreamRows=3413,DomainSnapshots=1707,FrameEvents=1706)
q=dict(Schema='IFM.SP16.SourceOriginalEventCodecComponent.v1',ComponentQualified=True,TestsPassed=10,DatabaseOperations=0,StrategyEvaluations=0,NativeStarts=0,ActualArchiveReadback=readback,ActualEventCodecOwner='Existing EventLogMessagePackCodec.Shared bounded reader; no type registry or alternate source evaluator',Entry=pin(d/'decoder/SnapshotNativeJournalEventDecode.dll'),Closure=[pin(p)for p in (d/'decoder').rglob('*')if p.is_file()],Files=[pin(p)for p in d.rglob('*')if p.is_file()]);(d/'qualification.json').write_text(json.dumps(q,indent=2)+'\n');(root/'latest-seal-path.txt').write_text(str(d));print(json.dumps(pin(d/'qualification.json')))
