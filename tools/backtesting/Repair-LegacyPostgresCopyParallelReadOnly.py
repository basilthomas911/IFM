"""Bounded four-process, byte-exact repair. Independent rb VHDX/ExtFS per process; only distinct derived target files mutate."""
import argparse,atexit,concurrent.futures,hashlib,json,os,pathlib,stat,sys,time

def reject_links(path):
    for p in [path,*path.parents]:
        if p.exists()and getattr(p.lstat(),'st_file_attributes',0)&0x400:raise ValueError('Owned path reparse point')
def digest_file(path):
    h=hashlib.sha256()
    with path.open('rb')as f:
        while b:=f.read(4194304):h.update(b)
    return h.hexdigest()
_FH=None;_FS=None;_TARGET=None

def initialize(image,deps,destination,uuid):
    global _FH,_FS,_TARGET
    sys.path.insert(0,deps);from ReadOnlyVhdx import BoundarySafeVHDX
    from dissect.extfs import ExtFS
    _FH=open(image,'rb');atexit.register(_FH.close);_FS=ExtFS(BoundarySafeVHDX(_FH));_TARGET=pathlib.Path(destination)
    if str(_FS.uuid)!=uuid:raise ValueError('Worker source UUID mismatch')
def batch(specs):return [repair(spec)for spec in specs]
def repair(spec):
    path,inum,size,mode,uid,gid,mtime=spec;node=_FS.get_inode(inum)
    if(node.size,node.inode.i_mode,node.inode.i_uid,node.inode.i_gid)!=(size,mode,uid,gid):raise ValueError('Worker inode identity changed')
    target=_TARGET/path;reject_links(target);old_size=target.stat().st_size;source_hash=hashlib.sha256();old_hash=hashlib.sha256();writer=None;rewritten=spans=offset=0
    try:
        with node.open()as original,target.open('rb',buffering=0)as current:
            while block:=original.read(4194304):
                source_hash.update(block);current.seek(offset);before=current.read(len(block));old_hash.update(before)
                if before!=block:
                    if writer is None:writer=target.open('r+b',buffering=0)
                    begin=None
                    for position in range(0,len(block),4096):
                        different=before[position:position+4096]!=block[position:position+4096]
                        if different and begin is None:begin=position
                        if begin is not None and(not different or position+4096>=len(block)):
                            end=position if not different else len(block);writer.seek(offset+begin);writer.write(block[begin:end]);rewritten+=end-begin;spans+=1;begin=None
                offset+=len(block)
            if offset!=size:raise ValueError('Canonical source short read')
            if old_size>size:
                current.seek(size)
                while tail:=current.read(4194304):old_hash.update(tail)
            if old_size!=size:
                if writer is None:writer=target.open('r+b',buffering=0)
                writer.truncate(size)
        changed=writer is not None
        if writer is not None:writer.flush();os.fsync(writer.fileno());writer.close();writer=None
        canonical=source_hash.hexdigest();actual=digest_file(target)if changed else old_hash.hexdigest()
        if actual!=canonical or target.stat().st_size!=size:raise ValueError('Actual destination posthash mismatch '+path)
        return {'path':path,'bytes':size,'sourceSha256':canonical,'destinationSha256':actual,'sourceInode':inum,'sourceMode':mode,'sourceUid':uid,'sourceGid':gid,'sourceMtimeNs':mtime,'repairAppliedThisPass':changed,'priorDerivedSha256':old_hash.hexdigest(),'bytesRewrittenThisPass':rewritten,'coalescedWriteSpans':spans,'actualDestinationReadbackValidated':True}
    finally:
        if writer is not None:writer.close()
