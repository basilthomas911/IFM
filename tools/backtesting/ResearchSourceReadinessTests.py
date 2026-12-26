import importlib.util,json,copy,unittest
from pathlib import Path
s=importlib.util.spec_from_file_location('readiness',Path(__file__).with_name('ResearchSourceReadiness.py'));r=importlib.util.module_from_spec(s);s.loader.exec_module(r)
class ReadinessTests(unittest.TestCase):
 def fixture(self):return json.loads((Path(__file__).resolve().parents[2]/'.artifacts/research-parity/actual-cold-readiness-fixture-v1.json').read_text())
 def test_real_cold_record_requires_genuine_seed_evidence(self):
  x=self.fixture();a=r.classify(x['Snapshot'],x['Record'],x['SourceSha256']);self.assertEqual([200],a['MissingSeedPeriods'])
 def test_other_unavailable_fault_or_incident_never_qualifies(self):
  for field,value in [('operator','MarketCondition'),('businessDecision','ConfigurationUnavailable'),('executionStatus','Failed'),('reasonCode','MC.INPUT_UNAVAILABLE'),('incidentCategory','Fault'),('snapshotHash','0'*64)]:
   with self.subTest(field=field):
    x=self.fixture();x['Record'][field]=value;self.assertIsNone(r.classify(x['Snapshot'],x['Record'],x['SourceSha256']))
 def test_ready_invalid_or_numeric_substitute_never_qualifies(self):
  for mode in ['warm','valid','seedreason','zero','producer','othermissing','extra']:
   with self.subTest(mode=mode):
    x=self.fixture();dc=x['Snapshot']['dcIndicators']['value']
    if mode=='warm':dc['warm']['value']['value']=True
    elif mode=='valid':dc['valid']['value']['value']=False
    elif mode=='seedreason':dc['ema200']['reason']='Missing for unrelated reason'
    elif mode=='zero':dc['atr14']['value']['bitsHex']='0000000000000000'
    elif mode=='producer':dc['ema20']['value']['producerVersion']='Substitute'
    elif mode=='othermissing':next(c for c in x['Record']['checks'] if c['state']=='InputUnavailable')['missingFields']=['Catalog']
    else:x['Record']['checks'].append(copy.deepcopy(next(c for c in x['Record']['checks'] if c['state']=='InputUnavailable')))
    self.assertIsNone(r.classify(x['Snapshot'],x['Record'],x['SourceSha256']))
 def test_wrong_source_noncausal_or_wrong_receipt_rejected(self):
  for mode in ['hash','future','ordinal','version','published']:
   with self.subTest(mode=mode):
    x=self.fixture();dc=x['Snapshot']['dcIndicators']['value'];receipt=dc['emaReceipt']['value']
    if mode=='hash':x['SourceSha256']='0'*64
    elif mode=='future':x['Snapshot']['observationCut']['value']['knowledgeCutNs']['value']['exactText']='1'
    elif mode=='ordinal':receipt['sourceOrdinal']['value']['exactText']='999999999'
    elif mode=='version':receipt['sourceVersion']['value']='InventedReady'
    else:dc['publishedNs']['value']['exactText']='1'
    self.assertIsNone(r.classify(x['Snapshot'],x['Record'],x['SourceSha256']))
 def test_monotonic_real_seed_patterns_and_impossible_pattern(self):
  for periods in [[200],[50,200],[20,50,200]]:
   x=self.fixture();dc=x['Snapshot']['dcIndicators']['value']
   for period in periods:dc['ema'+str(period)]=dict(status='NotCaptured',value=None,reason=f'Actual causal EMA{period} seed is incomplete.')
   self.assertEqual(periods,r.classify(x['Snapshot'],x['Record'],x['SourceSha256'])['MissingSeedPeriods'])
  x=self.fixture();dc=x['Snapshot']['dcIndicators']['value'];dc['ema200']=copy.deepcopy(dc['ema20']);dc['ema50']=dict(status='NotCaptured',value=None,reason='Actual causal EMA50 seed is incomplete.');self.assertIsNone(r.classify(x['Snapshot'],x['Record'],x['SourceSha256']))
 def test_other_state_missing_field_is_not_hidden(self):
  x=self.fixture();check=copy.deepcopy(x['Record']['checks'][0]);check['state']='NotPerformed';check['missingFields']=['Market.OtherInput'];x['Record']['checks'].append(check);self.assertIsNone(r.classify(x['Snapshot'],x['Record'],x['SourceSha256']))
if __name__=='__main__':unittest.main()
