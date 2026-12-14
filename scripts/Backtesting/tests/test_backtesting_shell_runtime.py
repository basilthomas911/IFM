"""Actual isolated launcher subprocess checks; requires an explicitly selected freshly built assembly."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
ASSEMBLY = os.environ.get('IFM_BACKTEST_SHELL_TEST_ASSEMBLY')
ENV_PROBE = Path(os.environ.get('IFM_BACKTEST_SHELL_ENV_PROBE', str(Path(ASSEMBLY).parents[2] / 'IFM.Backtesting.ShellProbe/debug/IFM.Backtesting.ShellProbe.exe') if ASSEMBLY else 'shell-probe-not-selected.exe'))


@unittest.skipUnless(ASSEMBLY, 'Select the current isolated shell assembly explicitly')
class BacktestingShellRuntimeTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='ifm-shell-runtime-')
        self.root = Path(self.temp.name)
        self.path = self.root / 'shell.json'
        self.state = self.root / 'state'
        self.config = {'Version': 1, 'Workspace': str(ROOT), 'StateRoot': str(self.state),
                       'UiExecutablePath': str(ENV_PROBE), 'OwnershipDirectory': str(self.root / 'ownership'),
                       'LegacyDevelopmentSessions': []}
        self.assertTrue(Path(ASSEMBLY).is_file())
        self.assertTrue(ENV_PROBE.is_file())

    def tearDown(self):
        self.temp.cleanup()

    def run_launcher(self, *args, environment=None):
        self.path.write_text(json.dumps(self.config), encoding='utf-8')
        child_environment = dict(os.environ if environment is None else environment, TEMP=str(self.root), TMP=str(self.root))
        result = subprocess.run([shutil.which('dotnet'), ASSEMBLY, *args], cwd=ROOT, env=child_environment,
                                capture_output=True, text=True, timeout=20, stdin=subprocess.DEVNULL)
        probe = self.root / 'ifm-shell-probe-environment.json'
        result.probe = json.loads(probe.read_text(encoding='utf-8-sig')) if probe.is_file() else {}
        return result

    def test_actual_shell_starts_only_inert_ui_with_no_application_files(self):
        result = self.run_launcher('--shell', str(self.path), shutil.which('dotnet'))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.probe['IFM_BACKTEST_SHELL'], '1')
        self.assertEqual(result.probe['IFM_RESEARCH_ROOT'], str(self.state / 'research'))
        self.assertIn('Research' + os.sep + 'release', result.probe['IFM_RESEARCH_RUNNER'])
        self.assertFalse(self.state.exists())
        self.assertFalse((self.root / 'ownership').exists())

    def test_actual_ui_environment_excludes_inherited_provider_and_application_capabilities(self):
        environment = dict(os.environ, NATS_PASSWORD='must-not-inherit', POSTGRES_KEY='must-not-inherit',
                           IFM_BACKTEST_CONTROL_URL='http://127.0.0.1:1', IFM_RESEARCH_CONFIGURATION='stale',
                           IFM_STACK_HANDOFF_PIPE='stale', UNLISTED_SECRET_CAPABILITY='must-not-inherit')
        result = self.run_launcher('--shell', str(self.path), shutil.which('dotnet'), environment=environment)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertNotIn('must-not-inherit', json.dumps(result.probe))
        for key in ['IFM_BACKTEST_CONTROL_URL=', 'IFM_RESEARCH_CONFIGURATION=', 'IFM_STACK_HANDOFF_PIPE=']:
            self.assertNotIn(key.rstrip('='), result.probe)

    def test_explicit_research_configuration_is_forwarded_without_being_read(self):
        research = self.root / 'research-not-yet-selected.json'
        self.config['ResearchConfigurationPath'] = str(research)
        result = self.run_launcher('--shell', str(self.path), shutil.which('dotnet'))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.probe['IFM_RESEARCH_CONFIGURATION'], str(research))
        self.assertFalse(research.exists())

    def test_configured_release_runner_is_forwarded_without_implicit_build(self):
        runner = self.root / 'qualified-release/runner.exe'
        self.config['ResearchRunnerExecutablePath'] = str(runner)
        result = self.run_launcher('--shell', str(self.path), shutil.which('dotnet'))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.probe['IFM_RESEARCH_RUNNER'], str(runner))
        self.assertFalse(runner.parent.exists())

    def test_invalid_shell_version_fails_before_ui_launch(self):
        self.config['Version'] = 2
        result = self.run_launcher('--shell', str(self.path), shutil.which('dotnet'))
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('BACKTEST.SHELL.CONFIGURATION_INVALID', result.stderr)
        self.assertEqual(result.probe, {})

    def test_external_ui_wrong_process_path_is_rejected_before_starting_host(self):
        host = self.state / 'launcher/Host/TomasAI.IFM.Application.Backtesting.Host.dll'
        host.parent.mkdir(parents=True)
        host.write_bytes(b'intentionally-not-an-application')
        original = host.read_bytes()
        environment = dict(os.environ, IFM_BACKTEST_EXTERNAL_UI_PID=str(os.getpid()))
        result = self.run_launcher('--start', str(self.path), shutil.which('dotnet'), '--no-build', '--external-ui', environment=environment)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('BACKTEST.SHELL.UI_IDENTITY_CHANGED', result.stderr)
        self.assertEqual(host.read_bytes(), original)
        self.assertFalse((self.state / 'control').exists())

    def inspect_host_ui(self, pid, ticks, path):
        profile = Path(ASSEMBLY).parent.name
        self.assertIn(profile, ('debug', 'release'))
        host = Path(ASSEMBLY).parents[2] / f'TomasAI.IFM.Application.Backtesting.Host/{profile}/TomasAI.IFM.Application.Backtesting.Host.dll'
        self.assertTrue(host.is_file(), 'Build the current isolated Host before this test.')
        return subprocess.run([str(ENV_PROBE), '--inspect-ui', str(host), str(pid), str(ticks), str(path)],
                              cwd=ROOT, capture_output=True, text=True, timeout=20)

    def current_ticks(self):
        import ctypes
        from ctypes import wintypes
        created, exited, kernel, user = (wintypes.FILETIME() for _ in range(4))
        kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel32.GetCurrentProcess.restype = wintypes.HANDLE
        kernel32.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
        kernel32.GetProcessTimes.restype = wintypes.BOOL
        self.assertTrue(kernel32.GetProcessTimes(kernel32.GetCurrentProcess(), ctypes.byref(created),
                                               ctypes.byref(exited), ctypes.byref(kernel), ctypes.byref(user)))
        return ((created.dwHighDateTime << 32) | created.dwLowDateTime) + 504911232000000000

    def test_host_attaches_exact_existing_ui_without_creating_duplicate_or_killing_it(self):
        result = self.inspect_host_ui(os.getpid(), self.current_ticks(), sys.executable)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(result.stdout), {'Attached': True, 'ProcessId': os.getpid()})
        # Returning/disposal releases only the borrowed process handle; this test process is still alive.

    def test_original_host_mode_keeps_owned_ui_branch(self):
        result = self.inspect_host_ui('none', 0, sys.executable)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(result.stdout), {'Attached': False, 'ProcessId': None})

    def test_host_rejects_reused_ui_identity(self):
        result = self.inspect_host_ui(os.getpid(), self.current_ticks() - 1, sys.executable)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('BACKTEST.SHELL.UI_IDENTITY_CHANGED', result.stderr)

    def test_host_rejects_foreign_ui_path(self):
        result = self.inspect_host_ui(os.getpid(), self.current_ticks(), ENV_PROBE)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('BACKTEST.SHELL.UI_IDENTITY_CHANGED', result.stderr)


if __name__ == '__main__':
    unittest.main()
