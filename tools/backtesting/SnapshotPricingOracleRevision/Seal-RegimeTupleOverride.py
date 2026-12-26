import json,pathlib,hashlib
repo=pathlib.Path(__file__).resolve().parents[3]
root=repo/'.artifacts/sp10/regime-boundary-oracle-supplement-v1/20261220T004359461814Z';source=repo/'.artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z/matrix12'
def pin(p):
 b=p.read_bytes();return {'Path':str(p.resolve()),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
d=json.loads((root/'independent-derivation.json').read_text());r=json.loads((root/'independent-review.json').read_text());assert r['Accepted'] and not r['ObservedRuntimeRecordsRead'];assert pin(root/'independent-review.json')['Sha256']=='a8b991c710792a18bd625a6bc2386214773e3fc86ae42e305268ca881fe468f4'
f=d['Mismatches'][0];old=source/'AfternoonBullFade.OutsideWindow/expected.json';new=root/'AfternoonBullFade.OutsideWindow.expected.json'
o={'Schema':'IFM.SP10.ImmutableRegimeTupleOracleOverride.v1','SourceRoot':str(source.resolve()),'OracleRoot':str(root.resolve()),'CaseRawBytesChanged':False,'CaseAlias':'AfternoonBullFade.OutsideWindow','CaseSha256':f['Case']['Sha256'],'CasePin':f['Case'],'OriginalSourceReceipt':pin(source/'source-receipt.json'),'OriginalExpectedIndex':pin(source/'expected-index.json'),'OriginalExpected':pin(old),'RevisedExpected':pin(new),'IndependentDerivation':pin(root/'independent-derivation.json'),'IndependentReview':pin(root/'independent-review.json'),'AllowedChanges':f['AllowedChanges'],'Scope':'Post-run oracle only. Fixed original case; no source/runtime/financial/pricing modification.'}
p=root/'tuple-oracle-override.json';assert not p.exists();p.write_text(json.dumps(o,indent=2)+'\n');print(json.dumps(pin(p),indent=2))
