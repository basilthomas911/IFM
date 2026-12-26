"""Create reviewable first-case harness policies; no owner qualification, startup or lifecycle."""
import pathlib,json,hashlib,shutil
R=pathlib.Path(__file__).resolve().parents[2]
def raw(p):return p.read_bytes()
def sha(b):return hashlib.sha256(b).hexdigest()
def emit(p,o):
 with p.open('x',encoding='utf8') as f:json.dump(o,f,indent=2);f.write('\n')
def main():
 old=R/'.artifacts/w02-contracts/morning-bull-profit-v6';out=R/'.artifacts/w02-contracts/morning-bull-profit-w05-profiles-v1'
 if out.exists():raise ValueError('immutable new output required')
 if sha(raw(old/'case.json'))!='943a7de3bcaee98c5bedd7bac22920d6d0efa8683daa0545ed1f78a4ba51b846':raise ValueError('original case changed')
 out.mkdir();[shutil.copyfile(p,out/p.name) for p in old.glob('*.json') if p.name not in ('case.json','authoring-receipt.json')]
 shutil.copyfile(R/'.artifacts/w05/profiles/morning-bull-profit-v6-ordering-v1/ordering-profile.json',out/'ordering-profile.json')
 c=json.loads(raw(old/'case.json'));a=sha(raw(out/'assertions.json'))
 emit(out/'equivalence-profile.json',dict(schema='BusinessEquivalence.v1',version=1,assertionsSha256=a,idDefinitions=[],idReferences=[],exclusions=[],floatTolerances=[]))
 material=R/'.artifacts/w04/private/materialization-new-case-v6/runs/a7968af94a51d2518061c8ef167dc5dd/inputs'
 measured=sum(p.stat().st_size for p in material.rglob('*') if p.is_file());estimate=dict(stagingBytes=measured+1048576,mutableBytes=128*1024**2,originalBytes=measured,temporaryBytes=128*1024**2,indexAndCompressionScratchBytes=64*1024**2)
 resource=json.loads(raw(out/'resources.json'));limits=resource['limits']
 assert sum(estimate.values())<=limits['diskBytes'] and estimate['originalBytes']<=limits['originalRetentionBytes'] and estimate['temporaryBytes']+estimate['indexAndCompressionScratchBytes']<=limits['temporaryBytes']
 emit(out/'supervision-plan.json',dict(schema='CaseSupervisionPlan.v1',version=1,resourceProfileSha256=c['resourceProfile']['sha256'],diskEstimate=estimate))
 def descriptor(name,role,codec):
  b=raw(out/name);return dict(role=role,schemaId=codec,schemaVersion=1,bytes=len(b),sha256=sha(b),path=name)
 c['harnessProfiles']=dict(ordering=descriptor('ordering-profile.json','ordering','Json.ReplayOrderingProfile.v1'),equivalence=descriptor('equivalence-profile.json','equivalence','Json.BusinessEquivalenceProfile.v1'),supervisionPlan=descriptor('supervision-plan.json','supervision-plan','Json.CaseSupervisionPlan.v1'))
 emit(out/'case.json',c)
 emit(out/'profile-authoring-receipt.json',dict(Version=1,Status='AuthoredPendingSchemaAndOwnerQualification',Scope='DataOnlyReviewCandidate',OriginalCaseSha256=sha(raw(old/'case.json')),CaseSha256=sha(raw(out/'case.json')),HarnessProfiles=c['harnessProfiles'],MeasuredPriorStagingBytes=measured,DiskEstimate=estimate,DiskEstimateBasis='All 515 previously measured immutable inputs plus 1MiB staging headroom; original retention conservatively bounded by entire prior input tree, with explicit 128MiB mutable, 128MiB temporary, 64MiB scratch forecast. Actual limits and free-space admission remain enforced.',EquivalencePolicy='Strict exact comparison: no invented normal producer identity paths, no exclusions, no financial tolerance. Actual producer evidence mapping and repeat-run equivalence remain pending.',ReferenceRequalified=False,CaseCatalogPromoted=False,ApplicationStarted=False,FullLifecycleExecuted=False))
 print(out);print(sha(raw(out/'case.json')))
if __name__=='__main__':main()
