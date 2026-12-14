"""Execute the real startup script with inert boundary commands; never build or launch IFM."""
import json
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[3]
START = ROOT / 'scripts/Backtesting/Start-IFMBacktesting.ps1'


class ApplicationNoBuildTests(unittest.TestCase):
    def run_start(self, *, no_build=True, prepared=True, publish_exit=0, launcher_exit=0):
        with tempfile.TemporaryDirectory(prefix='ifm-start-no-build-') as directory:
            root = Path(directory)
            config = root / 'configuration.json'
            state = root / 'state'
            launcher = state / 'launcher/Launcher/TomasAI.IFM.Application.Backtesting.Launcher.exe'
            launcher.parent.mkdir(parents=True)
            original = b'inert qualified launcher placeholder'
            if prepared:
                launcher.write_bytes(original)
            config.write_text(json.dumps({'StateRoot': str(state)}), encoding='utf-8')
            output = root / 'events.json'
            harness = root / 'harness.ps1'
            harness.write_text(r'''
param([string]$Start,[string]$Configuration,[string]$Output,[bool]$NoBuild,
      [int]$PublishExit,[int]$LauncherExit)
$ErrorActionPreference='Stop'
$global:events=[Collections.Generic.List[object]]::new()
$global:publishExit=$PublishExit
$global:launcherExit=$LauncherExit
$global:configuration=$Configuration
$global:initialParent='test-owned-original-parent'
$env:IFM_STACK_PREPARATION_PARENT_PID=$global:initialParent
$state=(Get-Content -LiteralPath $Configuration -Raw|ConvertFrom-Json).StateRoot
$global:launcher=Join-Path $state 'launcher/Launcher/TomasAI.IFM.Application.Backtesting.Launcher.exe'
$prepare=Join-Path (Split-Path -Parent $Start) 'Prepare-IFMBacktesting.ps1'
# Full command-path functions intercept external boundaries without rewriting the source script.
Set-Item -Path ('Function:global:'+$prepare) -Value {
    param([string]$ConfigurationPath,[switch]$ValidateOnly)
    $global:events.Add(@{Kind='Validate';Configuration=$ConfigurationPath;ValidateOnly=[bool]$ValidateOnly})
}
function global:dotnet {
    $global:events.Add(@{Kind='Dotnet';Arguments=@($args)})
    if($global:publishExit -eq 0 -and -not(Test-Path -LiteralPath $global:launcher)){
        [IO.File]::WriteAllText($global:launcher,'inert newly published launcher')
    }
    $global:LASTEXITCODE=$global:publishExit
}
Set-Item -Path ('Function:global:'+$global:launcher) -Value {
    $global:events.Add(@{Kind='Launcher';Arguments=@($args);PreparationParent=$env:IFM_STACK_PREPARATION_PARENT_PID})
    $global:LASTEXITCODE=$global:launcherExit
}
$failure=$null
try { & $Start -Application -ConfigurationPath $Configuration -NoBuild:$NoBuild }
catch { $failure=$_.Exception.Message }
[IO.File]::WriteAllText($Output,(@{Events=@($global:events.ToArray());Failure=$failure;
    ParentRestored=($env:IFM_STACK_PREPARATION_PARENT_PID -eq $global:initialParent)}|ConvertTo-Json -Depth 8))
if($failure){exit 1}
''', encoding='utf-8')
            # -Command gives a typed Boolean to the isolated PowerShell harness.
            def quote(value):
                return "'" + str(value).replace("'", "''") + "'"
            command = (f'& {quote(harness)} -Start {quote(START)} -Configuration {quote(config)} '
                       f'-Output {quote(output)} -NoBuild:${str(no_build).lower()} '
                       f'-PublishExit {publish_exit} -LauncherExit {launcher_exit}')
            result = subprocess.run(['powershell.exe', '-NoLogo', '-NoProfile', '-Command', command],
                                    cwd=ROOT, capture_output=True, text=True, timeout=20)
            self.assertTrue(output.is_file(), result.stderr)
            events = json.loads(output.read_text(encoding='utf-8-sig'))
            after = launcher.read_bytes() if launcher.is_file() else None
            return result, events, original, after

    def test_no_build_reuses_exact_launcher_and_preserves_handoff(self):
        result, evidence, before, after = self.run_start()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(before, after)
        self.assertEqual([e['Kind'] for e in evidence['Events']], ['Validate', 'Launcher'])
        self.assertTrue(evidence['Events'][0]['ValidateOnly'])
        launched = evidence['Events'][1]
        self.assertEqual(launched['Arguments'][0], '--start')
        self.assertEqual(launched['Arguments'][-1], '--no-build')
        self.assertTrue(launched['PreparationParent'].isdigit())
        self.assertTrue(evidence['ParentRestored'])

    def test_no_build_missing_launcher_fails_without_dotnet_or_launch(self):
        result, evidence, _, after = self.run_start(prepared=False)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('Prepared Backtesting launcher is missing', evidence['Failure'])
        self.assertEqual([e['Kind'] for e in evidence['Events']], ['Validate'])
        self.assertIsNone(after)

    def test_normal_build_still_publishes_before_start(self):
        result, evidence, _, after = self.run_start(no_build=False, prepared=False)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual([e['Kind'] for e in evidence['Events']], ['Validate', 'Dotnet', 'Launcher'])
        self.assertEqual(evidence['Events'][1]['Arguments'][0], 'publish')
        self.assertNotIn('--no-build', evidence['Events'][2]['Arguments'])
        self.assertEqual(after, b'inert newly published launcher')

    def test_failed_publish_does_not_start_launcher(self):
        result, evidence, _, _ = self.run_start(no_build=False, publish_exit=9)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('launcher build failed', evidence['Failure'])
        self.assertEqual([e['Kind'] for e in evidence['Events']], ['Validate', 'Dotnet'])

    def test_failed_launcher_restores_original_preparation_parent(self):
        result, evidence, before, after = self.run_start(launcher_exit=7)
        self.assertNotEqual(result.returncode, 0)
        self.assertTrue(evidence['ParentRestored'])
        self.assertEqual(before, after)
        self.assertEqual([e['Kind'] for e in evidence['Events']], ['Validate', 'Launcher'])


if __name__ == '__main__':
    unittest.main()
