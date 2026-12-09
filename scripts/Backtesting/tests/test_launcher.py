"""Actual script guards and public-profile contract; no application or provider is started."""
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import unittest

ROOT = Path(__file__).resolve().parents[3]
SCRIPTS = ROOT / 'scripts' / 'Backtesting'


class BacktestingLauncherTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='ifm-backtesting-launch-')
        self.root = Path(self.temp.name)
        self.files = {}
        for name in ['credentials', 'infrastructure', 'inputs']:
            path = self.root / (name + '.json')
            path.write_text('{}', encoding='utf-8')
            self.files[name] = str(path)
        self.config = {'Version': 1, 'Workspace': str(ROOT), 'StateRoot': str(self.root / 'state'),
                       'OwnershipDirectory': str(self.root / 'ownership'),
                       'CredentialsPath': self.files['credentials'],
                       'InfrastructureEvidencePath': self.files['infrastructure'],
                       'InputsPath': self.files['inputs'], 'WorkerExecutablePath': shutil.which('dotnet'),
                       'PythonExecutablePath': shutil.which('python') or str(Path(os.sys.executable)),
                       'ResourceScriptPath': str(SCRIPTS / 'Manage-BacktestingRunResources.py'),
                       'ControlTokenPath': str(self.root / 'state' / 'private' / 'control.token'),
                       'Port': 22545, 'LegacyDevelopmentSessions': []}
        self.path = self.root / 'host.json'

    def tearDown(self):
        self.temp.cleanup()

    def script(self, name, *arguments):
        self.path.write_text(json.dumps(self.config), encoding='utf-8')
        return subprocess.run(['powershell.exe', '-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass',
                               '-File', str(SCRIPTS / name), '-ConfigurationPath', str(self.path), *arguments],
                              cwd=ROOT, capture_output=True, text=True, timeout=30)

    def test_only_two_public_profiles_and_backtesting_is_first(self):
        launch = json.loads((ROOT / '.vscode' / 'launch.json').read_text(encoding='utf-8-sig'))
        public = [item['name'] for item in launch['configurations'] if not item.get('presentation', {}).get('hidden', False)]
        public.extend(item['name'] for item in launch['compounds'] if not item.get('presentation', {}).get('hidden', False))
        self.assertEqual(public, ['Backtesting: API + Rust eGui + Rust Market Data',
                                  'API + Rust eGui + Rust Market Data (Development)'])

    def test_validate_only_creates_no_token_package_or_process_receipt(self):
        result = self.script('Prepare-IFMBacktesting.ps1', '-ValidateOnly')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertFalse((self.root / 'state').exists())
        self.assertFalse((self.root / 'ownership').exists())

    def test_foreign_workspace_is_rejected_before_building(self):
        self.config['Workspace'] = str(self.root)
        result = self.script('Prepare-IFMBacktesting.ps1', '-ValidateOnly')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('another workspace', result.stderr)

    def test_token_outside_dedicated_state_is_rejected(self):
        self.config['ControlTokenPath'] = str(self.root / 'foreign' / 'token')
        result = self.script('Prepare-IFMBacktesting.ps1', '-ValidateOnly')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('dedicated state directory', result.stderr)

    def test_repository_state_is_rejected(self):
        self.config['StateRoot'] = str(ROOT / '.artifacts' / 'forbidden-backtesting-state')
        result = self.script('Prepare-IFMBacktesting.ps1', '-ValidateOnly')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('outside the repository', result.stderr)

    def test_missing_discovery_does_not_stop_any_process(self):
        result = self.script('Stop-IFMBacktesting.ps1')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn('No Backtesting control host', result.stdout)

    def test_reused_process_identity_is_rejected_without_reading_a_capability(self):
        discovery = self.root / 'state' / 'control' / 'host.json'
        discovery.parent.mkdir(parents=True)
        discovery.write_text(json.dumps({'Version': 1, 'Mode': 'Backtesting', 'BaseUrl': 'http://127.0.0.1:22545',
                                        'ControlTokenPath': self.config['ControlTokenPath'],
                                        'Controller': {'ProcessId': os.getpid(), 'StartedUtcTicks': 1,
                                                       'ExecutablePath': os.sys.executable}}), encoding='utf-8')
        result = self.script('Stop-IFMBacktesting.ps1')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('process identity changed', result.stderr)
        self.assertFalse(Path(self.config['ControlTokenPath']).exists())

    @unittest.skipUnless(os.name == 'nt', 'Windows file-share lease test')
    def test_real_launcher_refuses_an_existing_preparation_lease_before_build_or_launch(self):
        assembly = Path(os.environ.get('IFM_BACKTEST_LAUNCHER_TEST_ASSEMBLY',
                        'E:/IFM/Backtesting/ui-managed-build/bin/TomasAI.IFM.Application.Backtesting.Launcher/debug/TomasAI.IFM.Application.Backtesting.Launcher.dll'))
        self.assertTrue(assembly.is_file(), 'Build the isolated Backtesting launcher before this test.')
        ownership = Path(self.config['OwnershipDirectory'])
        ownership.mkdir()
        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, wintypes.LPVOID,
                                       wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
        kernel.CreateFileW.restype = wintypes.HANDLE
        kernel.CloseHandle.argtypes = [wintypes.HANDLE]
        handle = kernel.CreateFileW(str(ownership / 'preparation-v1.lock'), 0xC0000000, 0, None, 4, 0x80, None)
        self.assertNotEqual(handle, wintypes.HANDLE(-1).value)
        self.path.write_text(json.dumps(self.config), encoding='utf-8')
        try:
            result = subprocess.run([shutil.which('dotnet'), str(assembly), '--start', str(self.path),
                                     shutil.which('dotnet'), '--no-build'], cwd=ROOT, capture_output=True, text=True, timeout=20)
        finally:
            kernel.CloseHandle(handle)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('STACK.PREPARATION_ALREADY_OWNED', result.stderr)
        self.assertFalse((self.root / 'state').exists())

    def test_original_development_build_recipe_validates_without_stopping_or_building(self):
        result=subprocess.run(['powershell.exe','-NoLogo','-NoProfile','-ExecutionPolicy','Bypass','-File',
                               str(ROOT/'scripts/Development/Prepare-IFMDevelopmentDebug.ps1'),'-ValidateOnly'],
                              cwd=ROOT,capture_output=True,text=True,timeout=20)
        self.assertEqual(result.returncode,0,result.stderr)
        self.assertIn('without stopping processes or building',result.stdout)

    @unittest.skipUnless(os.name == 'nt', 'Windows preparation child lifecycle test')
    def test_exited_preparation_parent_cancels_and_joins_its_real_owned_build_child(self):
        assembly=Path(os.environ.get('IFM_BACKTEST_LAUNCHER_TEST_ASSEMBLY',
                      'E:/IFM/Backtesting/ui-managed-build/bin/TomasAI.IFM.Application.Backtesting.Launcher/debug/TomasAI.IFM.Application.Backtesting.Launcher.dll'))
        self.assertTrue(assembly.is_file())
        workspace=self.root/'fake-workspace';script=workspace/'scripts/Backtesting/Prepare-IFMBacktesting.ps1'
        script.parent.mkdir(parents=True);marker=workspace/'build-started.txt'
        script.write_text("param([string]$ConfigurationPath,[switch]$PackageOnly)\nSet-Content -LiteralPath '"+str(marker)+"' -Value 'controlled lifecycle test'\nStart-Sleep -Seconds 60\n",encoding='utf-8')
        self.config['Workspace']=str(workspace);self.path.write_text(json.dumps(self.config),encoding='utf-8')
        parent=subprocess.Popen([os.sys.executable,'-c','import time;time.sleep(60)'],creationflags=subprocess.CREATE_NO_WINDOW)
        env=dict(os.environ,IFM_STACK_PREPARATION_PARENT_PID=str(parent.pid))
        helper=subprocess.Popen([shutil.which('dotnet'),str(assembly),'--start',str(self.path),shutil.which('dotnet')],
                                 cwd=ROOT,env=env,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            until=time.monotonic()+15
            while not marker.exists() and helper.poll() is None and time.monotonic()<until:time.sleep(.05)
            self.assertTrue(marker.exists(),'The controlled build child never started.')
            parent.terminate();parent.wait(timeout=5)
            stdout,stderr=helper.communicate(timeout=15)
            self.assertNotEqual(helper.returncode,0)
            self.assertIn('owning preparation task exited',stderr)
            self.assertFalse((self.root/'state/launcher/Host').exists())
        finally:
            if parent.poll() is None:parent.terminate();parent.wait(timeout=5)
            if helper.poll() is None:
                subprocess.run(['taskkill','/PID',str(helper.pid),'/T','/F'],capture_output=True,timeout=10)
                helper.wait(timeout=10)


if __name__ == '__main__':
    unittest.main()
