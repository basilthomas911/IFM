"""Pinned isolated SDK source verification/build/patch. Does not modify NuGet packages or publish."""
from pathlib import Path
import hashlib,json,subprocess,sys,urllib.request,zipfile,io,difflib
ROOT=Path(__file__).resolve().parent
manifest=json.loads((ROOT/'upstream-source.json').read_text())
def verify():
 for item in manifest['SourceFiles']:
  p=ROOT/'upstream'/item['Path']
  if not p.is_file() or hashlib.sha256(p.read_bytes()).hexdigest()!=item['Sha256']:raise RuntimeError('Pinned upstream source mismatch: '+item['Path'])
def fetch():
 raw=urllib.request.urlopen('https://github.com/nats-io/nats.net/archive/'+manifest['Commit']+'.zip').read()
 if hashlib.sha256(raw).hexdigest()!=manifest['ArchiveSha256']:raise RuntimeError('Pinned source archive hash mismatch')
 z=zipfile.ZipFile(io.BytesIO(raw));prefix=z.namelist()[0]
 for item in manifest['SourceFiles']:
  rel=item['Path'];target=(ROOT/'upstream'/rel).resolve()
  if not target.is_relative_to((ROOT/'upstream').resolve()):raise RuntimeError('Invalid source manifest path')
  data=z.read(prefix+rel)
  if hashlib.sha256(data).hexdigest()!=item['Sha256']:raise RuntimeError('Pinned archive source mismatch')
  if target.exists() and target.read_bytes()!=data:raise RuntimeError('Refusing to replace modified source')
  target.parent.mkdir(parents=True,exist_ok=True)
  if not target.exists():target.write_bytes(data)
 verify()
def patches():
 target=ROOT/'patches';target.mkdir(exist_ok=True)
 for name in ['Core','JetStream']:
  prefix='NATS.Client.'+name;out=[]
  for p in sorted((ROOT/'candidate'/name).rglob('*.cs')):
   rel=p.relative_to(ROOT/'candidate'/name)
   if any(x in ['bin','obj'] for x in rel.parts):continue
   original=ROOT/'upstream/src'/prefix/rel
   before=original.read_text().splitlines(True) if original.exists() else []
   out.extend(difflib.unified_diff(before,p.read_text().splitlines(True),fromfile='a/src/'+prefix+'/'+rel.as_posix(),tofile='b/src/'+prefix+'/'+rel.as_posix()))
  (target/(prefix+'.patch')).write_text(''.join(out))
if __name__=='__main__':
 command=sys.argv[1] if len(sys.argv)>1 else 'verify'
 if command=='fetch':fetch()
 elif command=='verify':verify()
 elif command=='patch':verify();patches()
 elif command=='build':verify();subprocess.run(['dotnet','build',str(ROOT/'candidate/JetStream/NATS.Client.JetStream.Candidate.csproj'),'-v:q'],check=True)
 else:raise SystemExit('Use fetch, verify, patch, or build')
