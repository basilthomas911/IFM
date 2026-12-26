import json,hashlib,pathlib,sys
session=pathlib.Path(sys.argv[1]); output=pathlib.Path(sys.argv[2])
if output.exists(): raise RuntimeError('Fresh evidence required')
path=session/'entry-dispatch-timeline.ndjson'; rows=[json.loads(x) for x in path.open()]; batches={};active=set();maxactive=0
for sequence,row in enumerate(rows,1):
 assert row['Sequence']==sequence
 key=row['SourceKey']; phase=row['Phase']; b=batches.setdefault(key,{'Fingerprint':row['Fingerprint'],'Phases':{}})
 assert b['Fingerprint']==row['Fingerprint'] and phase not in b['Phases'];b['Phases'][phase]=sequence
 if phase=='CapturedFourBeforeEnqueue': assert row['Detail']['Snapshots']==4
 if phase=='DispatchStarted':
  assert 'CapturedFourBeforeEnqueue' in b['Phases'] and not active;active.add(key);maxactive=max(maxactive,len(active))
 if phase=='DispatchFinished': assert key in active;active.remove(key)
 if phase=='WorkerCompletionObserved': assert row['Detail']['Disposition']=='Completed'
for b in batches.values():
 p=b['Phases'];assert set(p)=={'CapturedFourBeforeEnqueue','Enqueued','DispatchStarted','DispatchFinished','WorkerCompletionObserved','ReplayBarrierCompleted'}
 assert p['CapturedFourBeforeEnqueue']<p['Enqueued'] and p['CapturedFourBeforeEnqueue']<p['DispatchStarted']<p['DispatchFinished']<p['WorkerCompletionObserved']<p['ReplayBarrierCompleted']
assert not active
final=json.loads((session/'entry-dispatch-final.json').read_text());summary=json.loads((session/'summary.json').read_text());assert final['joined'] and final['status']['completed']==len(batches)==summary['groups'] and final['maximumInFlightEntryBatches']==maxactive==1
receipt={'Contract':'Research.EntryTimeline.ObservedOrder.v1','Passed':True,'Session':str(session.resolve()),'Batches':len(batches),'MaximumConcurrentEntryBatches':maxactive,'EveryBatchCapturedFourBeforeEnqueue':True,'EveryWorkerCompletionPrecedesReplayBarrierRecord':True,'EveryWorkerCompletionObserved':True,'WorkerJoined':True,'TimelineSha256':hashlib.sha256(path.read_bytes()).hexdigest(),'ExitIndependence':'SeparateActualKernelSmokeRequired;ReplayBarrierNotLiveRequirement','FinancialActionsPerformed':False}
output.parent.mkdir(parents=True,exist_ok=True);output.write_text(json.dumps(receipt,indent=2));print(json.dumps(receipt))

