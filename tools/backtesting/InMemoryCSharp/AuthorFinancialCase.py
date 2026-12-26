"""Repin an independent fixture for one fresh isolated candidate attempt; never executes."""
import argparse
import hashlib
import json
import uuid
from pathlib import Path

def read(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))

def pin(path):
    path=Path(path).resolve(strict=True)
    h=hashlib.sha256()
    with path.open('rb') as f:
        for b in iter(lambda:f.read(1024*1024),b''): h.update(b)
    return dict(Path=str(path),Bytes=path.stat().st_size,Sha256=h.hexdigest())

def author(template,candidate,output,publications,wrapper):
    template=Path(template).resolve(strict=True)
    candidate=Path(candidate).resolve(strict=True)
    output=Path(output).resolve()
    if output.exists(): raise FileExistsError('New invocation directory required')
    gate=read(template)
    if not(gate['DevelopmentAllowed'] is False and gate['LiveBrokerAllowed'] is False and gate['LifecycleAllowed'] is True):
        raise ValueError('Existing isolated emulator template required')
    mappings=[(Path(gate[k]['Path']).parent,candidate/role) for k,role in [('ParentPackage','parent'),('ChildPackage','child')]]
    parent=pin(candidate/'parent/runtime-pretrade-package.json')
    child=pin(candidate/'child/b3-child-package.json')
    if read(child['Path'])['Qualification']!='BootstrapReady': raise ValueError('Normal child sealer required')
    cache={}
    def mapped(v):
        if isinstance(v,list): return [mapped(x) for x in v]
        if not isinstance(v,dict): return v
        if {'Path','Bytes','Sha256'}<=v.keys():
            for source,dest in mappings:
                try: target=dest/Path(v['Path']).relative_to(source)
                except ValueError: continue
                if not target.exists():
                    if target.suffix=='.pdb': return None
                    raise FileNotFoundError(target)
                key=str(target).casefold()
                if key not in cache: cache[key]=pin(target)
                return cache[key]
            return v
        return {k:mapped(x) for k,x in v.items()}
    output.mkdir(parents=True)
    def write(name,data):
        path=output/name
        with path.open('x',encoding='utf-8') as f: json.dump(data,f,indent=2); f.write('\n')
        return pin(path)
    original=read(gate['OwnerAdmissionTemplate']['Path'])
    infra=mapped(read(original['InfrastructureAdmission']['Path']))
    resources=read(gate['Resources']['Path'])
    resources['totalAttemptPhysicalSeconds']=120
    resources['cleanupReservePhysicalSeconds']=45
    resources['fixturePreparationBudget']['value']=75
    resources['limits']['phaseTimeout']['value']=75
    # One normal whole-attempt deadline; phase transitions cannot extend it.
    extra=[]
    metrics=resources.get('metricsProfile')
    deferred_metrics=None
    if metrics and (Path(gate['Resources']['Path']).parent/metrics['path']).exists():
        source=Path(gate['Resources']['Path']).parent/metrics['path']
        raw=source.read_bytes()
        if len(raw)!=metrics['bytes'] or hashlib.sha256(raw).hexdigest()!=metrics['sha256']:
            raise ValueError('Original metrics profile changed')
        target=output/metrics['path']
        if target.parent!=output: raise ValueError('Simple sibling metrics path required')
        with target.open('xb') as f: f.write(raw)
        extra.append(pin(target))
    elif metrics:
        # This inherited optional UI observer is not consumed by the minimum case.
        # Preserve its unresolved declaration; never manufacture matching bytes.
        deferred_metrics=dict(Profile=metrics,Reason='Optional UI/metrics observer excluded; no qualification claimed')
    resource_pin=write('resources.json',resources)
    profile=read(gate['Profile']['Path'])
    profile['resources']={k[0].lower()+k[1:]:v for k,v in resource_pin.items()}
    profile_pin=write('profile.json',profile)
    static=read(infra['StaticInputs']['Path'])
    if static.get('PreparedConfigurationMode') is not True: raise ValueError('Historical import mode excluded')
    static['InMemoryPreparedReplay']=True
    static['PreparedMarketPublications']=pin(publications)
    infra.update(StaticInputs=write('static-inputs.json',static),OwnerPackage=parent,ChildPackage=child,Profile=profile_pin)
    infra_pin=write('infrastructure-admission.json',infra)
    operation=uuid.uuid4()
    root=Path(r'D:\IFM\Backtesting\B3-Control')/('financial-lifecycle-'+operation.hex)
    recipe=read(gate['PrivateRootRecipe']['Path'])
    recipe['ComponentRoot']=str(root)
    recipe_pin=write('private-root-recipe.json',recipe)
    admission=mapped(original)
    admission.update(InfrastructureAdmission=infra_pin,OwnerPackage=parent,ChildPackage=child,
                     StartOperationId=str(operation),OwnerConfiguration=None,Profile=profile_pin)
    admission_pin=write('owner-admission-template.json',admission)
    result=mapped(gate)
    result.update(ParentPackage=parent,ChildPackage=child,PrivateRootRecipe=recipe_pin,
                  OwnerAdmissionTemplate=admission_pin,StartOperationId=str(operation),
                  Profile=profile_pin,Resources=resource_pin,
                  Wrapper=pin(wrapper),
                  Scope='IM.PreparedInMemory.CSharpWave.IsolatedEmulator.SingleFreshAttempt')
    pins=[p for p in result['Pins'] if p is not None]
    pins += [parent,child,infra_pin,infra['StaticInputs'],static['PreparedMarketPublications'],admission_pin,recipe_pin,profile_pin,resource_pin,result['Wrapper']]+extra
    for package in (parent,child): pins += read(package['Path'])['Files']
    result['Pins']=sorted({p['Path'].casefold():p for p in pins}.values(),key=lambda p:p['Path'])
    invocation=write('root-launch.json',result)
    write('authoring-receipt.json',dict(Schema='IFM.InMemoryCSharp.FinancialCaseAuthoring.v1',OriginalGate=pin(template),
          Invocation=invocation,ActualRoot=str(root),StartOperationId=str(operation),Mode='InMemoryPreparedReplay',
          DevelopmentAllowed=False,LiveBrokerAllowed=False,Executed=False,ExpectedValuesChanged=False,
          DeferredMetrics=deferred_metrics,
          Authorization='User requested IM00-IM08 completion; isolated emulator qualification only'))
    print(json.dumps(dict(Invocation=invocation,Root=str(root),Executed=False)))

if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('--template',required=True)
    p.add_argument('--candidate',required=True)
    p.add_argument('--new-directory',required=True)
    p.add_argument('--publications',required=True)
    p.add_argument('--wrapper',required=True)
    a=p.parse_args()
    author(a.template,a.candidate,a.new_directory,a.publications,a.wrapper)
