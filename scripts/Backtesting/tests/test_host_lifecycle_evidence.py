"""Bounded diagnostics/transport-loss tests; no real stack, database or order."""
import hashlib
import json
from pathlib import Path
import socket
import subprocess
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from test_runtime_packages import REQUIRED

SCRIPTS = Path(__file__).resolve().parents[1]


class HostLifecycleEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.state = self.root / 'state'
        self.control = self.state / 'control'
        self.controller = {'ProcessId': 12345, 'StartedUtcTicks': 123456789}
        self.diag = self.control / 'host-lifecycle' / '12345-123456789.jsonl'
        self.diag.parent.mkdir(parents=True)
        self.row = {'Version': 1, 'PhysicalUtc': '2026-12-07T23:00:00Z', **self.controller,
                    'Stage': 'ExitSelected', 'Trigger': 'Controller', 'ControllerStatus': 'Faulted',
                    'UiProcessId': None, 'UiExitCode': None, 'Errors': [], 'UnexpectedSecret': 'NEVER_COPY'}
        self.diag.write_text(json.dumps(self.row) + '\n')

    def read_helper(self):
        config = self.root / 'read-config.json'
        config.write_text(json.dumps({'StateRoot': str(self.state), 'Controller': self.controller}))
        script = self.root / 'read.ps1'
        script.write_text("param($Helper,$Config)\n$ErrorActionPreference='Stop'\n. $Helper\n$c=Get-Content -LiteralPath $Config -Raw|ConvertFrom-Json\nGet-BacktestingHostLifecycleEvidence $c.StateRoot $c.Controller|ConvertTo-Json -Depth 15\n")
        return subprocess.run(['powershell.exe', '-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', str(script),
            '-Helper', str(SCRIPTS / 'Get-BacktestingHostLifecycleEvidence.ps1'), '-Config', str(config)],
            capture_output=True, text=True, timeout=30)

    def test_captures_only_whitelisted_fields_from_exact_controller(self):
        result = self.read_helper()
        self.assertEqual(0, result.returncode, result.stderr)
        value = json.loads(result.stdout)
        self.assertEqual('Captured', value['Status'])
        self.assertEqual('Controller', value['Rows'][0]['Trigger'])
        self.assertNotIn('NEVER_COPY', result.stdout)

    def test_foreign_controller_and_oversize_file_refused(self):
        self.row['ProcessId'] = 999
        self.diag.write_text(json.dumps(self.row) + '\n')
        result = self.read_helper()
        self.assertNotEqual(0, result.returncode)
        self.assertIn('another controller', result.stderr)
        self.diag.write_bytes(b'x' * (1048576 + 1))
        self.assertNotEqual(0, self.read_helper().returncode)

    def test_verifier_transport_loss_keeps_failed_report_original_error_and_lifecycle(self):
        self.run_transport_fixture()

    def test_synthetic_controlled_report_never_claims_historical_returns(self):
        self.run_transport_fixture(controlled=True)

    def test_synthetic_input_refuses_historical_report_before_start(self):
        self.run_transport_fixture(controlled=True, missing_flag=True)

    def run_transport_fixture(self, controlled=False, missing_flag=False):
        package = self.root / 'Worker'; package.mkdir()
        for name in REQUIRED + ['worker.exe']:
            (package / name).write_bytes(b'synthetic-runtime-never-executed')
        token = self.root / 'control.token'; token.write_text('a' * 64)
        report = self.state / 'qualification' / 'transport-failure.json'
        source_hash = 'b' * 64; preset_hash = 'c' * 64
        run = '11111111-1111-4111-8111-111111111111'
        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *_): pass
            def reply(self, value):
                body = json.dumps(value).encode(); self.send_response(200); self.send_header('Content-Length', str(len(body))); self.end_headers(); self.wfile.write(body)
            def do_GET(self):
                if self.path.endswith('/status'):
                    self.reply({'mode':'Backtesting','bootstrapReady':True,'canStart':True})
                elif self.path.endswith('/inputs'):
                    self.reply([{'name':'SYNTHETIC CONTROLLED regression fixture' if controlled else 'HTTP transport fixture',
                                 'sourceManifestSha256':source_hash,'strategyPresetSha256':preset_hash,'firstDate':'2026-11-04','lastDate':'2026-11-04'}])
                else:
                    self.reply({'unexpected':self.path})
            def do_POST(self):
                self.rfile.read(int(self.headers['Content-Length']))
                self.server.starts += 1
                if self.server.starts == 2:
                    # Close the listener before the accepted retry response is
                    # consumed, so the next status request is truly refused.
                    self.server.socket.close()
                    threading.Thread(target=self.server.shutdown,daemon=True).start()
                self.reply({'runId':run,'generation':1,'requestSha256':'d'*64})
        server = HTTPServer(('127.0.0.1',0), Handler)
        server.starts = 0
        thread = threading.Thread(target=server.serve_forever, daemon=True); thread.start()
        self.addCleanup(server.server_close)
        self.control.mkdir(exist_ok=True)
        (self.control / 'host.json').write_text(json.dumps({'Controller':self.controller}))
        config = self.root / 'host.json'
        config.write_text(json.dumps({'StateRoot':str(self.state),'ControlTokenPath':str(token),'Port':server.server_port,
                                      'WorkerExecutablePath':str(package / 'worker.exe'),'WorkerAssemblyPath':None}))
        result = subprocess.run(['powershell.exe','-NoLogo','-NoProfile','-ExecutionPolicy','Bypass','-File',
            str(SCRIPTS / 'Verify-IFMBacktestingRun.ps1'),'-ConfigurationPath',str(config),'-SourceManifestSha256',source_hash,
            '-StrategyPresetSha256',preset_hash,'-StartDate','2026-11-04','-EndDateInclusive','2026-11-04',
            '-InitialCapitalUsd','50000','-RequiredClosedPolicies','synthetic-never-traded','-ReportPath',str(report)]
            + (['-EvidenceKind','SyntheticControlled'] if controlled and not missing_flag else []),
            capture_output=True,text=True,timeout=45)
        if server.starts < 2:
            server.shutdown()
        thread.join(timeout=3)
        self.assertNotEqual(0,result.returncode)
        self.assertTrue(report.exists(), result.stderr)
        value=json.loads(report.read_text(encoding='utf-8-sig'))
        self.assertEqual('Failed',value['Result']); self.assertTrue(value['Error'])
        self.assertEqual('ActualPublicSyntheticControlledWorker_NotHistoricalReturns' if controlled and not missing_flag
                         else 'ActualPublicHistoricalWorker', value['Scope'])
        if missing_flag:
            self.assertEqual(0, server.starts)
            self.assertIn('Synthetic controlled inputs require', value['Error'])
        self.assertEqual('Captured',value['HostLifecycle']['Status'])
        self.assertEqual('Controller',value['HostLifecycle']['Rows'][0]['Trigger'])
        self.assertNotIn('Terminal',value); self.assertNotIn('NEVER_COPY',report.read_text())


if __name__ == '__main__': unittest.main()
