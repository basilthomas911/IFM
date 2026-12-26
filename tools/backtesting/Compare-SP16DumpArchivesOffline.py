from pathlib import Path
import subprocess,hashlib,json,threading,re,ctypes,time,datetime
from ctypes import wintypes
r=Path.cwd();base=r/'.artifacts/sp16/source-v2-dump-readonly-inspection-v1';out=base/'offline-restore-comparison-v1';out.mkdir();exe=r/'.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin/pg_restore.exe'
def pin(p):p=Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
k=ctypes.WinDLL('kernel32',use_last_error=True);k.GetProcessTimes.argtypes=[wintypes.HANDLE]+[ctypes.POINTER(wintypes.FILETIME)]*4;k.QueryFullProcessImageNameW.argtypes=[wintypes.HANDLE,wintypes.DWORD,wintypes.LPWSTR,ctypes.POINTER(wintypes.DWORD)]
def identity(p):
 h=wintypes.HANDLE(int(p._handle));t=[wintypes.FILETIME()for _ in range(4)];text=ctypes.create_unicode_buffer(32768);n=wintypes.DWORD(len(text));
 if not k.GetProcessTimes(h,*[ctypes.byref(x)for x in t])or not k.QueryFullProcessImageNameW(h,0,text,ctypes.byref(n)):raise ctypes.WinError(ctypes.get_last_error())
 actual=Path(text.value).resolve();assert actual==exe.resolve();return dict(ProcessId=p.pid,StartedFileTime=(t[0].dwHighDateTime<<32)|t[0].dwLowDateTime,ActualImage=pin(actual),IdentitySource='OriginalPopenCreateProcessHandle_GetProcessTimes_QueryFullProcessImageName')
results=[]
for name,archive,expected in [('Default',base/'diagnostic-bc6c8b085ce442768c0ad4057d0cd625/tool-output/FileWriteThrough.dump','d20db82f1d4201eec83aaa8bbf2e3b237ecca149092f3bc8f1c2a0e7ba517079'),('Gzip1',base/'diagnostic-48333bb553224d1d9411ae7cf1cca123/tool-output/FileWriteThrough.dump','89c47a298bb0561ca1a486db9b1ef503a1f0435c35f76602a11adaf89b606376')]:
 before=pin(archive);assert before['Sha256']==expected;started=time.monotonic();p=subprocess.Popen([str(exe),'--exit-on-error','--file=-',str(archive)],stdout=subprocess.PIPE,stderr=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW);ident=identity(p);timedout=[]
 def stop():
  if p.poll()is None:timedout.append(True);p.kill()
 timer=threading.Timer(30,stop);timer.start();errors=[]
 def stderr():
  data=p.stderr.read(131073);errors.append(data)
 thread=threading.Thread(target=stderr,daemon=True);thread.start();raw=hashlib.sha256();body=hashlib.sha256();total=0;bodycount=0;pending=b'';markers=[];failure=None
 try:
  while True:
   chunk=p.stdout.read(65536)
   if not chunk:break
   total+=len(chunk)
   if total>536870912:raise ValueError('RESTORE.OUTPUT_BYTE_BOUND')
   raw.update(chunk);pending+=chunk
   while b'\n'in pending:
    line,pending=pending.split(b'\n',1);line+=b'\n'
    if line.startswith((b'\\restrict ',b'\\unrestrict ')):
     if not re.fullmatch(rb'\\(?:un)?restrict [A-Za-z0-9]+\r?\n',line)or len(markers)>=2:raise ValueError('RESTORE.UNEXPECTED_SENTINEL')
     markers.append(dict(Bytes=len(line),Sha256=hashlib.sha256(line).hexdigest()))
    else:body.update(line);bodycount+=len(line)
   if len(pending)>8388608:raise ValueError('RESTORE.LINE_BOUND')
  if pending:body.update(pending);bodycount+=len(pending)
 except BaseException as e:failure=repr(e);stop()
 finally:timer.cancel();p.wait(timeout=5);thread.join(timeout=5)
 assert not thread.is_alive();stderrbytes=errors[0];assert len(stderrbytes)<=131072;after=pin(archive);assert before==after
 row=dict(Mode=name,Archive=before,ActualProcess=ident,Arguments=['--exit-on-error','--file=-',str(archive)],ElapsedSeconds=time.monotonic()-started,ExitCode=p.returncode,TimedOut=bool(timedout),Joined=True,Failure=failure,RawDecodedBytes=total,RawDecodedSha256=raw.hexdigest(),DecodedBodyBytes=bodycount,DecodedBodySha256=body.hexdigest(),ExplicitPsqlRestrictSentinels=markers,StderrBytes=len(stderrbytes),StderrSha256=hashlib.sha256(stderrbytes).hexdigest());results.append(row);(out/(name+'-decode.json')).write_text(json.dumps(row,indent=2)+'\n')
accepted=all(x['ExitCode']==0 and not x['TimedOut']and x['Failure']is None and x['StderrBytes']==0 and len(x['ExplicitPsqlRestrictSentinels'])==2 for x in results)and results[0]['DecodedBodyBytes']==results[1]['DecodedBodyBytes']and results[0]['DecodedBodySha256']==results[1]['DecodedBodySha256']
report=dict(Schema='IFM.SP16.OfflineCompleteArchiveCompressionComparison.v1',AcceptedDecodedBodyComparison=accepted,OriginalArchivesUnchanged=True,FullSourceOrRetirementQualified=False,DatabaseConnections=0,ServersStarted=0,StrategyEvaluations=0,Normalization='Only two exact generated psql restrict/unrestrict alphanumeric-key sentinel lines; all other decoded bytes retained in body hash',PgRestore=pin(exe),Observations=results);(out/'comparison.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(pin(out/'comparison.json')));print('AcceptedDecodedBodyComparison',accepted)
