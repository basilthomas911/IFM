"""Supported joined full-day evidence preservation; no lifecycle or repairs.
Run only after actual successful joined completion. Exact JSONL bytes are streamed with explicit gzip or XZ compression,
not materialized. This exports scoped PG business evidence, not a database backup.
"""
import argparse,base64,gzip,hashlib,lzma,importlib.util,json,os,re,shutil,subprocess,threading,time,uuid
from pathlib import Path
SCRIPT_DIRECTORY=Path(__file__).resolve().parent
s=importlib.util.spec_from_file_location('backtesting_originals_validation',SCRIPT_DIRECTORY/'BacktestingOriginalsValidation.py')
C=importlib.util.module_from_spec(s);s.loader.exec_module(C)
s=importlib.util.spec_from_file_location('backtesting_durable_originals',SCRIPT_DIRECTORY/'BacktestingDurableOriginals.py')
D=importlib.util.module_from_spec(s);s.loader.exec_module(D)
GIB=1024**3
MAX_SOURCES=4194304
require=C.require

def budgets(plain=4*GIB,compressed=2*GIB,originals=12*GIB,file=8*GIB,reserve=8*GIB,line=32*1024**2):
    values=dict(plain=plain,compressed=compressed,originals=originals,file=file,reserve=reserve,line=line)
    for key,maximum in dict(plain=256*GIB,compressed=128*GIB,originals=32*GIB,file=16*GIB,reserve=64*GIB,line=32*1024**2).items():
        require(type(values[key])is int and 0<values[key]<=maximum,'Invalid explicit '+key+' budget')
    require(file<=originals,'Per-file budget exceeds total originals budget');return values

def hashed_copy(source,destination,limit,expected=None):
    before=source.stat();require(before.st_size<=limit,'Original file budget exceeded')
    destination.parent.mkdir(parents=True,exist_ok=True);digest=hashlib.sha256();size=0
    with source.open('rb')as src,destination.open('xb')as out:
        while block:=src.read(1024**2):
            size+=len(block);require(size<=limit,'Original file grew beyond budget');out.write(block);digest.update(block)
        out.flush();os.fsync(out.fileno())
    require((source.stat().st_size,source.stat().st_mtime_ns)==(before.st_size,before.st_mtime_ns),'Original changed during copy')
    actual=(size,digest.hexdigest())
    with destination.open('rb')as copied:
        h=hashlib.sha256()
        while block:=copied.read(1024**2):h.update(block)
    require(h.hexdigest()==actual[1],'Copied bytes differ')
    if expected:require(actual==expected,'Original descriptor differs')
    return dict(Source=str(source),Copy=str(destination),Bytes=size,Sha256=actual[1])

class BoundedWriter:
    def __init__(self,file,maximum):self.file=file;self.maximum=maximum;self.size=0;self.digest=hashlib.sha256()
    def write(self,data):
        require(self.size+len(data)<=self.maximum,'Compressed PG byte budget exceeded')
        written=self.file.write(data);require(written==len(data),'Short compressed write');self.size+=written;self.digest.update(data);return written
    def flush(self):self.file.flush()

COUNTS={'OriginalSource':'SourceCount','OriginalCommand':'CommandCount','ExactCurrentProjectorState':'ProjectorStateCount','OriginalOutbox':'OutboxCount','OriginalFinancialJournal':'JournalCount','OriginalFinancialBalances':'BalanceCount','OriginalCapacity':'CapacityCount'}

