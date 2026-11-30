"""Independent source-record and frozen-role checks; reads no outcomes."""
import collections
import hashlib
import json
from pathlib import Path

here = Path(__file__).resolve().parent
root = here.parents[2]
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
m = read(here/'manifest.json')
p = read(Path(m['ParentQualifiedManifest']))
f = read(here/'freeze.json')
assert f['ManifestSha256'] == sha(here/'manifest.json')
assert f['ProtocolSha256'] == sha(here/'protocol.json')
assert len(m['Sessions']) == len(p['Sessions']) == 239
for s, old in zip(m['Sessions'], p['Sessions']):
    assert {k:v for k,v in s.items() if k != 'Role'} == {k:v for k,v in old.items() if k != 'Role'}
    assert m['OriginalSessionRole'][s['Date']] == old['Role']
    expected = ('HmmTraining' if s['Date'] <= '2026-04-30' else 'HeadTraining' if s['Date'] <= '2026-06-30'
                else 'Tune' if s['Date'] <= '2026-08-31' else 'Validation')
    assert s['Role'] == expected
assert m['SourceFacades'] == p['SourceFacades'] and m['Exclusions'] == p['Exclusions']
assert dict(collections.Counter(s['Role'] for s in m['Sessions'])) == {'HmmTraining':119,'HeadTraining':41,'Tune':42,'Validation':37}
for v in m['Documents']:
    assert sha(root/v['Path']) == v['Sha256']
result = {'Passed':True, 'ManifestSha256':f['ManifestSha256'],
          'Tests':['239 exact source records except explicit role','all role counts/disjoint calendar partition',
                   'original-role map','unchanged sourcefacades/calendar exclusions',
                   'governing document hashes','manifest/protocol freeze parity']}
(here/'metadata-self-test.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
print('Metadata self-test passed.')
