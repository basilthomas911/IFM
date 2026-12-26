import json,copy,unittest,pathlib,importlib.util
s=importlib.util.spec_from_file_location('m',pathlib.Path(__file__).with_name('ResearchCandidateFrameMapping.py'));m=importlib.util.module_from_spec(s);s.loader.exec_module(m)
class FrameMappingTests(unittest.TestCase):
 def closed_fixture(self):
  p=pathlib.Path(__file__).resolve().parents[2]/'.artifacts/research-parity/dec10-candidate-multiplicity-v1/actual-evidence.json';e=json.loads(p.read_text());rows=next(v for v in e['Found'].values()if len(v)>1);matches=[];events=[];timeline=[];contexts={}
  for row in rows:
   snap=row['Snapshot'];decisions=row['Decisions'];selection=next(d for d in decisions if d['operator']=='TradeSelection');matches.append((snap,row['Payload'],selection));events+=row['Source'];timeline+=row['Timeline'];contexts[snap['snapshotHash']]=dict(decisions=decisions,prepared=row['Prepared'])
  return matches,events,timeline,contexts
 def test_actual_pressure_closed_pair_first_owned_and_all_records_retained(self):
  matches,events,timeline,contexts=self.closed_fixture();chosen,proof=m.select_first_owned(list(reversed(matches)),events,list(reversed(timeline)),contexts);self.assertEqual(matches[0][0]['snapshotHash'],chosen[0]['snapshotHash']);self.assertEqual('AlreadyClosed',proof['Followup']);self.assertTrue(proof['ActualNoPreparedInstructionsVerified']);self.assertFalse(proof['ExpectedOutcomeConsulted']);self.assertEqual(2,proof['OriginalPublicationsRetained'])
 def test_closed_pair_negative_reason_input_order_receipt_acceptance_instructions_source(self):
  for mode in ['reason','input','order','receipt','secondacceptance','prepared','sourceID','pressurekeep','missingoperator','operatoraccepted','contextmissing']:
   with self.subTest(mode=mode):
    matches,events,timeline,contexts=self.closed_fixture()
    if mode=='reason':matches[1][2]['reasonCode']='TS.OtherReason'
    elif mode=='input':matches[1][1]['history']['reason']='Changed'
    elif mode=='order':timeline=[x for x in timeline if x['Phase']!='DispatchStarted']
    elif mode=='receipt':matches[1][2]['groupEvidence']['consumptionOutcomes'][0]['receipt']['value']['eventId']['value']='Different'
    elif mode=='secondacceptance':matches[1][2]['businessDecision']='Selected'
    elif mode=='prepared':contexts[matches[1][0]['snapshotHash']]['prepared']=[dict(strategyCode='AfternoonBullFade',snapshotHash=matches[1][0]['snapshotHash'])]
    elif mode=='sourceID':
     for match in matches:match[2]['groupEvidence']['consumptionOutcomes'][0]['receipt']['value']['sourceId']['value']='InventedSource'
    elif mode=='pressurekeep':
     for match in matches:next(x for x in match[2]['candidateAssessment']['checks']if x['ruleCode']=='TS.PRESSURE_OUTCOME')['actual']['value']['keep']['value']=True
    elif mode=='missingoperator':contexts[matches[1][0]['snapshotHash']]['decisions'].pop()
    elif mode=='operatoraccepted':next(x for x in contexts[matches[1][0]['snapshotHash']]['decisions']if x['operator']=='OrderComposition')['businessDecision']='Composed'
    else:contexts={}
    with self.assertRaises(ValueError):m.select_first_owned(matches,events,timeline,contexts)
 def fixture(self):
  p=pathlib.Path(__file__).resolve().parents[2]/'.artifacts/research-parity/feb21-dual-iti-candidate-evidence-v1.json';x=json.loads(p.read_text());matches=[];timeline=[]
  for c in x['Cases']:
   snap=c['Snapshot'];matches.append((snap,snap['afternoonBearExtension']['value'],c['Selection']));timeline+=c['OwnedPhases']
  return matches,x['SourceEvents'],timeline
 def test_first_owned_evaluation_and_followup_preserved(self):
  matches,events,timeline=self.fixture();chosen,proof=m.select_first_owned(list(reversed(matches)),events,list(reversed(timeline)));self.assertEqual(matches[0][0]['snapshotHash'],chosen[0]['snapshotHash']);self.assertEqual(2,proof['OriginalPublicationsRetained']);self.assertFalse(proof['ExpectedOutcomeConsulted'])
 def test_missing_order_overlap_input_opportunity_receipt_second_acceptance_rejected(self):
  for mode in ['missing','overlap','pressure','opportunity','receipt','secondselected','source','trigger','outcome']:
   with self.subTest(mode=mode):
    matches,events,timeline=self.fixture()
    if mode=='missing':timeline=[x for x in timeline if x['Phase']!='DispatchStarted']
    elif mode=='overlap':next(x for x in timeline if x['Phase']=='DispatchStarted' and x['Sequence']==2973)['Sequence']=2967
    elif mode=='pressure':matches[1][1]['pressure']['reason']='Different'
    elif mode=='opportunity':matches[1][2]['groupEvidence']['consumptionOutcomes'][0]['opportunityKey']='Different'
    elif mode=='receipt':matches[1][2]['groupEvidence']['consumptionOutcomes'][0]['receipt']['value']['eventId']['value']='Different'
    elif mode=='secondselected':matches[1][2]['businessDecision']='Selected'
    elif mode=='source':events[1]['originalRow']+=1
    elif mode=='trigger':matches[1][0]['identity']['originalTriggerId']=matches[0][0]['identity']['originalTriggerId']
    else:next(x for x in matches[1][2]['candidateAssessment']['checks'] if x['ruleCode']=='TS.PRESSURE_OUTCOME')['actual']['value']['keep']['value']=False
    with self.assertRaises(ValueError):m.select_first_owned(matches,events,timeline)
if __name__=='__main__':unittest.main()