def main():
    a=argparse.ArgumentParser();a.add_argument('--previous-manifest',required=True);a.add_argument('--deps',required=True);a.add_argument('--manifest',required=True);v=a.parse_args();previous=pathlib.Path(v.previous_manifest);old_bytes=previous.read_bytes();old=json.loads(old_bytes);destination=pathlib.Path(old['destination']).absolute();output=pathlib.Path(v.manifest).absolute();image=pathlib.Path(old['sourceImage']).absolute();deps=str(pathlib.Path(v.deps).absolute());reject_links(destination)
    if output.exists()or not destination.is_relative_to(pathlib.Path('D:/IFM/Backtesting/w13-legacy-snapshot').absolute()):raise ValueError('Fresh proof and exact owned derived destination required')
    source_stat=image.stat()
    if(source_stat.st_size,source_stat.st_mtime_ns)!=(old['sourceImageBytes'],old['sourceImageMtimeNs']):raise ValueError('Original source changed')
    sys.path.insert(0,deps);from ReadOnlyVhdx import BoundarySafeVHDX
    from dissect.extfs import ExtFS
    started=time.monotonic();specs=[];directories=[]
    with image.open('rb')as original:
        header=original.read(1048576);original.seek(0);fs=ExtFS(BoundarySafeVHDX(original));uuid=str(fs.uuid);stack=[('',fs.get('/data/docker/volumes/ifm-backtest-postgres-data/_data'))]
        while stack:
            path,node=stack.pop()
            if stat.S_ISDIR(node.inode.i_mode):
                directories.append(path)
                for child in node.iterdir():
                    if child.filename in ('.','..'):continue
                    if any(c in child.filename for c in '/\\:')or child.filename.rstrip(' .')!=child.filename:raise ValueError('Unsupported source filename')
                    stack.append(((path+'/'if path else '')+child.filename,child))
            elif stat.S_ISREG(node.inode.i_mode):specs.append((path,int(node.inum),int(node.size),int(node.inode.i_mode),int(node.inode.i_uid),int(node.inode.i_gid),int(node.mtime_ns)))
            else:raise ValueError('Unsupported source type')
    specs.sort();paths={row[0]for row in specs};old_paths={row['path']for row in old['files']}
    if len(specs)>100000 or sum(row[2]for row in specs)>200000000000 or len({p.casefold()for p in paths})!=len(specs):raise ValueError('Source bound/case collision')
    if paths!=old_paths:raise ValueError('Changed roster: preserve extras and use sequential quarantine-aware tool first')
    for path in paths:
        target=destination/path
        if not target.is_file():raise ValueError('Unexpected missing/typed target; quarantine-aware repair needed')
    tasks=[];part=[];size=0
    for spec in specs:
        if part and(len(part)>=128 or size+spec[2]>33554432):tasks.append(part);part=[];size=0
        part.append(spec);size+=spec[2]
        if size>=33554432:tasks.append(part);part=[];size=0
    if part:tasks.append(part)
    print(json.dumps({'phase':'ParallelCanonicalRepairStarting','workers':4,'files':len(specs),'bytes':sum(s[2]for s in specs),'freshRosterMatches':True,'batches':len(tasks)}),flush=True)
    results=[];done=changed=rewritten=0;last=time.monotonic();iterator=iter(tasks)
    with concurrent.futures.ProcessPoolExecutor(max_workers=4,initializer=initialize,initargs=(str(image),deps,str(destination),uuid))as executor:
        pending=set()
        for _ in range(8):
            try:pending.add(executor.submit(batch,next(iterator)))
            except StopIteration:break
        while pending:
            finished,pending=concurrent.futures.wait(pending,return_when=concurrent.futures.FIRST_COMPLETED)
            for future in finished:
                for row in future.result():results.append(row);done+=row['bytes'];changed+=int(row['repairAppliedThisPass']);rewritten+=row['bytesRewrittenThisPass']
                try:pending.add(executor.submit(batch,next(iterator)))
                except StopIteration:pass
            if time.monotonic()-last>=5:
                print(json.dumps({'phase':'ParallelCanonicalRepair','files':len(results),'totalFiles':len(specs),'validatedBytes':done,'totalBytes':sum(s[2]for s in specs),'changedFiles':changed,'bytesRewritten':rewritten,'elapsedSeconds':round(time.monotonic()-started,1)}),flush=True);last=time.monotonic()
    after=image.stat()
    with image.open('rb')as f:current_header=f.read(1048576)
    if(source_stat.st_size,source_stat.st_mtime_ns)!=(after.st_size,after.st_mtime_ns)or header!=current_header:raise ValueError('Original source identity changed')
    if len(results)!=len(specs)or len({r['path']for r in results})!=len(specs):raise ValueError('Result roster incomplete')
    proof={'schema':'IFM.Backtesting.CanonicalReadOnlyLegacyPostgresVolumeSnapshot.v2','sourceImage':str(image),'sourceImageBytes':source_stat.st_size,'sourceImageMtimeNs':source_stat.st_mtime_ns,'sourceFirstMiBSha256':hashlib.sha256(header).hexdigest(),'sourceFileMode':'rb','sourceVolume':'/data/docker/volumes/ifm-backtest-postgres-data/_data','filesystemUuid':uuid,'postgresMajorVersion':17,'destination':str(destination),'copiedFiles':len(results),'copiedDirectories':len(directories),'copiedBytes':done,'allRegularFilesCopied':True,'freshCorrectedSourceRosterValidated':True,'sourceIdentityUnchanged':True,'servicesStarted':False,'sourceMounted':False,'originalDataModified':False,'copyReadbackValidated':True,'capturePhase':'BeforeAnyPostgresRecovery','reader':'BoundarySafeVHDX','readerIsolation':'Four independent rb VHDX/ExtFS contexts; distinct destination paths; max8queuedbatches','previousUnqualifiedManifestSha256':hashlib.sha256(old_bytes).hexdigest(),'previousManifestFidelity':'InvalidReadSizeDependentVHDXBackend_DoNotUseForByteQualification','changedFilesThisPass':changed,'bytesRewrittenThisPass':rewritten,'partialEarlierDerivedRepairMayExist':True,'addedSourcePaths':[],'removedSourcePaths':[],'files':sorted(results,key=lambda row:row['path']),'elapsedSeconds':time.monotonic()-started}
    output.parent.mkdir(parents=True,exist_ok=True)
    with output.open('x',encoding='utf8')as f:json.dump(proof,f,indent=2);f.flush();os.fsync(f.fileno())
    print(json.dumps({'phase':'CanonicalCopyQualified','files':len(results),'bytes':done,'changedFilesThisPass':changed,'bytesRewrittenThisPass':rewritten,'manifest':str(output),'elapsedSeconds':round(time.monotonic()-started,1)}),flush=True)
if __name__=='__main__':main()
