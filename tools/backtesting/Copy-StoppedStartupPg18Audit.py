"""Plain-file copy of one explicit stopped, private bootstrap cluster. No PostgreSQL startup or source mutation."""
import concurrent.futures,hashlib,json,os,pathlib,stat,time

ROOT=pathlib.Path(__file__).resolve().parents[2]
metadata=json.loads((ROOT/'.artifacts/blocker-resolution/evidence/portable-postgres-owned-cluster.json').read_text())
source=pathlib.Path(metadata['Data']).resolve()
target=(ROOT/'.artifacts/w04/private/startup-pg18-audit-v1/data').resolve()
proof_path=target.parent/'copy-proof.json'
if metadata['ClusterId']!='5e4cbcc0104b40dfad5474b06d7c56b0' or not metadata['Stopped'] or (source/'PG_VERSION').read_text().strip()!='18' or (source/'postmaster.pid').exists():
    raise ValueError('Exact stopped source cluster required')
if target.exists() or proof_path.exists() or source.is_relative_to(target) or target.is_relative_to(source) or not target.is_relative_to(ROOT/'.artifacts/w04/private'):
    raise ValueError('New disjoint owned target required')
def safe(path):
    for part in [path,*path.parents]:
        if part.exists() and getattr(part.lstat(),'st_file_attributes',0)&0x400:raise ValueError('Reparse path forbidden')
safe(source);safe(target)
def roster():
    result=[]
    for path in source.rglob('*'):
        safe(path)
        if path.is_file():
            info=path.stat();result.append((str(path.relative_to(source)).replace('\\','/'),info.st_size,info.st_mtime_ns,info.st_ino))
    return sorted(result)
before=roster();total=sum(row[1] for row in before)
if len(before)>50000 or total>2_000_000_000:raise ValueError('Expected bounded bootstrap source exceeded')
target.mkdir()
for directory in source.rglob('*'):
    if directory.is_dir():(target/directory.relative_to(source)).mkdir(exist_ok=True)
def copy(row):
    relative,size,mtime,inode=row;src=source/relative;dst=target/relative;digest=hashlib.sha256();length=0
    with src.open('rb') as original,dst.open('xb') as output:
        while block:=original.read(1024*1024):output.write(block);digest.update(block);length+=len(block)
        output.flush();os.fsync(output.fileno())
    readback=hashlib.sha256()
    with dst.open('rb') as copied:
        while block:=copied.read(1024*1024):readback.update(block)
    info=src.stat()
    if length!=size or (info.st_size,info.st_mtime_ns,info.st_ino)!=(size,mtime,inode) or readback.digest()!=digest.digest():raise ValueError('Copy/readback/source identity mismatch')
    return dict(path=relative,bytes=size,sha256=digest.hexdigest(),sourceMtimeNs=mtime,sourceFileId=inode)
started=time.monotonic();rows=[]
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as executor:
    for number,row in enumerate(executor.map(copy,before),1):
        rows.append(row)
        if number%5000==0:print(json.dumps(dict(phase='Copying',files=number,totalFiles=len(before))),flush=True)
if roster()!=before or (source/'postmaster.pid').exists():raise ValueError('Stopped source changed during copy')
proof=dict(schema='IFM.StartupPg18AuditCopy.v1',source=str(source),destination=str(target),clusterId=metadata['ClusterId'],
           sourceMode='rb',sourceStopped=True,postgresStarted=False,sourceOriginalModified=False,sourceIdentityUnchanged=True,
           perFileSourceSha256AndDestinationReadback=True,files=rows,fileCount=len(rows),totalBytes=total,
           elapsedSeconds=time.monotonic()-started)
with proof_path.open('x') as output:json.dump(proof,output,indent=2);output.flush();os.fsync(output.fileno())
print(json.dumps(dict(phase='CopyVerified',files=len(rows),bytes=total,proof=str(proof_path))),flush=True)
