import json,hashlib,pathlib,sys
repo=pathlib.Path(sys.argv[1]).resolve();root=repo/'.artifacts/sp10/provenance-rebound-sp11c-v1/20261220T050720383308Z';out=pathlib.Path(sys.argv[2]);assert not out.exists()
def sha(p):
 h=hashlib.sha256()
 with p.open('rb') as f:
  while b:=f.read(1024*1024):h.update(b)
 return h.hexdigest()
def load(p):
 assert p.stat().st_size<=(32 if p.name=="case.json" else 4)*1024*1024
 return json.loads(p.read_bytes())
review=root/'independent-review.json';assert sha(review)=='db85706b749efa0abfc3e98d74a3de9c03f80a40d4130637920ee3a99f8770b6';prior=load(review)
master=root/'source-receipt.json';m=load(master);assert m['Schema']=='IFM.SP11c.ImmutableCompiledReferenceData.v1' and m['Status']=='IndependentDataReviewPassed_NotRuntimeAdmission'
assert (m['Cases'],m['Snapshots'],m['Groups'],m['OperatorTuples'],m['AllowedChangedLeaves'])==(16,104,26,520,640)
assert m['BusinessValuesChanged'] is False and m['IntegratedAcceptance'] is False and m['FinancialLifecycleQualified'] is False
pins=[]
def check(o,base):
 if isinstance(o,dict):
  if all(k in o for k in ('Path','Bytes','Sha256')):
   p=pathlib.Path(o['Path']);p=p if p.is_absolute() else base/p;p=p.resolve();assert p.is_relative_to(repo)
   assert p.is_file() and p.stat().st_size==o['Bytes'] and sha(p)==o['Sha256'],str(p)
   pins.append({'Path':str(p),'Bytes':o['Bytes'],'Sha256':o['Sha256']})
  for v in o.values():check(v,base)
 elif isinstance(o,list):
  for v in o:check(v,base)
check(m,root)
for family in ('matrix12','afbear3'):check(load(root/family/'source-receipt.json'),root/family)
opening=load(root/'opening/compiled-reference-rebinding.json');assert opening['Schema']=='IFM.SP11c.OpeningCompiledProvenanceRebinding.v1';check(opening,root/'opening')
assert sha(root/'opening/compiled-reference-rebinding.json')=='89f975f42dc5b2ab05284756bd100e7900a0dfc87d81a5c480945dd9a57d6fe6'
index=load(root/'all-input-index.json');byhash={x['NewCaseSha256']:x for x in prior['Proofs']}
for case in index['cases']:
 d=pathlib.Path(case['directory']);assert sha(d/'case.json')==case['caseSha256'] and case['caseSha256'] in byhash
 alias=case['caseAlias'];expected={x['Asset'] for x in prior['AuxiliaryPins'] if x['CaseAlias']==alias}|{'case.json'}
 if alias=='MorningBull.FreshRepeat':expected.add('compiled-reference-rebinding.json')
 actual={str(p.relative_to(d)) for p in d.rglob('*') if p.is_file()};assert expected==actual,(alias,expected^actual)
 for p in prior['AuxiliaryPins']:
  if p['CaseAlias']==alias:assert sha(d/p['Asset'])==p['AfterSha256']
 for arr in (load(d/'case.json')['causalSourceManifests'],load(d/'case.json')['operatorConfigurationPreparation'],load(d/'case.json')['freshState']['reusableImmutablePreparation']):
  for r in arr:assert r.get('locator')!='compiled-reference-rebinding.json'
result={'Schema':'IFM.SP11c.IndependentGeneratedRebindSealReview.v1','Accepted':True,'Scope':'SealedMetadataOnly.NoNewDataOrRuntimeAdmission','MasterReceiptSha256':sha(master),'PriorDataReviewSha256':sha(review),'VerifiedPins':len(pins),'CasesUnchanged':16,'SnapshotsUnchanged':104,'OperatorTuplesUnchanged':520,'AllowedNewCaseMetadata':'opening/compiled-reference-rebinding.json','NewMetadataIsInputLocator':False,'DatabaseOperations':0,'StrategyEvaluations':0,'ActualRuntimeOutputsRead':False,'Pins':pins}
out.write_text(json.dumps(result,indent=2));print(json.dumps({'Accepted':True,'Pins':len(pins),'Sha256':sha(out),'MasterSha256':sha(master)}))

