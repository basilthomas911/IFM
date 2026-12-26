import unittest,importlib.util,copy,json,base64,hashlib
from pathlib import Path
s=importlib.util.spec_from_file_location('journal',Path(__file__).with_name('Review-SP16NativeJournalOfflineV2.py'));m=importlib.util.module_from_spec(s);s.loader.exec_module(m)
ROOT=Path(__file__).resolve().parents[2]
class SourceOriginalReviewTests(unittest.TestCase):
 def test_raw_decoder_covers_every_retained_original_native_input(self):
  frames=m.original_frames((ROOT/'.artifacts/sp12/causal-native-inputs-v3/source.dbn').read_bytes());actual=m.load(ROOT/'.artifacts/sp16/native-mapping-owned-recipe-v9/owned-mutable/actual-native-mapping-result.json')['Result']['Acknowledgments'];self.assertEqual(1710,len(frames))
  for expected,observed in zip(frames,actual,strict=True):self.assertEqual(expected,json.loads(observed['OriginalAppliedPublicFieldsJson']))
  self.assertEqual(3,frames[1406]['Presence']);self.assertEqual(1,frames[1470]['Presence']);self.assertEqual(1467,frames[1468]['ProviderSequence'])
 def test_raw_byte_change_rejects_before_accepting_publications(self):
  b=bytearray((ROOT/'.artifacts/sp12/causal-native-inputs-v3/source.dbn').read_bytes());b[144]^=1
  with self.assertRaisesRegex(ValueError,'ExactPreservedRawDbn'):m.original_frames(b)
 def dimension(self):return dict(Complete=True,HasUnclassifiedRows=False,HasFinancialEffects=False,FinancialStateSha256=m.EMPTY_FINANCE,Diagnostics=[],Tables=[],Sequences=[])
 def test_financial_schema_sequences_only_metadata_when_never_called(self):
  d=self.dimension();d['Sequences']=[dict(Name='public.fundtransaction_transactionid',Start=1,Increment=100,LastValue=1,Called=False)];m.financial_dimension(d)
  for key,value in [('Called',True),('LastValue',101),('Start',2),('Increment',1),('Name','public.unclassified_financial_sequence')]:
   changed=copy.deepcopy(d);changed['Sequences'][0][key]=value
   with self.subTest(key=key),self.assertRaises(ValueError):m.financial_dimension(changed)
 def test_unknown_rows_or_mixed_financial_events_never_equal_empty_finance(self):
  for key,value in [('Complete',False),('HasUnclassifiedRows',True),('HasFinancialEffects',True),('FinancialStateSha256','a'*64),('Diagnostics',['UnknownEvent:FinancialFill'])]:
   d=self.dimension();d[key]=value
   with self.subTest(key=key),self.assertRaises(ValueError):m.financial_dimension(d)
 def test_admin_receipt_must_be_actual_scoped_readonly_and_distinct_runtime(self):
  r=dict(RunId='run',Generation=1,Database='owned',RuntimePrincipal='runtime',ObservedPrincipal='admin',SystemIdentifier='sys',TransactionReadOnly=True,SqlBackendPid=200);o=dict(NotRegisteredInSourceDi=True,IdentityReceipts=[r,r,r],Access=dict(Counters=[dict(Denied=0)]));operation=dict(After=dict(Database='owned',Principal='admin'));m.validate_observer(o,{},operation)
  for key,value in [('ObservedPrincipal','runtime'),('TransactionReadOnly',False),('SqlBackendPid',0),('Database','foreign')]:
   changed=copy.deepcopy(o);changed['IdentityReceipts'][1][key]=value
   with self.subTest(key=key),self.assertRaises(ValueError):m.validate_observer(changed,{},operation)
 def test_faulted_join_or_untracked_work_cannot_be_source_closure(self):
  base=dict(Joined=True,ExternalMonitorFailure=None,Snapshot=dict(Failure=None,UnjoinedEffects=0,OwnedExpectedWaits=0,CompletedFaultedEffects=0,UntrackedPhysicalEffects=False));m.validate_supervision(base)
  for key,value in [('Failure','ResourceExceeded'),('UnjoinedEffects',1),('OwnedExpectedWaits',1),('CompletedFaultedEffects',1),('UntrackedPhysicalEffects',True)]:
   changed=copy.deepcopy(base);changed['Snapshot'][key]=value
   with self.subTest(key=key),self.assertRaises(ValueError):m.validate_supervision(changed)
 def test_original_assembler_bytes_types_and_source_frame_cannot_be_relabelled(self):
  b=b'controlled encoded original';h=hashlib.sha256(b).hexdigest();epoch='b006f652-118c-4b8e-b911-b4ae618dd4ba';item=dict(EventType='TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events.FuturesMarketPriceUpdatedRealtimeEvent, controlled',Encoding='TypedMessagePack.ContractlessStandard.v1',OriginalBytes=len(b),MessagePackSha256=h,OriginalMessagePackBase64=base64.b64encode(b).decode(),OriginalSourceDataset='GLBX.MDP3',OriginalSourceGenerationId=epoch,Origin=dict(Generation=epoch,ReplayFrameId='frame',ReplayMessageId='message'));source=dict(NativeEpoch=epoch,OriginalAssembledMaterials=[item],ActualOriginalCommands=[dict(OriginalPublicationSha256=h)]);m.validate_materials(source)
  for key,value in [('OriginalBytes',len(b)+1),('MessagePackSha256','a'*64),('EventType','Financial.Fill'),('OriginalSourceDataset','Other'),('OriginalSourceGenerationId','foreign')]:
   changed=copy.deepcopy(source);changed['OriginalAssembledMaterials'][0][key]=value
   with self.subTest(key=key),self.assertRaises(ValueError):m.validate_materials(changed)
 def test_final_stop_requires_exact_actual_identity_not_an_empty_native_roster(self):
  spec=importlib.util.spec_from_file_location('owned',Path(__file__).with_name('Review-SP16NativeJournalOwnedOfflineV2.py'));owned=importlib.util.module_from_spec(spec);spec.loader.exec_module(owned)
  controller=dict(ProcessId=22,StartedUtcTicks=333,Image='controller.exe',ImageSha256='a'*64);native=dict(ProcessId=44,StartedUtcTicks=555,ExecutablePath='native.exe');inv=dict(Controller=controller);op=dict(ActualSource=dict(ActualNativeProcess=native));final=dict(Schema='IFM.SP16.NativeJournalIndependentStop.v1',Controller=controller,Native=native,ControllerAbsent=True,NativeAbsent=True,PostgresPort15432Absent=True,NatsPort14222Absent=True,OriginalClusterStarted=False);owned.validate_stop(final,inv,op,m,m.require)
  for key,value in [('Native',{}),('Controller',dict(controller,StartedUtcTicks=334)),('NativeAbsent',False),('NatsPort14222Absent',False),('OriginalClusterStarted',True)]:
   changed=copy.deepcopy(final);changed[key]=value
   with self.subTest(key=key),self.assertRaises(ValueError):owned.validate_stop(changed,inv,op,m,m.require)
if __name__=='__main__':unittest.main()
