"""Revalidate fresh canonical source roster and repair only an owned, unmounted derived copy. Original image opened rb."""
import argparse,hashlib,json,os,pathlib,stat,sys,time

def reject_links(path):
    for parent in [path,*path.parents]:
        if parent.exists() and getattr(parent.lstat(),'st_file_attributes',0)&0x400:raise ValueError('Reparse path '+str(parent))
def hash_file(path):
    digest=hashlib.sha256()
    with path.open('rb')as stream:
        while block:=stream.read(4194304):digest.update(block)
    return digest.hexdigest()
def main():
    a=argparse.ArgumentParser();a.add_argument('--previous-manifest',required=True);a.add_argument('--deps',required=True);a.add_argument('--manifest',required=True);v=a.parse_args()
    prior=pathlib.Path(v.previous_manifest);prior_bytes=prior.read_bytes();old=json.loads(prior_bytes);destination=pathlib.Path(old['destination']).absolute();area=pathlib.Path('D:/IFM/Backtesting/w13-legacy-snapshot').absolute();output=pathlib.Path(v.manifest).absolute();reject_links(destination)
    if output.exists()or not destination.is_relative_to(area)or not destination.is_dir():raise ValueError('New manifest and existing strictly owned derived target required')
    image=pathlib.Path(old['sourceImage']);before=image.stat()
    if(before.st_size,before.st_mtime_ns)!=(old['sourceImageBytes'],old['sourceImageMtimeNs']):raise ValueError('Source changed since earlier read-only capture')
    sys.path.insert(0,str(pathlib.Path(v.deps).absolute()));from ReadOnlyVhdx import BoundarySafeVHDX
    from dissect.extfs import ExtFS
    started=time.monotonic();last=started;files=[];directories=[];results=[];done=rewritten=changed_files=0
    with image.open('rb')as handle:
        first=handle.read(1048576);handle.seek(0);fs=ExtFS(BoundarySafeVHDX(handle));volume='/data/docker/volumes/ifm-backtest-postgres-data/_data';stack=[('',fs.get(volume))]
        while stack:
            relative,node=stack.pop()
            if stat.S_ISDIR(node.inode.i_mode):
                directories.append(relative)
                for child in node.iterdir():
                    if child.filename in ('.','..'):continue
                    if any(c in child.filename for c in '/\\:')or child.filename.rstrip(' .')!=child.filename:raise ValueError('Unsafe source path')
                    stack.append(((relative+'/'if relative else '')+child.filename,child))
            elif stat.S_ISREG(node.inode.i_mode):files.append((relative,node))
            else:raise ValueError('Special/symlink source rejected '+relative)
        files.sort(key=lambda row:row[0]);total=sum(node.size for _,node in files)
        if len(files)>100000 or total>200000000000:raise ValueError('Source volume bounds')
        if fs.get(volume+'/PG_VERSION').open().read()!=b'17\n':raise ValueError('Expected17')
        old_paths={row['path']for row in old['files']};new_paths={path for path,_ in files};quarantined=[]
        quarantine=area/'unqualified-roster-quarantine-20261217-01'
        def isolate(path):
            path=path.absolute();reject_links(path)
            if not path.is_relative_to(destination)or path==destination:raise ValueError('Quarantine source escaped owned copy')
            target=quarantine/path.relative_to(destination);reject_links(target.parent)
            if not target.is_relative_to(area)or target.exists():raise ValueError('Fresh quarantine target required')
            target.parent.mkdir(parents=True,exist_ok=True);path.rename(target);quarantined.append({'path':str(path),'quarantinedTo':str(target)})
        for path in sorted(old_paths-new_paths):
            target=destination/path
            if target.exists():isolate(target)
        for relative in sorted(directories,key=lambda p:(p.count('/'),p)):
            if not relative:continue
            target=destination/relative;reject_links(target)
            if target.exists()and not target.is_dir():isolate(target)
            target.mkdir(exist_ok=True)
        print(json.dumps({'phase':'CanonicalRepairStarting','files':len(files),'bytes':total,'addedPaths':len(new_paths-old_paths),'removedPaths':len(old_paths-new_paths)}),flush=True)
        for number,(relative,node)in enumerate(files,1):
            target=destination/relative;reject_links(target)
            if target.is_dir():isolate(target)
            exists=target.exists();old_size=target.stat().st_size if exists else 0;source_digest=hashlib.sha256();old_digest=hashlib.sha256();changed=False;spans=0;offset=0;this_rewritten=0
            with node.open()as source,target.open('r+b'if exists else 'x+b',buffering=0)as current:
                while block:=source.read(4194304):
                    source_digest.update(block);current.seek(offset);previous=current.read(len(block));old_digest.update(previous)
                    if previous!=block:
                        changed=True;begin=None
                        for position in range(0,len(block),4096):
                            different=previous[position:position+4096]!=block[position:position+4096]
                            if different and begin is None:begin=position
                            if begin is not None and(not different or position+4096>=len(block)):
                                end=position if not different else len(block);current.seek(offset+begin);current.write(block[begin:end]);length=end-begin;rewritten+=length;this_rewritten+=length;spans+=1;begin=None
                    offset+=len(block)
                if offset!=node.size:raise ValueError('Canonical source length mismatch')
                if old_size>offset:
                    current.seek(offset)
                    while tail:=current.read(4194304):old_digest.update(tail)
                if old_size!=offset:changed=True;current.truncate(offset)
                if changed:current.flush();os.fsync(current.fileno())
            source_hash=source_digest.hexdigest();destination_hash=hash_file(target)if changed else old_digest.hexdigest()
            if source_hash!=destination_hash or target.stat().st_size!=node.size:raise ValueError('Post-repair destination digest differs from correct source '+relative)
            if changed:changed_files+=1
            done+=offset;results.append({'path':relative,'bytes':offset,'sourceSha256':source_hash,'destinationSha256':destination_hash,'sourceInode':node.inum,'sourceMode':node.inode.i_mode,'sourceUid':node.inode.i_uid,'sourceGid':node.inode.i_gid,'sourceMtimeNs':node.mtime_ns,'repairApplied':changed,'priorDerivedSha256':old_digest.hexdigest()if exists else None,'bytesRewritten':this_rewritten,'coalescedWriteSpans':spans,'actualDestinationReadbackValidated':True})
            if time.monotonic()-last>=10:
                print(json.dumps({'phase':'CanonicalRepair','files':number,'totalFiles':len(files),'validatedBytes':done,'totalBytes':total,'changedFiles':changed_files,'bytesRewritten':rewritten,'elapsedSeconds':round(time.monotonic()-started,1)}),flush=True);last=time.monotonic()
        after=image.stat();handle.seek(0)
        if(before.st_size,before.st_mtime_ns)!=(after.st_size,after.st_mtime_ns)or handle.read(1048576)!=first:raise ValueError('Original image changed')
    proof={'schema':'IFM.Backtesting.CanonicalReadOnlyLegacyPostgresVolumeSnapshot.v2','sourceImage':str(image),'sourceImageBytes':before.st_size,'sourceImageMtimeNs':before.st_mtime_ns,'sourceFirstMiBSha256':hashlib.sha256(first).hexdigest(),'sourceFileMode':'rb','sourceVolume':volume,'filesystemUuid':str(fs.uuid),'postgresMajorVersion':17,'destination':str(destination),'copiedFiles':len(results),'copiedDirectories':len(directories),'copiedBytes':done,'allRegularFilesCopied':True,'freshCorrectedSourceRosterValidated':True,'sourceIdentityUnchanged':True,'servicesStarted':False,'sourceMounted':False,'originalDataModified':False,'copyReadbackValidated':True,'capturePhase':'BeforeAnyPostgresRecovery','reader':'BoundarySafeVHDX.read_sectors splits exactly at BAT payload boundary; arbitrary large reads verified against4096 reference and originaldpkg MD5','previousUnqualifiedManifestSha256':hashlib.sha256(prior_bytes).hexdigest(),'previousManifestFidelity':'InvalidReadSizeDependentVHDXBackend_DoNotUseForByteQualification','changedFiles':changed_files,'bytesRewritten':rewritten,'addedSourcePaths':sorted(new_paths-old_paths),'removedSourcePaths':sorted(old_paths-new_paths),'quarantinedDerivedEntries':quarantined,'files':results,'elapsedSeconds':time.monotonic()-started}
    output.parent.mkdir(parents=True,exist_ok=True)
    with output.open('x',encoding='utf8')as stream:json.dump(proof,stream,indent=2);stream.flush();os.fsync(stream.fileno())
    print(json.dumps({'phase':'CanonicalCopyQualified','files':len(results),'bytes':done,'changedFiles':changed_files,'bytesRewritten':rewritten,'manifest':str(output),'elapsedSeconds':round(time.monotonic()-started,1)}),flush=True)
if __name__=='__main__':main()