class Validator:
    def __init__(self,target,expected,fence):
        require(type(expected)is int and 0<expected<=MAX_SOURCES,'Declared joined SourcesInspected out of range')
        require(type(fence)is int and fence>0,'Invalid source fence')
        self.target=target;self.expected=expected;self.fence=fence;self.bounds=None;self.footer=False;self.previous=0
        self.counts={k:0 for k in COUNTS};self.bytes={k:0 for k in ['OriginalSource','OriginalCommand','OriginalOutbox']}
        self.last_kind=-1;self.order=list(COUNTS)
    def row(self,row):
        kind=row.get('Kind');require(not self.footer,'Rows after final snapshot sentinel')
        if kind=='Bounds':
            require(self.bounds is None,'Duplicate snapshot header')
            require(row['Database']==self.target['PostgresDatabase']and row['Role']==self.target['RuntimePrincipal'],'Wrong actual database/runtime principal')
            require(row['SourceFence']==self.fence and row['SourceCount']==self.expected,'Actual source count/fence differs from joined audit')
            for k,key in COUNTS.items():
                n=row[key];limit=self.expected if k=='OriginalSource'else 2*MAX_SOURCES if k in ['OriginalCommand','ExactCurrentProjectorState','OriginalOutbox']else 1048576
                require(type(n)is int and 0<=n<=limit,'Actual scoped row bound exceeded')
            self.bounds=row;return
        require(self.bounds is not None,'Missing initial snapshot header')
        if kind=='End':
            require(row['SourceFence']==self.fence,'Final source fence differs')
            for k,key in COUNTS.items():require(self.counts[k]==self.bounds[key],'Truncated or extra '+k+' rows')
            for k,key in [('OriginalSource','SourcePayloadBytes'),('OriginalCommand','CommandPayloadBytes'),('OriginalOutbox','OutboxPayloadBytes')]:require(self.bytes[k]==self.bounds[key],'Payload aggregate differs')
            self.footer=True;return
        require(kind in COUNTS,'Unexpected evidence row kind')
        index=self.order.index(kind);require(index>=self.last_kind,'Evidence sections reordered');self.last_kind=index
        self.counts[kind]+=1;require(self.counts[kind]<=self.bounds[COUNTS[kind]],'Extra evidence rows')
        if kind=='OriginalSource':
            identity=row['EventId'];require(type(identity)is int and self.previous<identity<=self.fence,'Source ID order/fence differs');self.previous=identity
        if kind in self.bytes:
            encoded=row['PayloadBase64']
            if encoded is None:
                require(kind=='OriginalCommand'and row['PayloadBytes']is None and row['PayloadSha256']is None,'Missing original payload')
            else:
                raw=base64.b64decode(''.join(encoded.split()),validate=True)
                require(len(raw)==row['PayloadBytes']and C.sha(raw)==row['PayloadSha256'],'Original payload hash/length differs')
                if kind=='OriginalCommand'and row.get('StoredPayloadSha256')is not None:require(row['StoredPayloadSha256']==C.sha(raw),'Stored command payload hash differs')
                self.bytes[kind]+=len(raw)
    def complete(self):require(self.bounds is not None and self.footer,'Incomplete snapshot: final sentinel absent')

CHUNK_BYTES=1024**2
XZ_DICTIONARY_BYTES=4*1024**2
XZ_DECODER_MEMORY_BYTES=64*1024**2

def compression_metadata(compression):
    require(compression in ['gzip','xz'],'Unsupported compression format')
    if compression=='xz':
        return dict(Format='xz',Algorithm='LZMA2',Preset=1,DictionaryBytes=XZ_DICTIONARY_BYTES,Check='CRC64',DecoderMemoryLimitBytes=XZ_DECODER_MEMORY_BYTES,InputChunkBytes=CHUNK_BYTES,MaximumDecodedChunkBytes=CHUNK_BYTES)
    return dict(Format='gzip',CompressionLevel=9,WindowBytes=32768,HeaderMtime=0,InputChunkBytes=CHUNK_BYTES,MaximumDecodedChunkBytes=CHUNK_BYTES)

