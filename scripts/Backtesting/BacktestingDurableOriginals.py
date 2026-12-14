"""Bounded original operational-owner file retention; no database/lifecycle capability.
Only the run-local paths fixed by BacktestingRunStoragePaths.Create are eligible.
"""
import hashlib,json,os,re,stat,sqlite3,tempfile
from types import SimpleNamespace
from contextlib import closing
from pathlib import Path
MAX_FILES=4194304
MAX_DIRECTORIES=65536
CANONICAL_INDEX_MAX_BYTES=2*1024**3
MAX_DEPTH=8
MAX_DESCRIPTOR_BYTES=65536
MAX_MANIFEST_BYTES=4*1024**3
RECOVERY_OWNERS=('FuturesOptionRouting','FuturesRouting','DailyFuturesExit','WorkflowInitialization','WorkflowComposition','WorkflowMarketCondition','WorkflowReservation','WorkflowCompositionFunction','WorkflowSelectionFunction','WorkflowAssessmentFunction','WorkflowRegimeFunction','WorkflowPublication','TradeSessionBar','ItiIngress','TdiResult','IronCondorPosition')
OWNER_KEYS=('Actors:RealtimeMailboxes:Directory','RawFuturesStorage:Directory','ResidentActorPilots:FuturesItiJournalDirectory','MarketData:FuturesEodHistorySpoolPath')+tuple('AppSettings:'+x+'Recovery:Directory'for x in RECOVERY_OWNERS)
OWNER_NAMES=tuple(k.replace(':','_')for k in OWNER_KEYS)

def require(v,message):
    if not v:raise ValueError(message)
def validate_count(maximum):require(type(maximum)is int and 1<=maximum<=MAX_FILES,'Durable original file count outside finite limit')
def safe(path,root):
    path=Path(path);root=Path(root).resolve();require(path.resolve().is_relative_to(root),'Durable path escaped owner')
    info=path.lstat();require(not stat.S_ISLNK(info.st_mode)and not(getattr(info,'st_file_attributes',0)&0x400),'Reparse/symlink durable path forbidden')
    return info

def owner_files(mutable,maximum):
    """Streaming bounded tree walk; never materializes a flat directory listing."""
    validate_count(maximum);mutable=Path(mutable).resolve();ownerroot=mutable/'owners';count=0;directories=0
    if os.path.lexists(ownerroot):
        safe(ownerroot,mutable)
        with os.scandir(ownerroot)as entries:
            owners=0
            for entry in entries:
                owners+=1;require(owners<=len(OWNER_NAMES),'Owner directory count exceeded')
                require(entry.name in OWNER_NAMES and entry.is_dir(follow_symlinks=False),'Unknown owner path; refuse partial full-owner claim')
    def walk(folder,root,depth):
        nonlocal count,directories
        directories+=1;require(directories<=MAX_DIRECTORIES and depth<=MAX_DEPTH,'Durable directory/depth bound exceeded');safe(folder,mutable)
        with os.scandir(folder)as entries:
            for entry in entries:
                path=Path(entry.path);info=safe(path,mutable)
                if stat.S_ISDIR(info.st_mode):yield from walk(path,root,depth+1);continue
                require(stat.S_ISREG(info.st_mode),'Nonregular durable original forbidden')
                name=path.name.lower();require(not re.search(r'(token|password|credential|capability|secret)',name)and path.suffix.lower()not in ['.key','.pem','.pfx'],'Capability-like file forbidden in owner original tree')
                if root.name=='source-releases':require(re.fullmatch(r'[a-f0-9]{32}\.replay-receipts',path.name),'Unrecognized native release file')
                count+=1;require(count<=maximum,'Durable original file count exceeded')
                yield path,path.relative_to(mutable),info
    for root in [*(mutable/'owners'/name for name in OWNER_NAMES),mutable/'es-native-inputs/source-releases']:
        if os.path.lexists(root):yield from walk(root,root,0)
    for name in ['capture-checkpoint.json.pending','consumer-checkpoint.json.pending']:
        path=mutable/'es-native-inputs'/name
        if os.path.lexists(path):
            info=safe(path,mutable);require(stat.S_ISREG(info.st_mode),'Nonregular checkpoint sidecar')
            count+=1;require(count<=maximum,'Durable original file count exceeded');yield path,path.relative_to(mutable),info

