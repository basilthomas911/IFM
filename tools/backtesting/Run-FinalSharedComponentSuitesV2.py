from pathlib import Path
import subprocess,json,os,shutil,datetime
r=Path.cwd();root=Path((r/'.artifacts/sp11c/final-shared-candidate-v2/current-path.txt').read_text());out=root/'test-results';out.mkdir(exist_ok=True);child=root/'test-runs/exit-child';shutil.copytree(r/'tools/backtesting/SnapshotExitChildProbe/bin/Debug/net11.0',child)
env=os.environ.copy();env.pop('IFM_SNAPSHOT_RUNTIME_TEST_CONNECTION',None);env.pop('IFM_TEST_REALTIME_NATS',None);env['IFM_EXIT_PROBE_PATH']=str(child/'SnapshotExitChildProbe.exe')
index=json.loads((root/'test-run-index.json').read_text());results=[]
for row in index:
 name=row['Suite'];p=subprocess.run(['dotnet','vstest',row['CopiedTestAssembly'],'--logger:trx;LogFileName='+name+'.trx','--ResultsDirectory:'+str(out)],cwd=r,env=env,capture_output=True,text=True,timeout=180)
 (out/(name+'.stdout.txt')).write_text(p.stdout);(out/(name+'.stderr.txt')).write_text(p.stderr);results.append({'Suite':name,'ExitCode':p.returncode,'CompletedAtUtc':datetime.datetime.now(datetime.timezone.utc).isoformat()});print(name,p.returncode,p.stdout[-220:],flush=True)
(root/'test-execution-results.json').write_text(json.dumps(results,indent=2))