def verify_compressed(path,compression,budget,plain_bytes,plain_sha,packed_bytes=None,packed_sha=None,decoder_memory=XZ_DECODER_MEMORY_BYTES):
    compression_metadata(compression)
    require(type(decoder_memory)is int and 0<decoder_memory<=XZ_DECODER_MEMORY_BYTES,'XZ decoder memory limit outside fixed maximum')
    compressed_hash=hashlib.sha256();compressed_size=0
    with path.open('rb')as persisted:
        while block:=persisted.read(CHUNK_BYTES):
            compressed_size+=len(block);require(compressed_size<=budget['compressed'],'Persisted compressed bound exceeded');compressed_hash.update(block)
    if packed_bytes is not None:require(compressed_size==packed_bytes,'Persisted compressed bytes differ')
    if packed_sha is not None:require(compressed_hash.hexdigest()==packed_sha,'Persisted compressed hash differs')
    h=hashlib.sha256();size=0
    def consume(block):
        nonlocal size
        require(len(block)<=CHUNK_BYTES,'Decoded chunk bound exceeded')
        size+=len(block);require(size<=budget['plain']and size<=plain_bytes,'Decoded expansion bound exceeded');h.update(block)
    if compression=='gzip':
        with gzip.open(path,'rb')as decoded:
            while block:=decoded.read(CHUNK_BYTES):consume(block)
    else:
        decoder=lzma.LZMADecompressor(format=lzma.FORMAT_XZ,memlimit=decoder_memory)
        with path.open('rb')as encoded:
            while block:=encoded.read(CHUNK_BYTES):
                require(not decoder.eof,'Trailing data after XZ stream')
                consume(decoder.decompress(block,max_length=CHUNK_BYTES))
                while not decoder.eof and not decoder.needs_input:
                    decoded=decoder.decompress(b'',max_length=CHUNK_BYTES);consume(decoded)
                    require(decoded or decoder.eof or decoder.needs_input,'XZ decoder made no progress')
                if decoder.eof:require(not decoder.unused_data,'Trailing data after XZ stream')
        require(decoder.eof,'Truncated XZ stream/footer')
    require((size,h.hexdigest())==(plain_bytes,plain_sha),'Compression roundtrip differs')
    return dict(VerifiedPlainBytes=size,VerifiedPlainSha256=h.hexdigest(),VerifiedCompressedBytes=compressed_size,VerifiedCompressedSha256=compressed_hash.hexdigest())

def stream_export(stream,path,target,expected,fence,budget,compression='gzip'):
    metadata=compression_metadata(compression)
    validator=Validator(target,expected,fence);digest=hashlib.sha256();size=0
    with path.open('xb')as file:
        sink=BoundedWriter(file,budget['compressed'])
        if compression=='gzip':
            encoder=gzip.GzipFile(filename='',mode='wb',fileobj=sink,mtime=0)
        else:
            encoder=lzma.LZMAFile(sink,'wb',format=lzma.FORMAT_XZ,check=lzma.CHECK_CRC64,filters=[{'id':lzma.FILTER_LZMA2,'preset':1,'dict_size':XZ_DICTIONARY_BYTES}])
        with encoder as compressed:
            while True:
                line=stream.readline(budget['line']+1)
                if not line:break
                require(len(line)<=budget['line']and line.endswith(b'\n'),'Truncated or oversized JSONL record')
                size+=len(line);require(size<=budget['plain'],'Uncompressed PG byte budget exceeded')
                validator.row(json.loads(line));digest.update(line);compressed.write(line)
            validator.complete()
        file.flush();os.fsync(file.fileno())
        result=dict(Counts=validator.counts,PayloadBytes=validator.bytes,UncompressedBytes=size,UncompressedSha256=digest.hexdigest(),CompressedBytes=sink.size,CompressedSha256=sink.digest.hexdigest(),Compression=metadata)
    verify_compressed(path,compression,budget,size,digest.hexdigest(),result['CompressedBytes'],result['CompressedSha256'])
    return result

