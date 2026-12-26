"""Reconstruct a new Linux rootfs archive from the exact local postgres17.2 image. Original VHDX is rb-only."""
import argparse,hashlib,json,pathlib,stat,sys,tarfile,time
IMAGE='f95b70ff5ab0e8117b61767cfa7857573574da450a4119248840a8e829ad92da'
class HashingReader:
    def __init__(self,stream):self.stream=stream;self.digest=hashlib.sha256();self.count=0
    def read(self,n):
        b=self.stream.read(n);self.digest.update(b);self.count+=len(b);return b

def main():
    p=argparse.ArgumentParser();p.add_argument('--image',required=True);p.add_argument('--deps',required=True);p.add_argument('--archive',required=True);p.add_argument('--manifest',required=True);a=p.parse_args();image=pathlib.Path(a.image);archive=pathlib.Path(a.archive);manifest=pathlib.Path(a.manifest)
    if archive.exists()or manifest.exists():raise ValueError('New immutable outputs required')
    sys.path.insert(0,str(pathlib.Path(a.deps).resolve()));from ReadOnlyVhdx import BoundarySafeVHDX as VHDX
    from dissect.extfs import ExtFS
    original=image.stat();merged={};layers=[];whiteouts=[];start=time.monotonic()
    with image.open('rb')as source:
        fs=ExtFS(VHDX(source));raw=fs.get('/data/docker/image/overlay2/imagedb/content/sha256/'+IMAGE).open().read()
        if hashlib.sha256(raw).hexdigest()!=IMAGE:raise ValueError('Image config digest mismatch')
        config=json.loads(raw)
        if config['os']!='linux'or config['architecture']!='amd64':raise ValueError('Expected Linuxamd64')
        chain=None
        for number,diff in enumerate(config['rootfs']['diff_ids']):
            chain=diff if chain is None else 'sha256:'+hashlib.sha256((chain+' '+diff).encode()).hexdigest();db='/data/docker/image/overlay2/layerdb/sha256/'+chain.split(':')[1];cache=fs.get(db+'/cache-id').open().read().decode();directory='/data/docker/overlay2/'+cache+'/diff';stack=[('',fs.get(directory))];current=[];deletions=[];opaque=[]
            while stack:
                relative,node=stack.pop()
                if stat.S_ISDIR(node.inode.i_mode):
                    if relative and any(x.name in ['trusted.overlay.opaque','user.overlay.opaque']and x.value==b'y'for x in node.xattr):opaque.append(relative)
                    if relative:current.append((relative,node))
                    for child in node.iterdir():
                        if child.filename not in ['.','..']:
                            if '/'in child.filename or child.filename in ['.','..']:raise ValueError('Unsafe image name')
                            stack.append(((relative+'/'if relative else '')+child.filename,child))
                elif stat.S_ISCHR(node.inode.i_mode):
                    if any(node.inode.i_block):raise ValueError('Unsupported nonwhiteout device')
                    deletions.append(relative)
                elif relative.rsplit('/',1)[-1]=='.wh..wh..opq':opaque.append(relative.rsplit('/',1)[0])
                elif relative.rsplit('/',1)[-1].startswith('.wh.'):
                    parent,_,name=relative.rpartition('/');deletions.append((parent+'/'if parent else '')+name[4:])
                elif stat.S_ISREG(node.inode.i_mode)or stat.S_ISLNK(node.inode.i_mode):current.append((relative,node))
                else:raise ValueError('Unsupported image special '+relative)
            for path in deletions:
                for old in list(merged):
                    if old==path or old.startswith(path+'/'):del merged[old]
                whiteouts.append({'layer':number,'removed':path})
            for path in opaque:
                for old in list(merged):
                    if old.startswith(path+'/'):del merged[old]
                whiteouts.append({'layer':number,'opaque':path})
            for path,node in sorted(current,key=lambda pair:(pair[0].count('/'),pair[0])):
                if not stat.S_ISDIR(node.inode.i_mode):
                    for old in list(merged):
                        if old.startswith(path+'/'):del merged[old]
                merged[path]=(node,cache,number)
            layers.append({'ordinal':number,'diffId':diff,'chainId':chain,'cacheId':cache,'declaredBytes':int(fs.get(db+'/size').open().read()),'entries':len(current)})
            print(json.dumps({'phase':'ImageLayerResolved','ordinal':number,'entries':len(current),'mergedEntries':len(merged)}),flush=True)
        executable='usr/lib/postgresql/17/bin/postgres'
        if executable not in merged:raise ValueError('PostgreSQL17 executable missing')
        if merged[executable][0].open().read(6)!=b'\x7fELF\x02\x01':raise ValueError('Expected exact Linux64little ELF')
        archive.parent.mkdir(parents=True,exist_ok=True);pins=[]
        with tarfile.open(archive,'x',format=tarfile.PAX_FORMAT)as output:
            for path,(node,cache,ordinal)in sorted(merged.items()):
                header=tarfile.TarInfo(path);header.mode=stat.S_IMODE(node.inode.i_mode);header.uid=node.inode.i_uid;header.gid=node.inode.i_gid;header.mtime=node.mtime_ns//1000000000
                pin={'path':path,'sourceLayer':ordinal,'mode':header.mode,'uid':header.uid,'gid':header.gid}
                if stat.S_ISDIR(node.inode.i_mode):header.type=tarfile.DIRTYPE;output.addfile(header);pin['kind']='Directory'
                elif stat.S_ISLNK(node.inode.i_mode):header.type=tarfile.SYMTYPE;header.linkname=node.link;output.addfile(header);pin.update(kind='Symlink',target=node.link)
                else:
                    header.size=node.size
                    with node.open()as originalFile:
                        reader=HashingReader(originalFile);output.addfile(header,reader)
                    if reader.count!=node.size:raise ValueError('Image source length mismatch')
                    pin.update(kind='File',bytes=node.size,sha256=reader.digest.hexdigest())
                pins.append(pin)
        after=image.stat()
        if(original.st_size,original.st_mtime_ns)!=(after.st_size,after.st_mtime_ns):raise ValueError('Original VHDX identity changed')
    h=hashlib.sha256()
    with archive.open('rb')as stream:
        while b:=stream.read(4194304):h.update(b)
    reader=pathlib.Path(__file__).with_name('ReadOnlyVhdx.py')
    proof={'schema':'IFM.Backtesting.LegacyPostgresImageRootfs.v1','sourceReader':'PayloadBoundarySafe.v1','sourceReaderSha256':hashlib.sha256(reader.read_bytes()).hexdigest(),'sourceImageFile':str(image),'sourceFileMode':'rb','imageConfigSha256':IMAGE,'sourceImageName':'postgres:17.2','sourceArchitecture':'linux/amd64','sourceIdentityUnchanged':True,'archive':str(archive.absolute()),'archiveBytes':archive.stat().st_size,'archiveSha256':h.hexdigest(),'layers':layers,'overlayChanges':whiteouts,'entries':pins,'servicesStarted':False,'sourceMounted':False,'elapsedSeconds':time.monotonic()-start}
    manifest.parent.mkdir(parents=True,exist_ok=True)
    with manifest.open('x',encoding='utf8')as stream:json.dump(proof,stream,indent=2)
    print(json.dumps({'phase':'RootfsComplete','archive':str(archive),'sha256':h.hexdigest(),'entries':len(pins)}),flush=True)
if __name__=='__main__':main()
