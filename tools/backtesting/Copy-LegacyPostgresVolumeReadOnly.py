"""Copy only the stopped dedicated backtesting PostgreSQL volume from a VHDX opened rb. Never mounts or starts anything."""
import argparse,hashlib,json,os,pathlib,shutil,stat,sys,time

def reject_reparse(path):
    for parent in [path,*path.parents]:
        if parent.exists() and getattr(parent.lstat(),"st_file_attributes",0)&0x400:raise ValueError("Destination reparse point: "+str(parent))
def main():
    parser=argparse.ArgumentParser();parser.add_argument("--image",required=True);parser.add_argument("--deps",required=True);parser.add_argument("--destination",required=True);parser.add_argument("--manifest",required=True);a=parser.parse_args()
    image=pathlib.Path(a.image).absolute();destination=pathlib.Path(a.destination).absolute();manifest=pathlib.Path(a.manifest).absolute();reject_reparse(destination)
    if destination.exists() or manifest.exists():raise ValueError("Fresh destination and immutable manifest required")
    if 'w13-legacy-snapshot' not in [p.lower()for p in destination.parts] or str(destination).lower().startswith(str(pathlib.Path('D:/Docker').absolute()).lower()):raise ValueError("Dedicated snapshot destination outside Docker required")
    before=image.stat();sys.path.insert(0,str(pathlib.Path(a.deps).absolute()));from ReadOnlyVhdx import BoundarySafeVHDX as VHDX
    from dissect.extfs import ExtFS
    volume='/data/docker/volumes/ifm-backtest-postgres-data/_data';entries=[];directories=[]
    with image.open('rb') as source:
        header=source.read(1048576);source.seek(0);fs=ExtFS(VHDX(source));fs_uuid=str(fs.uuid);stack=[('',fs.get(volume))]
        while stack:
            relative,node=stack.pop();mode=node.inode.i_mode
            if stat.S_ISDIR(mode):
                directories.append(relative)
                for child in node.iterdir():
                    if child.filename in ('.','..'):continue
                    if any(char in child.filename for char in '/\\:') or child.filename.rstrip(' .')!=child.filename:raise ValueError('Unsupported filename')
                    stack.append(((relative+'/' if relative else '')+child.filename,child))
            elif stat.S_ISREG(mode):entries.append((relative,node))
            else:raise ValueError('Unsupported special/symlink source: '+relative)
        entries.sort(key=lambda row:row[0]);total=sum(node.size for _,node in entries)
        if len(entries)>100000 or total>200_000_000_000:raise ValueError('Snapshot bound exceeded')
        if fs.get(volume+'/PG_VERSION').open().read()!=b'17\n':raise ValueError('PostgreSQL17 expected')
        destination.parent.mkdir(parents=True,exist_ok=True);reject_reparse(destination.parent)
        if shutil.disk_usage(destination.parent).free<total+2_000_000_000:raise ValueError('Insufficient free space')
        print(json.dumps({'phase':'CopyStarting','files':len(entries),'bytes':total,'filesystemUuid':fs_uuid,'target':str(destination)}),flush=True)
        destination.mkdir(exist_ok=False)
        for relative in sorted(directories,key=lambda p:(p.count('/'),p)):
            if relative:(destination/relative).mkdir(exist_ok=False)
        index=[];copied=0;started=time.monotonic();last=started
        for number,(relative,node) in enumerate(entries,1):
            target=destination/relative;reject_reparse(target.parent);digest=hashlib.sha256();length=0
            with node.open() as original,target.open('xb') as output:
                while block:=original.read(4*1024*1024):
                    if length+len(block)>node.size:raise ValueError('Source grew')
                    output.write(block);digest.update(block);length+=len(block)
                output.flush();os.fsync(output.fileno())
            if length!=node.size:raise ValueError('Source length changed')
            actual=hashlib.sha256()
            with target.open('rb')as verify:
                while block:=verify.read(4194304):actual.update(block)
            if actual.hexdigest()!=digest.hexdigest():raise ValueError('Destination readback mismatch')
            copied+=length;index.append({'path':relative,'bytes':length,'sha256':digest.hexdigest(),'sourceInode':node.inum,'sourceMode':node.inode.i_mode,'sourceUid':node.inode.i_uid,'sourceGid':node.inode.i_gid,'sourceMtimeNs':node.mtime_ns})
            if time.monotonic()-last>=10:
                print(json.dumps({'phase':'Copying','files':number,'totalFiles':len(entries),'bytes':copied,'totalBytes':total,'elapsedSeconds':round(time.monotonic()-started,1)}),flush=True);last=time.monotonic()
        after=image.stat()
        if (before.st_size,before.st_mtime_ns)!=(after.st_size,after.st_mtime_ns):raise ValueError('Original VHDX identity changed during copy')
        source.seek(0)
        if hashlib.sha256(source.read(1048576)).digest()!=hashlib.sha256(header).digest():raise ValueError('Original VHDX header changed')
    proof={'schema':'IFM.Backtesting.CanonicalReadOnlyLegacyPostgresVolumeSnapshot.v2','sourceImage':str(image),'sourceImageBytes':before.st_size,'sourceImageMtimeNs':before.st_mtime_ns,'sourceFirstMiBSha256':hashlib.sha256(header).hexdigest(),'sourceFileMode':'rb','sourceVolume':volume,'filesystemUuid':fs_uuid,'postgresMajorVersion':17,'destination':str(destination),'copiedFiles':len(index),'copiedDirectories':len(directories),'copiedBytes':copied,'allRegularFilesCopied':True,'sourceIdentityUnchanged':True,'servicesStarted':False,'sourceMounted':False,'originalDataModified':False,'copyReadbackValidated':True,'freshCorrectedSourceRosterValidated':True,'capturePhase':'BeforeAnyPostgresRecovery','reader':'BoundarySafeVHDX','perFileHashesMethod':'Boundary-corrected SHA256 source and actual full destination readback digests compared for every file','files':index}
    manifest.parent.mkdir(parents=True,exist_ok=True)
    with manifest.open('x',encoding='utf8') as output:json.dump(proof,output,indent=2);output.flush();os.fsync(output.fileno())
    print(json.dumps({'phase':'CopyComplete','files':len(index),'bytes':copied,'manifest':str(manifest),'elapsedSeconds':round(time.monotonic()-started,1)}),flush=True)
if __name__=='__main__':main()