def sql_for(fence,book,fund,portfolio,statement_seconds=120):
    require(type(statement_seconds)is int and 1<=statement_seconds<21600,'Invalid SQL statement timeout')
    scoped={'OriginalSource':('event_log','eventversion<='+str(fence)), 'OriginalCommand':('command_log',f'commandid IN (SELECT commandid FROM event_log WHERE eventversion<={fence})'), 'ExactCurrentProjectorState':('event_projector_state','eventid<='+str(fence)), 'OriginalOutbox':('event_projector_outbox','eventid<='+str(fence)), 'OriginalFinancialJournal':('portfolio_financial.ledger_journal','book_id='+str(book)), 'OriginalFinancialBalances':('portfolio_financial.ledger_account_balance',f'book_id={book} AND fund_id={fund}'), 'OriginalCapacity':('portfolio_financial.capacity_usage','portfolio_id='+str(portfolio))}
    fields=["'Kind','Bounds'","'Database',current_database()","'Role',current_user",f"'SourceFence',{fence}"]
    for kind,(table,where)in scoped.items():fields.append(f"'{COUNTS[kind]}',(SELECT count(*) FROM {table} WHERE {where})")
    for kind,key,payload in [('OriginalSource','SourcePayloadBytes','eventpayload'),('OriginalCommand','CommandPayloadBytes','commandpayload'),('OriginalOutbox','OutboxPayloadBytes','eventpayload')]:
        table,where=scoped[kind];fields.append(f"'{key}',(SELECT coalesce(sum(octet_length({payload})),0) FROM {table} WHERE {where})")
    queries=['SELECT json_build_object('+','.join(fields)+')::text']
    queries.append(f"SELECT json_build_object('Kind','OriginalSource','EventId',e.eventversion,'Original',to_jsonb(e)-'eventpayload','EventName',n.eventname,'EventTypeName',n.eventtypename,'OwnerStream',s.eventstream,'PayloadBytes',octet_length(e.eventpayload),'PayloadSha256',encode(sha256(e.eventpayload),'hex'),'PayloadBase64',encode(e.eventpayload,'base64'))::text FROM event_log e LEFT JOIN event_name_id n USING(eventnameid) LEFT JOIN event_stream_id s USING(eventstreamid) WHERE e.eventversion<={fence} ORDER BY e.eventversion LIMIT {MAX_SOURCES+1}")
    queries.append(f"SELECT json_build_object('Kind','OriginalCommand','Original',to_jsonb(c)-'commandpayload'-'commandpayloadsha256','PayloadBytes',octet_length(commandpayload),'PayloadSha256',encode(sha256(commandpayload),'hex'),'StoredPayloadSha256',encode(commandpayloadsha256,'hex'),'PayloadBase64',encode(commandpayload,'base64'))::text FROM command_log c WHERE {scoped['OriginalCommand'][1]} ORDER BY commandid LIMIT {2*MAX_SOURCES+1}")
    for kind in list(COUNTS)[2:]:
        table,where=scoped[kind];limit=2*MAX_SOURCES if kind in ['ExactCurrentProjectorState','OriginalOutbox']else 1048576
        payload=",'PayloadBytes',octet_length(t.eventpayload),'PayloadSha256',encode(sha256(t.eventpayload),'hex'),'PayloadBase64',encode(t.eventpayload,'base64')"if kind=='OriginalOutbox'else ''
        original="to_jsonb(t)-'eventpayload'"if payload else 'to_jsonb(t)'
        order={'ExactCurrentProjectorState':'eventid,projectorname','OriginalOutbox':'eventid,projectorname,effectkind','OriginalFinancialJournal':'journal_id','OriginalFinancialBalances':'account_id','OriginalCapacity':'scope_kind,scope_key,measure,unit'}[kind]
        queries.append(f"SELECT json_build_object('Kind','{kind}','Original',{original}{payload})::text FROM {table} t WHERE {where} ORDER BY {order} LIMIT {limit+1}")
    queries.append(f"SELECT json_build_object('Kind','End','SourceFence',{fence})::text")
    return f"BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;SET LOCAL statement_timeout='{statement_seconds*1000}';SET LOCAL lock_timeout='1500';"+';'.join(queries)+';COMMIT;'

def owned_context(inv,mutable,accepted,resources):
    raw=C.read(inv['TargetManifestPath']);manifest=json.loads(raw);config=json.loads(C.read(C.STATE/'launcher/host-config.json'));credentials=json.loads(C.read(config['CredentialsPath']))
    target=resources.validate_manifest(manifest,credentials['instance']);digest=C.sha(raw)
    require(target['RunId']==accepted['runid']and target['Generation']==accepted['generation']and digest==accepted['targetregistrysha256'],'Owned target differs')
    require(target['PostgresDatabase']=='ifm_backtest_'+mutable.name and target['RuntimePrincipal']=='ifm_bt_rt_'+mutable.name,'Restricted owned DB scope differs')
    metadata=json.loads(C.read(inv['GenerationMetadataPath']))
    require(json.loads(metadata['Owner'])==dict(Instance=credentials['instance'],RunId=target['RunId'],Generation=target['Generation'],TargetSha256=digest),'Runtime role ownership differs')
    actual=json.loads(subprocess.run(['docker','inspect','ifm-backtest-postgres'],capture_output=True,text=True,check=True,timeout=15).stdout)[0]
    require(actual['Id']==manifest['Containers']['ifm-backtest-postgres'],'Container identity differs')
    return target,metadata

