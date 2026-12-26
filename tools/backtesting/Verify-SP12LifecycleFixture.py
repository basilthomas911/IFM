"""Data-only, independent economic-diff check. Does not evaluate strategy or enable effects."""
import hashlib,json,pathlib,re,sys
old_path,new_root,output=map(pathlib.Path,sys.argv[1:4])
old=json.loads(old_path.read_text()); new=json.loads((new_root/'case.json').read_text())
def differences(a,b,path=''):
    if type(a)!=type(b): yield path,a,b;return
    if isinstance(a,dict):
        for key in sorted(set(a)|set(b)):
            if key not in a or key not in b: yield path+'/'+key,a.get(key),b.get(key)
            else: yield from differences(a[key],b[key],path+'/'+key)
    elif isinstance(a,list):
        if len(a)!=len(b):yield path+'/@length',len(a),len(b)
        for i,(x,y) in enumerate(zip(a,b)):yield from differences(x,y,path+'/'+str(i))
    elif a!=b:yield path,a,b
snapshot_changes=list(differences(old['snapshots'],new['snapshots']))
def allowed(path):
    return bool(re.fullmatch(r'/[0-3]/identity/(builderVersion|evaluationId|evaluationScopeId|groupId|snapshotId)',path) or
        re.fullmatch(r'/[0-3]/snapshotHash',path) or re.fullmatch(r'/[0-3]/extensions/ES\.Daily\.CapturedRiskSizingAuthority\.v1/value/evaluationScopeId/value',path) or
        path in ['/0/morningBull/value/wave/value/dc/value/observationId/value','/0/morningBull/value/wave/value/dc/value/sourceOrdinal/value/exactText','/0/extensions/SP12.ManagedOpeningSeedAttachment.v1'])
assert all(allowed(path) for path,_,_ in snapshot_changes),'Unexpected strategy fact mutation'
assert len(new['snapshots'])==4
old_dc=old['snapshots'][0]['morningBull']['value']['wave']['value']['dc']['value'];new_dc=new['snapshots'][0]['morningBull']['value']['wave']['value']['dc']['value']
assert old_dc['sourceOrdinal']['value']['exactText']=='1400' and new_dc['sourceOrdinal']['value']['exactText']=='1347'
assert old_dc['price']==new_dc['price'] and old_dc['eventNs']==new_dc['eventNs']
oracle=new_root/'assertions'/'independent-expected.json'
if not oracle.exists():oracle=next((new_root/'assertions').glob('*.json'))
oracle_sha=hashlib.sha256(oracle.read_bytes()).hexdigest();assert oracle_sha=='0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef'
attachment=new['snapshots'][0]['extensions']['SP12.ManagedOpeningSeedAttachment.v1']['value']
assert not any('exit' in key.lower() or 'closing' in key.lower() or 'profit' in key.lower() or 'expected' in key.lower() for key in attachment)
assert new['scenario'][0]['eventNs']['exactText']==new['snapshots'][0]['observationCut']['value']['knowledgeCutNs']['value']['exactText']
assert new['profile']=='ApplicationLifecycle' and new['scenario'][1]['releaseAfterBarrier']=='OpeningSubmissionCommitted'
assert len(new['barriers'])==4 and new['barriers'][0]['name']=='OpeningSubmissionCommitted'
result={'schema':'IFM.SP12.FinancialFixtureEconomicDiff.v1','status':'DataOnlyNotAdmitted','snapshotChanges':snapshot_changes,'unexpectedSnapshotChanges':[],
    'originalOracleSha256':oracle_sha,'economicInputsPreservedExceptExplicitDcOrdinal':True,'futureDataInOpeningAttachment':False,
    'oldCaseRawSha256':hashlib.sha256(old_path.read_bytes()).hexdigest(),'newCaseRawSha256':hashlib.sha256((new_root/'case.json').read_bytes()).hexdigest(),
    'financialReady':False,'remaining':['Actual Rust native epoch/ordinal association','Actual durable FramesObserved receipt','New code-owned recipe rebinding','Actual owned financial effect barriers and SP11b gate']}
assert not output.exists();output.write_text(json.dumps(result,indent=2));print(str(output))
