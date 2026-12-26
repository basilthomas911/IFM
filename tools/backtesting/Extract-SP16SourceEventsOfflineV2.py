from pathlib import Path
import json,hashlib,base64,subprocess,threading,datetime
r=Path.cwd();component=r/'.artifacts/w04/private/components/sp16-source-journal-0f0b47097f3646808caf3f568bd37056';out=r/'.artifacts/sp16/native-journal-offline-verifier-v2-data-attempt2';out.mkdir();restore=r/'.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin/pg_restore.exe'
def pin(p):p=Path(p).resolve();h=hashlib.sha256();
# Exact retained actual artifacts; never query a database.
def sha(p):
 h=hashlib.sha256()
 with Path(p).open('rb')as f:
  while b:=f.read(1048576):h.update(b)
 return h.hexdigest()
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Length=p.stat().st_size,Sha256=sha(p))
operation_path=next(component.rglob('actual-source-journal.json'));operation=json.loads(operation_path.read_text());events={e['StreamVersion']:e for e in operation['After']['Events']};manifest_path=next(component.rglob('complete-postgres-original.manifest.json'));archive=json.loads(manifest_path.read_text());archive_path=Path(archive['Path']);assert sha(archive_path)==archive['Sha256'] and archive_path.stat().st_size==archive['Bytes'];original_pin=pin(archive_path)
argv=[str(restore),'--exit-on-error','--data-only','--schema=public','--table=event_log','--file=-',str(archive_path)];p=subprocess.Popen(argv,stdout=subprocess.PIPE,stderr=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW);timed=[]
def stop():
 if p.poll()is None:timed.append(True);p.kill()
timer=threading.Timer(30,stop);timer.start();errors=[];thread=threading.Thread(target=lambda:errors.append(p.stderr.read(131073)),daemon=True);thread.start();output=out/'original-event-envelopes.jsonl';inside=False;columns=None;seen=set();count=0;total=0;decoded=0;copyhash=hashlib.sha256()
try:
 with output.open('xb')as file:
  while True:
   line=p.stdout.readline(8388609)
   if not line:break
   total+=len(line);assert total<=536870912 and len(line)<=8388608
   if line.startswith(b'COPY public.event_log ('):
    assert columns is None;columns=line.split(b'(',1)[1].split(b')',1)[0].decode().split(', ');inside=True;continue
   if inside and line.rstrip(b'\r\n')==b'\\.':inside=False;continue
   if not inside:continue
   copyhash.update(line);parts=line.rstrip(b'\r\n').split(b'\t');assert len(parts)==len(columns);row=dict(zip(columns,parts,strict=True));version=int(row['eventversion']);stream=int(row['streamversion']);assert stream in events and stream not in seen;seen.add(stream);expected=events[stream];assert version==expected['EventVersion'];encoded=row['eventpayload'];assert encoded.startswith(b'\\\\x');payload=bytes.fromhex(encoded[3:].decode());decoded+=len(payload);assert 0<len(payload)<=4194304 and decoded<=134217728 and hashlib.sha256(payload).hexdigest()==expected['PayloadSha256'];count+=1;assert count<=4096
   value=dict(Schema='IFM.SP16.OriginalArchivedSourceEvent.v1',EventVersion=version,StreamVersion=stream,Id=expected['Id'],EventType=expected['EventType'],CommandId=row['commandid'].decode(),PayloadSha256=expected['PayloadSha256'],PayloadBase64=base64.b64encode(payload).decode(),OriginalCopyRowSha256=hashlib.sha256(line).hexdigest());file.write(json.dumps(value,separators=(',',':')).encode()+b'\n')
  file.flush()
finally:timer.cancel();p.wait(timeout=5);thread.join(timeout=5)
assert p.returncode==0 and not timed and not thread.is_alive() and errors==[b''] and count==len(events)==3413 and not inside and seen==set(events) and pin(archive_path)==original_pin
receipt=dict(Schema='IFM.SP16.OriginalArchiveEventExtraction.v1',Complete=True,OriginalOperation=pin(operation_path),OriginalArchiveManifest=pin(manifest_path),OriginalArchive=original_pin,PgRestore=pin(restore),Arguments=argv[1:],Rows=count,TotalEncodedPayloadBytes=decoded,DecodedSqlBytes=total,OriginalCopyRowsSha256=copyhash.hexdigest(),Output=pin(output),DatabaseOperations=0,StrategyEvaluations=0,NativeStarts=0,ChildJoined=True,ExitCode=p.returncode);(out/'extraction.json').write_text(json.dumps(receipt,indent=2)+'\n');print(json.dumps(pin(out/'extraction.json')))
