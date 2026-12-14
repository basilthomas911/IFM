"""Lightweight public shell guards. These tests never start Application infrastructure."""
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]


class BacktestingShellTests(unittest.TestCase):
    def validate(self, change=None):
        with tempfile.TemporaryDirectory(prefix='ifm-shell-') as directory:
            root = Path(directory)
            config = {'Version': 1, 'Workspace': str(ROOT), 'StateRoot': str(root / 'state'),
                      'UiExecutablePath': str(root / 'missing-ui.exe')}
            if change:
                config.update(change)
            path = root / 'shell.json'
            path.write_text(json.dumps(config), encoding='utf-8')
            result = subprocess.run(['powershell.exe', '-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass',
                                     '-File', str(ROOT / 'scripts/Backtesting/Prepare-BacktestingShell.ps1'),
                                     '-ConfigurationPath', str(path), '-ValidateOnly'],
                                    cwd=ROOT, capture_output=True, text=True, timeout=20)
            self.assertFalse((root / 'state').exists())
            return result

    def test_shell_validation_needs_no_credentials_infrastructure_or_worker(self):
        result = self.validate()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn('infrastructure were not read', result.stdout)

    def test_foreign_workspace_rejected_before_packaging(self):
        result = self.validate({'Workspace': str(ROOT.parent)})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('another workspace', result.stderr)

    def test_repository_state_rejected(self):
        result = self.validate({'StateRoot': str(ROOT / '.artifacts' / 'shell')})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('outside the repository', result.stderr)

    def test_relative_ui_rejected(self):
        result = self.validate({'UiExecutablePath': 'ui.exe'})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('must be absolute', result.stderr)

    def test_relative_research_runner_rejected_before_packaging(self):
        result = self.validate({'ResearchRunnerExecutablePath': 'runner.exe'})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('must be absolute', result.stderr)

    def test_repository_root_as_state_rejected(self):
        result = self.validate({'StateRoot': str(ROOT)})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('outside the repository', result.stderr)

    def test_public_backtesting_launches_shell_without_fullstack_preparation(self):
        launch = json.loads((ROOT / '.vscode/launch.json').read_text(encoding='utf-8-sig'))
        public = [item for item in launch['configurations'] if not item.get('presentation', {}).get('hidden')]
        public += [item for item in launch['compounds'] if not item.get('presentation', {}).get('hidden')]
        self.assertEqual(len(public), 2)
        shell = next(item for item in launch['configurations'] if item['name'] == '_IFM: Backtesting shell (compound)')
        self.assertEqual(shell['args'][0], '--shell')
        self.assertNotIn('envFile', shell)
        self.assertNotIn('postDebugTask', shell)
        self.assertEqual(public[0]['preLaunchTask'], 'Backtesting: Prepare lightweight shell')
        task = next(item for item in json.loads((ROOT / '.vscode/tasks.json').read_text(encoding='utf-8-sig'))['tasks']
                    if item['label'] == public[0]['preLaunchTask'])
        self.assertTrue(task['args'][-1].endswith('/Prepare-BacktestingShell.ps1'))

    def test_shell_preparation_has_no_application_package_or_infrastructure_command(self):
        source = (ROOT / 'scripts/Backtesting/Prepare-BacktestingShell.ps1').read_text(encoding='utf-8-sig')
        for forbidden in ['Prepare-IFMBacktesting.ps1', 'CredentialsPath', 'docker', 'Application.Backtesting.Host',
                          'Application.Backtesting.RunHost', 'ControlTokenPath']:
            self.assertNotIn(forbidden, source)
        self.assertIn('Application.Backtesting.Research.Runner', source)
        self.assertIn('-c Release', source)
        self.assertIn('$RefreshResearch -or -not', source)


if __name__ == '__main__':
    unittest.main()