def capture_pg(inv,mutable,accepted,output,destination,resources,budget,deadline,statement_seconds=120,compression='gzip'):
    validate_deadlines(deadline,statement_seconds);compression_metadata(compression)
    target,metadata=owned_context(inv,mutable,accepted,resources)
    required=output['results']['requiredprojections'];expected=required['sourcesinspected'];fence=required['sourcefence'];Validator(target,expected,fence)
    financial=json.loads(C.read(mutable/'resolved-financial-input.json'))['Baseline'];ids=[financial['Ledger']['Book']['BookId'],financial['Fund']['FundId'],financial['Portfolio']['PortfolioId']]
    require(all(type(x)is int and x>0 for x in ids),'Financial owner scope invalid');sql=sql_for(fence,*ids,statement_seconds=statement_seconds)
    env=dict(os.environ);env['PGPASSWORD']=metadata['Secrets']['pg']
    args=['docker','exec','-i','-e','PGPASSWORD','ifm-backtest-postgres','psql','-X','-q','-v','ON_ERROR_STOP=1','-U',target['RuntimePrincipal'],'-d',target['PostgresDatabase'],'-At']
    extension='gz'if compression=='gzip'else 'xz'
    partial=destination/('owned-pg-original.jsonl.'+extension+'.partial');expired=threading.Event()
    with (destination/'owned-pg.stderr.partial').open('xb')as errors:
        process=subprocess.Popen(args,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=errors,env=env)
        stop=threading.Event()
        def watch():
            until=time.monotonic()+deadline
            while not stop.wait(0.1):
                if time.monotonic()>until or errors.tell()>1024**2:
                    expired.set()
                    if process.poll()is None:process.kill()
                    return
        timer=threading.Thread(target=watch,daemon=True);timer.start()
        try:
            process.stdin.write(sql.encode());process.stdin.close()
            result=stream_export(process.stdout,partial,target,expected,fence,budget,compression)
            code=process.wait(timeout=5);require(not expired.is_set()and code==0,'Readonly export process failed or deadline expired')
        finally:
            stop.set();timer.join(timeout=2)
            if process.poll()is None:process.kill()
            process.wait(timeout=10);process.stdout.close()
    final=partial.with_suffix('');partial.rename(final)
    return dict(**result,Path=str(final),SourceFence=fence,SqlSha256=C.sha(sql.encode()),ReadOnlyRepeatableRead=True,ExactCountsAndPayloadsVerified=True,DatabaseWrites=False,CommandScope='Original command rows referenced by fenced source events; not unrelated command history',StatementTimeoutSeconds=statement_seconds,PhysicalDeadlineSeconds=deadline)

