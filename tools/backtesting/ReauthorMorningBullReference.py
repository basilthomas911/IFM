"""Author a NEW case revision from pinned replacement artifacts; never qualifies or runs IFM."""
import argparse,copy,hashlib,json,pathlib,shutil
from DeriveMorningBullInputOracle import derive

def read(p):return json.loads(pathlib.Path(p).read_text(encoding='utf-8-sig'))
def sha(p):
    with pathlib.Path(p).open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def require(test,message):
    if not test:raise ValueError(message)
def pin(p):return dict(Path=str(p.resolve()),Bytes=p.stat().st_size,Sha256=sha(p))
def verify(p):
    f=pathlib.Path(p['Path']);require(f.is_absolute() and f.is_file(),'Exact existing absolute pin required')
    require(not any(x.is_symlink() or x.is_junction() for x in [f,*f.parents]),'Linked input forbidden')
    require(f.stat().st_size==p['Bytes'] and sha(f)==p['Sha256'],'Pinned source changed');return f

def author(config):
    root=pathlib.Path(__file__).resolve().parents[2]
    old=pathlib.Path(config['BaselinePackage']).resolve();out=pathlib.Path(config['OutputPackage']).resolve()
    store=pathlib.Path(config['ContentStore']).resolve()
    require(out.is_relative_to(root/'.artifacts/w02-contracts') and not out.exists() and old!=out,'New owned case revision required')
    require(store==root/'.artifacts/w02-contracts/content','Exact shared immutable CAS required')
    original={p.name:p.read_bytes() for p in old.glob('*.json')};documents={k:json.loads(v) for k,v in original.items()}
    old_ref_hash=hashlib.sha256(original['reference.json']).hexdigest()
    new_ref=verify(config['NewReference']);reference=read(new_ref)
    require(reference['referenceId']!=documents['reference.json']['referenceId'],'Distinct approved reference required')
    require(reference['sourceIdentity']['acceptanceScope']=='SourceAndComponentQualified' and reference['sourceIdentity']['modifications']['schemaId']=='Json.ReferenceIdentityInventory.v1','W04 reference needs explicit source/component scope and its own inventory codec')
    qualification=read(verify(config['HistoryQualification']))
    require(qualification['Status']=='Passed' and qualification['ExactFeatureEntriesEqual'] and qualification['OriginalBytesUnchanged'],'Genuine complete new history equivalence required')
    cache_pin=qualification['NewCache'];cache=verify(dict(Path=cache_pin['Path'],Bytes=cache_pin['Bytes'],Sha256=cache_pin['Sha256']))
    fresh=read(cache);require(fresh['ImplementationSha256']==qualification['NewProducer'] and len(fresh['Entries'])==133 and fresh['OriginalRows']==58426824,'New owning cache identity differs')
    old_cache=documents['preparation.json']['artifact']['sha256'];changes={old_cache:pin(cache)}
    for replacement in config['BinaryReplacements']:
        f=verify(replacement['New']);require(replacement['OldSha256'] not in changes,'Duplicate replacement')
        changes[replacement['OldSha256']]=pin(f)
    def cas_file(p):
        target=store/sha(p)
        if target.exists():require(sha(target)==sha(p),'CAS collision')
        else:
            with p.open('rb') as src,target.open('xb') as dst:shutil.copyfileobj(src,dst,4*1024*1024)
    for value in changes.values():cas_file(pathlib.Path(value['Path']))
    for descriptor in reference['artifacts']:
        require((store/descriptor['sha256']).is_file() and sha(store/descriptor['sha256'])==descriptor['sha256'],'New reference artifact missing genuine CAS bytes')
    documents['reference.json']=reference
    documents['preparation.json']['implementationSha256']=fresh['ImplementationSha256']
    out.mkdir(parents=True)
    rendered={};active=set();oracle_change={}
    def render(name):
        if name in rendered:return rendered[name]
        if name=='reference.json':
            data=new_ref.read_bytes();rendered[name]=data;(out/name).write_bytes(data);return data
        require(name not in active,'Local descriptor cycle');active.add(name)
        def patch(value):
            if isinstance(value,list):return [patch(x) for x in value]
            if not isinstance(value,dict):return value
            result={k:patch(v) for k,v in value.items()}
            if 'schemaId' in result and 'sha256' in result and 'bytes' in result:
                key=result['sha256'];replacement=oracle_change.get(key) or changes.get(key)
                if replacement:
                    result.update(sha256=replacement['Sha256'],bytes=replacement['Bytes'])
                    if result.get('role','').startswith('reference-'):
                        result['role']='reference-'+pathlib.Path(replacement['Path']).stem
                    result.pop('path',None);result['contentId']='sha256:'+replacement['Sha256']
                elif 'path' in result and result['path'] in documents:
                    data=render(result['path']);result.update(sha256=hashlib.sha256(data).hexdigest(),bytes=len(data))
            if 'Sha256' in result and 'Bytes' in result and result['Sha256'] in changes:
                replacement=changes[result['Sha256']];result.update(Sha256=replacement['Sha256'],Bytes=replacement['Bytes'],ContentId='sha256:'+replacement['Sha256'])
            if result.get('binarySha256') in changes:result['binarySha256']=changes[result['binarySha256']]['Sha256']
            if result.get('referenceSha256')==old_ref_hash:result['referenceSha256']=hashlib.sha256(render('reference.json')).hexdigest()
            return result
        data=(json.dumps(patch(copy.deepcopy(documents[name])),indent=2)+'\n').encode()
        rendered[name]=data;active.remove(name);(out/name).write_bytes(data);return data
    for name in documents:render(name)
    pricing=verify(config['NormalPricingProof'])
    old_oracle=next(d for d in documents['assertions.json']['references'] if d['role']=='independent-lifecycle-input-oracle')
    old_oracle_data=read(store/old_oracle['sha256'])
    oracle=derive(out,root,pricing_proof=pricing)
    require(oracle['Expected']==old_oracle_data['Expected'],'Candidate changes expected lifecycle economics')
    oracle_path=out/'independent-input-oracle.json';oracle_path.write_text(json.dumps(oracle,indent=2)+'\n',encoding='utf-8');cas_file(oracle_path)
    oracle_change[old_oracle['sha256']]=pin(oracle_path);rendered.clear()
    for name in documents:render(name)
    final=derive(out,root,pricing_proof=pricing)
    require(final['Expected']==oracle['Expected'] and final['EconomicInputProjectionSha256']==oracle['EconomicInputProjectionSha256'],'Final immutable economic projection differs')
    for name,data in original.items():require((old/name).read_bytes()==data,'Historical package changed')
    report=dict(Version=1,OutputPackage=str(out),OriginalCaseSha256=hashlib.sha256(original['case.json']).hexdigest(),NewCaseSha256=sha(out/'case.json'),ReferenceSha256=sha(out/'reference.json'),HistoryQualification=config['HistoryQualification'],NewCache=pin(cache),EconomicInputProjectionSha256=final['EconomicInputProjectionSha256'],Expected=final['Expected'],CoverageValidated=False,NormalApplicationStarted=False,FullLifecycleStarted=False,HistoricalPackageUnchanged=True)
    (out/'authoring-receipt.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');return report

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('configuration',type=pathlib.Path);args=parser.parse_args()
    print(json.dumps(author(read(args.configuration))))
