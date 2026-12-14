"""Local HTTP/temp-file supervision tests; no application processes or databases."""
import json, subprocess, tempfile, threading, time, unittest
from pathlib import Path
from http.server import BaseHTTPRequestHandler, HTTPServer
from test_runtime_packages import REQUIRED
S=Path(__file__).resolve().parents[1]
class VerificationBudgetTests(unittest.TestCase):
 def budget(self,elapsed,prior=0,total=86400,reserve=3600):
  c=f". '{S / 'Get-BacktestingVerificationBudget.ps1'}'; Get-BacktestingVerificationBudget -ElapsedSeconds {elapsed} -PreparationElapsedSeconds {prior} -TotalSeconds {total} -CleanupReserveSeconds {reserve} | ConvertTo-Json -Compress"
  p=subprocess.run(['powershell.exe','-NoProfile','-Command',c],capture_output=True,text=True,timeout=15)
  self.assertEqual(0,p.returncode,p.stderr);return json.loads(p.stdout)
 def test_preparation_is_charged_and_worker_cannot_consume_cleanup_reserve(self):
  b=self.budget(30,90);self.assertEqual(120,b['ElapsedSeconds']);self.assertEqual(82680,b['WorkerRemainingSeconds']);self.assertFalse(b['StopRequired'])
 def test_exact_23_hour_boundary_requires_stop_and_24_hours_expires(self):
  self.assertFalse(self.budget(82799)['StopRequired']);self.assertTrue(self.budget(82800)['StopRequired']);self.assertTrue(self.budget(86400)['Expired'])
 def test_nonfinite_inputs_never_disable_the_watchdog(self):
  command=f". '{S / 'Get-BacktestingVerificationBudget.ps1'}'; $rejected=0; foreach($name in @('ElapsedSeconds','PreparationElapsedSeconds','TotalSeconds','CleanupReserveSeconds')) {{ foreach($v in @([double]::NaN,[double]::PositiveInfinity,[double]::NegativeInfinity)) {{ $args=@{{ElapsedSeconds=0;PreparationElapsedSeconds=0;TotalSeconds=86400;CleanupReserveSeconds=3600}}; $args[$name]=$v; try {{ Get-BacktestingVerificationBudget @args | Out-Null }} catch {{ $rejected++ }} }} }}; $rejected"
  p=subprocess.run(['powershell.exe','-NoProfile','-Command',command],capture_output=True,text=True,timeout=15)
  self.assertEqual(0,p.returncode,p.stderr);self.assertEqual('12',p.stdout.strip())
 def fixture(self,stopping=False,legacy_short=False):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);worker=root/'Worker';worker.mkdir();state=root/'state';state.mkdir();token=root/'token';token.write_text('x'*64)
   for n in REQUIRED+['worker.exe']:(worker/n).write_bytes(b'local-fixture-not-executed')
   accepted={'runId':'11111111-1111-4111-8111-111111111111','generation':1,'requestSha256':'d'*64,'targetRegistrySha256':'e'*64};src='b'*64;pre='c'*64
   class H(BaseHTTPRequestHandler):
    def log_message(self,*_):pass
    def reply(self,v):
     b=json.dumps(v).encode();self.send_response(200);self.send_header('Content-Length',str(len(b)));self.end_headers();self.wfile.write(b)
    def run(self):return dict(accepted,revision=2,stage=('Stopped' if self.server.stopped else 'Replaying') if stopping else 'Completed',isTerminal=self.server.stopped or not stopping)
    def do_POST(self):
     body=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
     if self.path.endswith('/start'):
      self.server.starts+=1
      if stopping and self.server.starts==2:time.sleep(4)
      self.reply(accepted)
     elif self.path.endswith('/stop'):
      assert body['RunId']==accepted['runId'] and body['Generation']==1 and body['ExpectedRevision']==2
      self.server.stopped=True;self.server.stops+=1;self.reply(self.run())
     else:raise AssertionError(self.path)
    def do_GET(self):
     if self.path.endswith('/status'):self.reply({'mode':'Backtesting','bootstrapReady':True,'canStart':True,'currentRun':self.run(),'worker':None,'activeRun':None})
     elif self.path.endswith('/inputs'):self.reply([{'sourceManifestSha256':src,'strategyPresetSha256':pre,'firstDate':'2026-11-04','lastDate':'2026-11-04'}])
     elif self.path.endswith('/output'):
      trade={'Policy':'Morning','Status':'Closed','ClosedAtUtc':'2026-11-04T15:00:00Z','OpeningFills':[{}],'ClosingFills':[{}],'DecisionId':accepted['runId'],'OpeningWorkflowId':accepted['runId']}
      f=dict(Reconciled=True,OpenPositions=0,HeldCapacityRows=0,WorkingCapacityRows=0,PositionCapacityRows=0,StrategyTrades=[trade]);sub=dict(Version=1,Reconciled=True,Differences=[],ObservedBusinessAuthorities=3,ExpectedWorkflows=1,ExpectedOrders=1,ExpectedPositions=1)
      sub.update({k:0 for k in ('UnknownAuthorities','ActiveBusinessLeases','PendingHandoffs','PendingProjectionEvents','RejectedProjectionEvents','PendingOutbox')})
      self.reply({'Completion':{'FinancialReconciled':True},'Results':{'Financial':f,'Subscriptions':sub}})
     else:self.reply(self.run())
   server=HTTPServer(('127.0.0.1',0),H);server.starts=server.stops=0;server.stopped=False;t=threading.Thread(target=server.serve_forever,daemon=True);t.start()
   config=root/'config.json';config.write_text(json.dumps({'StateRoot':str(state),'ControlTokenPath':str(token),'Port':server.server_port,'WorkerExecutablePath':str(worker/'worker.exe'),'WorkerAssemblyPath':None}));report=state/'qualification'/'report.json'
   args=['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(S/'Verify-IFMBacktestingRun.ps1'),'-ConfigurationPath',str(config),'-SourceManifestSha256',src,'-StrategyPresetSha256',pre,'-StartDate','2026-11-04','-EndDateInclusive','2026-11-04','-InitialCapitalUsd','50000','-RequiredClosedPolicies','Morning','-ReportPath',str(report),'-PhysicalTimeoutMinutes','2','-CleanupReserveMinutes','1','-PreparationElapsedSeconds',('57' if stopping else '0')]
   if legacy_short:
    args[args.index('-PhysicalTimeoutMinutes')+1]='1'
    at=args.index('-CleanupReserveMinutes');del args[at:at+2]
   try:p=subprocess.run(args,capture_output=True,text=True,timeout=25);value=json.loads(report.read_text(encoding='utf-8-sig'))
   finally:server.shutdown();server.server_close();t.join()
   return p,value,server.stops
 def test_normal_completed_run_still_passes_and_never_stops(self):
  p,r,stops=self.fixture();self.assertEqual(0,p.returncode,p.stderr);self.assertEqual('Passed',r['Result']);self.assertEqual(0,stops);self.assertFalse(r['BudgetStopRequested'])
 def test_legacy_one_minute_invocation_without_reserve_remains_valid(self):
  p,r,stops=self.fixture(legacy_short=True);self.assertEqual(0,p.returncode,p.stderr);self.assertEqual('Passed',r['Result']);self.assertEqual(0,r['TotalBudget']['CleanupReserveSeconds']);self.assertEqual(0,stops)
 def test_reserve_stop_waits_join_writes_failed_report_and_never_passes(self):
  p,r,stops=self.fixture(True);self.assertNotEqual(0,p.returncode);self.assertEqual(1,stops);self.assertEqual('Failed',r['Result']);self.assertTrue(r['WorkerJoined']);self.assertEqual('Stopped',r['Terminal']['stage']);self.assertTrue(r['BudgetStopRequested']);self.assertGreaterEqual(r['TotalBudget']['ElapsedSeconds'],60)
if __name__=='__main__':unittest.main()