def original_paths(report_path,raw,accepted,output,inv,mutable,control):
    paths=[]
    names=['worker-execution.json','worker-execution.json.startup.log','worker-execution.json.startup-status.json','market-data-process.json','emulator-ledger.json','readiness-evidence.json','resolved-financial-input.json','financial-authority-maintenance.json','subscription-reconciliation-original.json','required-projection-reconciliation-original.json','completion-evidence.json']
    if (mutable/'single-actor-original-evidence.json').is_file():names.append('single-actor-original-evidence.json')
    for optional in ['history-reuse.json','fresh-trading-state.json','execution-monitor-work.json','replay-intake-timings.json','morning-bear-entry-original.json','afternoon-entry-original.json','workflow-ui-proof.json','ui-display-proof.json']:
        if (mutable/optional).is_file():names.append(optional)
    for name in names:paths.append((mutable/name,Path('mutable')/name,None))
    for name in ['completed.json','ready.json']:paths.append((control/name,Path('controller')/name,None))
    logs=sorted((mutable/'logs').glob('ifm-apiserver-*.log'));require(1<=len(logs)<=32,'Actor log file count invalid')
    for p in logs:paths.append((C.inside(p,mutable),Path('mutable/logs')/p.name,None))
    native=mutable/'es-native-inputs';wals=sorted(native.glob('*.wal'));require(1<=len(wals)<=256,'Native journal file count invalid')
    for p in wals:paths.append((C.inside(p,mutable),Path('mutable/es-native-inputs')/p.name,None))
    for name in ['capture-checkpoint.json','consumer-checkpoint.json','journal.id']:paths.append((native/name,Path('mutable/es-native-inputs')/name,None))
    for field,folder in [('chartarchive','readonly-charts'),('resultsarchive','readonly-results')]:
        item=output['completion'][field];p=C.inside(item['path'],mutable/folder)
        require(type(item['bytes'])is int and item['bytes']>0 and re.fullmatch('[0-9a-f]{64}',item['sha256']),'Invalid original descriptor')
        paths.append((p,Path('mutable')/folder/p.name,(item['bytes'],item['sha256'])))
        if field=='resultsarchive':
            data=C.lower(json.loads(C.read(p,32*1024**2)));scope=data['scope']
            require(scope['isterminal']is True and scope['revision']==item['revision']and all(scope[k]==accepted[k]for k in ['runid','generation','requestsha256','targetregistrysha256']),'Final Results scope differs')
            paths.extend([(mutable/folder/'current.json',Path('mutable')/folder/'current.json',None),(control/'results'/(item['revision']+'.json'),Path('controller/results')/(item['revision']+'.json'),(item['bytes'],item['sha256'])),(control/'results/current.json',Path('controller/results/current.json'),None)])
    paths.append((report_path,Path('standard-driver-report.json'),(len(raw),C.sha(raw))))
    # Immutable authored source/preset configuration, never invocation/runtime secrets.
    require(all(key in inv for key in ['SourceManifestPath','StrategyPresetPath']),'Immutable source/preset references missing')
    for key in ['SourceManifestPath','StrategyPresetPath']:
        if key in inv:
            p=C.inside(inv[key],C.STATE);require(p.suffix.lower()=='.json','Immutable configuration must be JSON');expected_hash=output['_source_manifest_sha256']if key=='SourceManifestPath'else output['_strategy_preset_sha256'];paths.append((p,Path('immutable')/(key+'.json'),(p.stat().st_size,expected_hash)))
            if key=='StrategyPresetPath':
                fixture=json.loads(C.read(p,1024**2)).get('PreparedHistoryFixture')
                if fixture is not None:
                    original=C.inside(fixture['Path'],C.STATE/'prepared-history')
                    require(type(fixture['Bytes'])is int and 0<fixture['Bytes']<=32*1024**2 and re.fullmatch('[0-9a-f]{64}',fixture['Sha256']),'Invalid prepared history descriptor')
                    paths.append((original,Path('immutable/prepared-history-fixture.json'),(fixture['Bytes'],fixture['Sha256'])))
                vx=json.loads(C.read(p,1024**2)).get('VxMarketHistory')
                if vx is not None:
                    original=C.inside(vx['Path'],C.STATE/'qualification')
                    require(type(vx['Bytes'])is int and 0<vx['Bytes']<=1024**2 and re.fullmatch('[0-9a-f]{64}',vx['Sha256']),'Invalid frozen VX descriptor')
                    paths.append((original,Path('immutable/vx-market-history.json'),(vx['Bytes'],vx['Sha256'])))
    require(len(paths)<=384 and all(p.is_file()for p,_,_ in paths),'Required original missing/file count exceeded');return paths

def validate_deadlines(deadline,statement_seconds):
    require(type(deadline)is int and 30<=deadline<=21600,'Physical deadline must be30..21600 seconds')
    require(type(statement_seconds)is int and 1<=statement_seconds<deadline,'SQL statement deadline must be positive and strictly below physical deadline')