def canonical_files(mutable,maximum,work_directory=None):
    """A disposable local index provides deterministic unique order with bounded RAM/disk.
    This SQLite file is qualification-only sorting scratch, never an Application database.
    """
    with tempfile.TemporaryDirectory(prefix='backtesting-owner-index-',dir=work_directory)as scratch:
        with closing(sqlite3.connect(str(Path(scratch)/'canonical.sqlite')))as index:
            index.execute('PRAGMA page_size=4096');index.execute('PRAGMA max_page_count='+str(CANONICAL_INDEX_MAX_BYTES//4096))
            index.execute('PRAGMA cache_size=-1024');index.execute('PRAGMA journal_mode=OFF')
            index.execute('CREATE TABLE files(path TEXT PRIMARY KEY,bytes INTEGER NOT NULL,modified INTEGER NOT NULL) WITHOUT ROWID')
            for path,relative,info in owner_files(mutable,maximum):
                value=relative.as_posix();require(len(value.encode())<=MAX_DESCRIPTOR_BYTES//2,'Durable relative path bound exceeded')
                index.execute('INSERT INTO files VALUES(?,?,?)',(value,info.st_size,info.st_mtime_ns))
            index.commit()
            for relative,size,modified in index.execute('SELECT path,bytes,modified FROM files ORDER BY path'):
                path=Path(relative);yield Path(mutable)/path,path,SimpleNamespace(st_size=size,st_mtime_ns=modified)

def signature(relative,info):
    return (json.dumps(dict(Path=relative.as_posix(),Bytes=info.st_size,ModifiedNs=info.st_mtime_ns),sort_keys=True,separators=(',',':'))+'\n').encode()
def filesystem_allocation_unit(directory):
    path=Path(directory)
    while not path.exists():path=path.parent
    if os.name=='nt':
        import ctypes
        sectors=ctypes.c_ulong();per_sector=ctypes.c_ulong();free=ctypes.c_ulong();total=ctypes.c_ulong()
        require(ctypes.windll.kernel32.GetDiskFreeSpaceW(str(path.resolve().anchor),ctypes.byref(sectors),ctypes.byref(per_sector),ctypes.byref(free),ctypes.byref(total))!=0,'Cannot establish archive allocation unit')
        result=sectors.value*per_sector.value
    else:result=os.statvfs(path).f_frsize
    require(1<=result<=1024**2,'Archive allocation unit outside bounded range');return result

def inventory(mutable,maximum,file_limit,allocation_unit=4096,work_directory=None):
    validate_count(maximum);require(type(allocation_unit)is int and 1<=allocation_unit<=1024**2,'Invalid allocation unit')
    count=total=allocated=0;h=hashlib.sha256();owners={}
    for path,relative,info in canonical_files(mutable,maximum,work_directory):
        require(info.st_size<=file_limit,'Durable per-file byte limit exceeded');count+=1;total+=info.st_size
        allocated+=((info.st_size+allocation_unit-1)//allocation_unit)*allocation_unit+allocation_unit # directory/filename metadata allowance
        h.update(signature(relative,info));owner=relative.parts[1]if relative.parts[0]=='owners'else 'es-native-inputs';owners[owner]=owners.get(owner,0)+1
    absent=[name for name in OWNER_NAMES if not os.path.lexists(Path(mutable)/'owners'/name)]
    return dict(Files=count,LogicalBytes=total,EstimatedAllocatedBytes=allocated,AllocationUnitBytes=allocation_unit,InventorySha256=h.hexdigest(),CountsByOwner=owners,AbsentOwnerDirectories=absent,ManifestMaximumBytes=min(MAX_MANIFEST_BYTES,(count+1)*MAX_DESCRIPTOR_BYTES))

def retain(mutable,destination,maximum,file_limit,expected,copy_file):
    """CreateNew file copies + streaming descriptor ledger, then re-inventory originals."""
    destination=Path(destination);manifest=destination/'durable-original-files.jsonl.partial';h=hashlib.sha256();size=count=total=0;inventory_hash=hashlib.sha256()
    with manifest.open('xb')as out:
        def write(row):
            nonlocal size
            raw=(json.dumps(row,sort_keys=True,separators=(',',':'))+'\n').encode();require(len(raw)<=MAX_DESCRIPTOR_BYTES,'Durable descriptor line bound exceeded')
            size+=len(raw);require(size<=expected['ManifestMaximumBytes'],'Durable descriptor manifest bound exceeded');out.write(raw);h.update(raw)
        for path,relative,info in canonical_files(mutable,maximum,destination.parent):
            inventory_hash.update(signature(relative,info))
            row=copy_file(path,destination/'mutable'/relative,file_limit)
            count+=1;total+=row['Bytes'];write(dict(Kind='OriginalFile',**row))
        require((count,total,inventory_hash.hexdigest())==(expected['Files'],expected['LogicalBytes'],expected['InventorySha256']),'Durable original inventory changed during copy')
        write(dict(Kind='End',Files=count,OriginalBytes=total,InventorySha256=inventory_hash.hexdigest()))
        out.flush();os.fsync(out.fileno())
    after=inventory(mutable,maximum,file_limit,expected['AllocationUnitBytes'],destination.parent);require(after==expected,'Durable original inventory changed after copy')
    verify_manifest(manifest,mutable,destination,expected,size,h.hexdigest())
    final=manifest.with_suffix('');manifest.rename(final)
    return dict(Path=str(final),Bytes=size,Sha256=h.hexdigest(),Files=count,OriginalBytes=total,Inventory=expected,EveryOriginalAndCopyHashVerified=True,EOFVerified=True,Complete=True)

def verify_manifest(manifest,mutable,destination,expected,expected_bytes,expected_sha):
    """Rehash exact manifest bytes, enforce canonical unique paths and rehash every original/copy."""
    parsed=total=verified_bytes=0;footer=False;verified_hash=hashlib.sha256();previous=None
    mutable=Path(mutable);destination=Path(destination)
    def digest(path):
        sha=hashlib.sha256();n=0
        with Path(path).open('rb')as stream:
            while chunk:=stream.read(1024**2):n+=len(chunk);sha.update(chunk)
        return n,sha.hexdigest()
    with Path(manifest).open('rb')as stream:
        while line:=stream.readline(MAX_DESCRIPTOR_BYTES+1):
            require(len(line)<=MAX_DESCRIPTOR_BYTES and line.endswith(b'\n')and not footer,'Truncated/extra durable descriptor')
            verified_hash.update(line);verified_bytes+=len(line);require(verified_bytes<=expected_bytes,'Durable manifest expansion bound')
            row=json.loads(line)
            if row['Kind']=='End':
                require(row['Files']==expected['Files']and parsed==expected['Files']and row['OriginalBytes']==total==expected['LogicalBytes']and row['InventorySha256']==expected['InventorySha256'],'Durable manifest EOF differs');footer=True
            else:
                require(row['Kind']=='OriginalFile','Unexpected durable descriptor');parsed+=1;require(parsed<=expected['Files'],'Durable descriptor count exceeds bound')
                current=Path(row['Source']).relative_to(mutable).as_posix();require(previous is None or previous<current,'Duplicate or reordered durable descriptor');previous=current
                require(Path(row['Copy'])==destination/'mutable'/current,'Durable descriptor copy path differs')
                safe(row['Source'],mutable);safe(row['Copy'],destination)
                require(digest(row['Source'])==digest(row['Copy'])==(row['Bytes'],row['Sha256']),'Durable original/copy digest differs');total+=row['Bytes']
    require(footer,'Durable manifest missing EOF');require((verified_bytes,verified_hash.hexdigest())==(expected_bytes,expected_sha),'Durable manifest bytes/hash changed during verification')
    return dict(Files=parsed,Bytes=verified_bytes,Sha256=verified_hash.hexdigest(),EOFVerified=True)
