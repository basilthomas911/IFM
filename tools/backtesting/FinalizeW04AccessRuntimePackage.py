"""Seal a new manifest for reviewed W04 component evidence; bootstrap remains disabled."""
import hashlib,json,pathlib,shutil,sys
def read(p):return json.loads(pathlib.Path(p).read_text(encoding='utf-8-sig'))
def pin(p):
 p=pathlib.Path(p).resolve()
 with p.open('rb') as f:s=hashlib.file_digest(f,'sha256').hexdigest()
 return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=s)
def finalize(c):
 root=pathlib.Path(__file__).resolve().parents[2];package=pathlib.Path(c['RuntimePackageRoot']).resolve()
 if not package.is_relative_to(root/'.artifacts/w04/packages'):raise ValueError('Owned package required')
 manifest=read(package/'runtime-package-manifest.json');qualified=read(c['VerifiedQualificationResult']);artifact=pathlib.Path(c['QualificationArtifact']).resolve()
 if not artifact.is_relative_to(package) or qualified['Status']!='Passed' or qualified['Scope']!='SourceAndComponentQualified' or qualified['QualificationSha256']!=pin(artifact)['Sha256'] or any(qualified[k] for k in ['NormalStartupProven','FinancialLifecycleProven','TradingAuthorized']):raise ValueError('Genuine typed component proof required')
 document=read(artifact)
 for field in ['ReferenceSha256','CaseSha256','QualifiedResolvedSha256']:
  if qualified[field]!=document[field]:raise ValueError('Verified report selection differs')
 backend={'TomasAI.IFM.Application.Backtesting.'+n for n in ['CaseBindings','CasePreparation','CaseResources']}
 for a in document['Assemblies']:
  expected=package/('controller' if a['Name'] in backend else 'worker')/(a['Name']+'.dll')
  if pin(expected)!=a['File']:raise ValueError('Verified worker assembly changed')
 review=read(document['IndependentReview']['Path'])
 if review['Decision']!='Accepted' or pin(document['IndependentReview']['Path'])!=document['IndependentReview']:raise ValueError('Exact independent review required')
 for name,path in c['ContractFiles'].items():
  source=pathlib.Path(path);destination=package/'contracts'/name
  if '/' in name or '\\' in name or name in ('.','..'):raise ValueError('Simple contract name required')
  destination.parent.mkdir(exist_ok=True)
  with source.open('rb') as incoming,destination.open('xb') as outgoing:shutil.copyfileobj(incoming,outgoing)
  if pin(source)['Sha256']!=pin(destination)['Sha256']:raise ValueError('Contract changed')
 for key,filename in [('ReferenceSha256','reference.json'),('CaseSha256','case.json'),('QualifiedResolvedSha256','qualified-resolved.json')]:
  if filename not in c['ContractFiles'] or pin(package/'contracts'/filename)['Sha256']!=qualified[key]:raise ValueError('Contract selection differs: '+filename)
 rows={r['RelativePath']:r for r in manifest['Files']}
 for directory in ['qualification','contracts']:
  for p in sorted((package/directory).rglob('*')):
   if not p.is_file():continue
   relative=p.relative_to(package).as_posix()
   if relative in rows:
    if any(rows[relative][k]!=pin(p)[k] for k in ['Path','Bytes','Sha256']):raise ValueError('Inventoried input changed')
    continue
   rows[relative]=dict(Role='ReviewedW04ComponentEvidence' if directory=='qualification' else 'QualifiedCaseContract',RelativePath=relative,**pin(p))
 manifest.update(Files=list(rows.values()),Status='W04SourceAndComponentQualified',ReferenceQualified=True,
  AccessEffectQualification=dict(Artifact=pin(artifact),**{k:qualified[k] for k in ['ReferenceSha256','CaseSha256','QualifiedResolvedSha256']}),
  BootstrapPackageReady=False,FinalCandidateFrozen=False,
  RequiredNextGates=['W05 ordering/clock qualification','W10a early supervision','W13a BootstrapPackageReady before W06'])
 output=package/'runtime-package-w04-qualified-manifest.json'
 with output.open('x',encoding='utf-8') as f:json.dump(manifest,f,indent=2);f.write('\n')
 print(json.dumps(dict(Manifest=pin(output),Files=len(rows),BootstrapPackageReady=False)))
if __name__=='__main__':finalize(read(sys.argv[1]))
