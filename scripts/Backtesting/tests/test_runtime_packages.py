"""Execute read-only receipt helper on tiny synthetic files; no app is launched."""
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

SCRIPT = Path(__file__).resolve().parents[1] / "Get-BacktestingRuntimePackages.ps1"
REQUIRED = ['TomasAI.IFM.Application.Api.Server.Core.dll', 'TomasAI.IFM.Application.Storage.dll',
            'TomasAI.IFM.Domain.MarketData.Feed.dll', 'TomasAI.IFM.Application.Backtesting.dll',
            'TomasAI.IFM.Application.Backtesting.Worker.dll', 'TomasAI.IFM.Application.Backtesting.RunHost.dll',
            'TomasAI.IFM.Application.Backtesting.Control.dll']


class RuntimePackageReceiptTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.worker = self.root / 'Worker'
        self.worker.mkdir()
        for name in REQUIRED + ['worker.exe']:
            (self.worker / name).write_bytes(b'synthetic-not-executed-' + name.encode())
        (self.root / 'ui.exe').write_bytes(b'synthetic-ui-not-executed')
        (self.root / 'Host').mkdir()
        (self.root / 'Host' / 'TomasAI.IFM.Application.Backtesting.Host.dll').write_bytes(b'synthetic-host')
        self.config = self.root / 'config.json'
        self.config.write_text(json.dumps({'WorkerExecutablePath': str(self.worker / 'worker.exe'),
                                          'WorkerAssemblyPath': None, 'UiExecutablePath': str(self.root / 'ui.exe')}))

    def run_helper(self, middle=''):
        # No interpolated shell paths: parameters carry the fixture/helper paths.
        wrapper = self.root / 'probe.ps1'
        wrapper.write_text("param($Helper,$ConfigurationPath)\n$ErrorActionPreference='Stop'\n. $Helper\n"
            "$config=Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json\n"
            "$receipt=Get-BacktestingRuntimePackages $config\n" + middle + '\n'
            'Assert-BacktestingRuntimePackagesUnchanged $receipt $config\n'
            '$receipt | ConvertTo-Json -Depth 10\n')
        return subprocess.run(['powershell.exe', '-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass',
            '-File', str(wrapper), '-Helper', str(SCRIPT), '-ConfigurationPath', str(self.config)],
            capture_output=True, text=True, timeout=30)

    def test_actual_hashes_sizes_optional_packages_and_terminal_check(self):
        result = self.run_helper()
        self.assertEqual(0, result.returncode, result.stderr)
        receipt = json.loads(result.stdout)
        self.assertTrue(receipt['TerminalVerified'])
        self.assertEqual(10, len(receipt['Files']))
        roles = {file['Role'] for file in receipt['Files']}
        self.assertIn('ControlHost', roles)
        self.assertIn('UiExecutable', roles)
        for file in receipt['Files']:
            self.assertEqual(64, len(file['Sha256']))
            self.assertGreater(file['Bytes'], 0)

    def test_missing_required_core_refuses_before_any_process(self):
        (self.worker / REQUIRED[0]).unlink()
        result = self.run_helper()
        self.assertNotEqual(0, result.returncode)
        self.assertIn('Required actual worker package is missing', result.stderr)

    def test_changed_package_between_start_and_terminal_is_rejected(self):
        result = self.run_helper("[IO.File]::WriteAllText((Join-Path ([IO.Path]::GetDirectoryName($config.WorkerExecutablePath)) 'TomasAI.IFM.Application.Api.Server.Core.dll'),'changed')")
        self.assertNotEqual(0, result.returncode)
        self.assertIn('changed between qualification Start and terminal', result.stderr)


if __name__ == '__main__':
    unittest.main()