def validated_archive_root(root):
    result=Path(root).resolve()
    require(result in [C.STATE/'qualification',Path('C:/repos/IFM/.test-results/backtesting-originals').resolve()],'Archive root must be an exact explicitly allowed evidence root')
    return result

def validate_timing_scope(scope,accepted,source_sha,preset_sha):
    require(all(scope.get(k)==accepted[k]for k in ['runid','generation','requestsha256','targetregistrysha256'])
        and scope.get('sourcemanifestsha256')==source_sha and scope.get('strategypresetsha256')==preset_sha,'Timing scope differs')

def archive(report_path,expected_run,destination,budget,deadline=1800,statement_seconds=120,archive_root=None,compression='gzip',include_owned_durable_journals=False,maximum_durable_files=384):
    validate_deadlines(deadline,statement_seconds);compression_metadata(compression)
    require(type(include_owned_durable_journals)is bool,'Invalid durable owner mode');D.validate_count(maximum_durable_files)
    root=validated_archive_root(archive_root if archive_root is not None else C.STATE/'qualification')
    report_path=C.inside(report_path,C.STATE/'qualification');destination=C.inside(destination,root);require(destination!=root and not destination.exists(),'CreateNew child output required')
    raw,report,accepted,output,inv,mutable,control,resources=C.validate(report_path,expected_run)
    expected=output['results']['requiredprojections']['sourcesinspected'];Validator({},expected,output['results']['requiredprojections']['sourcefence'])
    output=dict(output,_source_manifest_sha256=report['input']['sourcemanifestsha256'],_strategy_preset_sha256=report['input']['strategypresetsha256'])
    paths=original_paths(report_path,raw,accepted,output,inv,mutable,control)
    if include_owned_durable_journals:
        completion=json.loads(C.read(mutable/'completion-evidence.json'))
        for name,key in [('replay-stage-timings.json','StageTimings'),('replay-owner-meter-timings.json','OwnerMeterTimings')]:
            desc=C.lower(completion.get('Performance',{}).get(key)or{})
            if desc.get('availability')=='Ready':
                p=C.inside(desc['path'],mutable);require(p==mutable/name,'Foreign original timing artifact')
                scope=C.lower(json.loads(C.read(p))['Scope']);validate_timing_scope(scope,accepted,report['input']['sourcemanifestsha256'],report['input']['strategypresetsha256'])
                paths.append((p,Path('mutable')/name,(p.stat().st_size,desc['sha256'])))
    base_total=sum(p.stat().st_size for p,_,_ in paths)
    scratch_parent=destination.parent
    while not scratch_parent.exists():scratch_parent=scratch_parent.parent
    if include_owned_durable_journals:
        require(shutil.disk_usage(scratch_parent).free>=D.CANONICAL_INDEX_MAX_BYTES+budget['reserve'],'Insufficient free space before canonical owner index + reserve')
    durable=D.inventory(mutable,maximum_durable_files,budget['file'],D.filesystem_allocation_unit(scratch_parent),scratch_parent)if include_owned_durable_journals else None
    total=base_total+(durable['LogicalBytes']if durable else 0)
    require(total<=budget['originals']and all(p.stat().st_size<=budget['file']for p,_,_ in paths),'Declared original file budget insufficient')
    existing=destination.parent
    while not existing.exists():existing=existing.parent
    free=shutil.disk_usage(existing).free
    required_disk=base_total+budget['compressed']+budget['reserve']+(durable['EstimatedAllocatedBytes']+durable['ManifestMaximumBytes']+D.CANONICAL_INDEX_MAX_BYTES if durable else 0)
    require(free>=required_disk,'Insufficient free space for exact originals + owner allocation + manifest + maximum compressed export + reserve')
    # Execution-price witnesses must be retained; no reconstructed quote execution.
    ledger=C.lower(json.loads(C.read(mutable/'emulator-ledger.json',32*1024**2)));matches=ledger.get('matchreceipts',[])
    require(matches and all(m['filledunits']>0 and m['quotes']for m in matches),'Authentic emulator execution witnesses missing')
    destination.parent.mkdir(parents=True,exist_ok=True);destination.mkdir()
    try:
        files=[hashed_copy(p,destination/relative,budget['file'],declared)for p,relative,declared in paths]
        durable_proof=D.retain(mutable,destination,maximum_durable_files,budget['file'],durable,hashed_copy)if durable else None
        pg=capture_pg(inv,mutable,accepted,output,destination,resources,budget,deadline,statement_seconds,compression)
        proof=dict(Version=4 if include_owned_durable_journals else 3,OperationalOwnerCoverage='AllRegularFilesInExplicitRunOwnedRoots'if include_owned_durable_journals else 'NotCaptured_SelectedFilesAndPostgresOnly',DurableOriginals=durable_proof,MaximumDurableFiles=maximum_durable_files,RequiredDiskHeadroomBytes=required_disk,Compression=compression_metadata(compression),ArchiveRoot=str(root),StatementTimeoutSeconds=statement_seconds,PhysicalDeadlineSeconds=deadline,Scope='JoinedCompletedFullDayCapableOriginalBusinessEvidence_NotFullDatabaseBackup',RunId=accepted['runid'],Generation=accepted['generation'],RequestSha256=accepted['requestsha256'],TargetRegistrySha256=accepted['targetregistrysha256'],SourcesInspected=expected,MaximumSupportedSources=MAX_SOURCES,Budgets=budget,FreeBytesBefore=free,OriginalFilesBytes=total,Files=files,OwnedPostgres=pg,EmulatorMatchReceiptCount=len(matches),ImmutableSourceManifestSha256=report['input']['sourcemanifestsha256'],ImmutableStrategyPresetSha256=report['input']['strategypresetsha256'],ScyllaRawProjectionArchived=False,ScyllaDisposition='Reconstructible market projection cache not copied; no stored-row parity claim. Immutable original market archive/config identities and actual ledger execution witnesses are distinct retained evidence.',OriginalMarketArchivesCopied=False,CredentialsOrCapabilitiesCopied=False,PublicLifecycleActions=False,OriginalDriverResult=report['result'],FullDayAcceptanceClaim=False,AllCopiesByteIdentical=True)
        with (destination/'original-artifacts-proof.json').open('x',encoding='utf8')as out:json.dump(proof,out,indent=2)
        return proof
    except BaseException as error:
        with (destination/'preservation-failed.partial.json').open('x',encoding='utf8')as out:json.dump(dict(Complete=False,RunId=accepted['runid'],ErrorType=type(error).__name__,Reason=str(error)[:1000],PartialEvidenceRetained=True,ResetSafe=False,PublicLifecycleActions=False),out,indent=2)
        raise

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--report',type=Path,required=True);parser.add_argument('--expected-run',required=True);parser.add_argument('--output-directory',type=Path,required=True)
    for name,default in [('plain',4*GIB),('compressed',2*GIB),('originals',12*GIB),('file',8*GIB),('reserve',8*GIB),('line',32*1024**2)]:parser.add_argument('--maximum-'+name+'-bytes'if name!='reserve'else '--reserve-free-bytes',dest=name,type=int,default=default)
    parser.add_argument('--include-owned-durable-journals',action='store_true');parser.add_argument('--maximum-durable-files',type=int,default=384)
    parser.add_argument('--compression',choices=['gzip','xz'],default='gzip');parser.add_argument('--physical-deadline-seconds',type=int,default=1800);parser.add_argument('--statement-timeout-seconds',type=int,default=120);parser.add_argument('--archive-root',type=Path,default=C.STATE/'qualification');a=parser.parse_args();b=budgets(**{k:getattr(a,k)for k in ['plain','compressed','originals','file','reserve','line']})
    result=archive(a.report,a.expected_run,a.output_directory,b,a.physical_deadline_seconds,a.statement_timeout_seconds,a.archive_root,a.compression,a.include_owned_durable_journals,a.maximum_durable_files);print(json.dumps(dict(RunId=result['RunId'],OriginalFilesBytes=result['OriginalFilesBytes'],SourcesInspected=result['SourcesInspected'],Complete=True,PublicLifecycleActions=False)))
