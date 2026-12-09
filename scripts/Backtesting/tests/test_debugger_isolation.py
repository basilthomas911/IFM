import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

PATH = Path(__file__).resolve().parents[1] / 'Prepare-BacktestingDebuggerProfile.py'
SPEC = importlib.util.spec_from_file_location('debugger_isolation', PATH)
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class DebuggerIsolationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.state = self.root / 'backtesting'
        self.extensions = self.root / 'original-extensions'
        self.workspace = self.root / 'workspace'
        (self.workspace / '.vscode').mkdir(parents=True)
        (self.workspace / '.vscode/launch.json').write_text('{}')
        self.cli = self.root / 'code.cmd'
        self.cli.write_text('fixture; never executed')
        self.user_settings = self.root / 'original-settings.json'
        self.user_settings.write_text('{"csharp.experimental.debug.hotReload":true}')
        self.user_bindings = self.root / 'original-keybindings.json'
        self.user_bindings.write_text('[{"key":"shift+f5","command":"workbench.action.debug.stop"}]')
        self.extensions.mkdir()
        for identity in MODULE.REQUIRED:
            publisher, name = identity.split('.', 1)
            folder = self.extensions / (identity + '-1.0.0')
            folder.mkdir()
            (folder / 'package.json').write_text(json.dumps({'publisher': publisher, 'name': name, 'version': '1.0.0'}))
            (folder / 'debugger.bin').write_bytes(identity.encode())

    def proposal(self):
        return MODULE.plan(self.state, self.extensions, self.cli, self.workspace)

    def test_plan_has_no_side_effects_and_uses_documented_isolated_cli_arguments(self):
        proposal = self.proposal()
        self.assertFalse(self.state.exists())
        self.assertIn('--user-data-dir', proposal['Command'])
        self.assertIn('--extensions-dir', proposal['Command'])
        self.assertNotEqual(proposal['ExtensionsDirectory'], str(self.extensions))
        self.assertFalse(proposal['Launched'])

    def test_prepare_disables_hot_reload_only_in_own_profile_and_copies_user_bundles(self):
        original = {str(path): path.read_bytes() for path in self.extensions.rglob('*') if path.is_file()}
        settings_before = self.user_settings.read_bytes()
        receipt = MODULE.prepare(self.proposal())
        settings = json.loads((Path(receipt['UserDataDirectory']) / 'User/settings.json').read_text())
        self.assertIs(settings['csharp.experimental.debug.hotReload'], False)
        self.assertIs(settings['csharp.debug.hotReloadOnSave'], False)
        self.assertIs(settings['extensions.autoUpdate'], False)
        self.assertEqual(self.user_settings.read_bytes(), settings_before)
        self.assertEqual(original, {str(path): path.read_bytes() for path in self.extensions.rglob('*') if path.is_file()})
        self.assertEqual(len(receipt['CopiedFiles']), 8)

    def test_explicit_disconnect_binding_is_scoped_to_owned_coreclr_profile_and_idempotent(self):
        MODULE.prepare(self.proposal())
        original_settings = self.user_settings.read_bytes()
        original_bindings = self.user_bindings.read_bytes()
        receipt = MODULE.install_disconnect_binding(self.state)
        path = Path(receipt['Path'])
        self.assertTrue(path.is_relative_to(self.state))
        self.assertEqual(json.loads(path.read_text()), [MODULE.DISCONNECT_BINDING])
        self.assertEqual(receipt['Binding']['command'], 'workbench.action.debug.disconnect')
        self.assertEqual(receipt['Binding']['key'], 'ctrl+alt+shift+f12')
        self.assertEqual(receipt['Binding']['when'], "inDebugMode && debugType == 'coreclr'")
        self.assertEqual(MODULE.install_disconnect_binding(self.state), receipt)
        self.assertEqual(self.user_settings.read_bytes(), original_settings)
        self.assertEqual(self.user_bindings.read_bytes(), original_bindings)

    def test_existing_custom_isolated_binding_file_is_never_overwritten(self):
        proposal = self.proposal()
        MODULE.prepare(proposal)
        path = Path(proposal['Root']) / 'user-data/User/keybindings.json'
        original = '[{"key":"f12","command":"user.custom.command"}]'
        path.write_text(original)
        with self.assertRaises(ValueError):
            MODULE.install_disconnect_binding(self.state)
        self.assertEqual(path.read_text(), original)

    def test_disconnect_install_refuses_foreign_receipt_or_enabled_hot_reload(self):
        proposal = self.proposal()
        MODULE.prepare(proposal)
        path = Path(proposal['Root']) / 'user-data/User/settings.json'
        path.write_text(json.dumps(MODULE.SETTINGS | {'csharp.experimental.debug.hotReload': True}))
        with self.assertRaises(ValueError):
            MODULE.install_disconnect_binding(self.state)
        path.write_text(json.dumps(MODULE.SETTINGS))
        receipt_path = Path(proposal['Root']) / 'receipt.json'
        receipt_path.write_text(json.dumps({'Root': str(self.root / 'foreign'), 'Prepared': True}))
        with self.assertRaises(ValueError):
            MODULE.install_disconnect_binding(self.state)

    def test_refuses_existing_profile_without_overwriting_any_files(self):
        proposal = self.proposal()
        MODULE.prepare(proposal)
        sentinel = Path(proposal['Root']) / 'preserve.txt'
        sentinel.write_text('keep')
        with self.assertRaises(ValueError):
            MODULE.prepare(proposal)
        self.assertEqual(sentinel.read_text(), 'keep')

    def test_refuses_missing_bundle_and_relative_paths(self):
        with self.assertRaises(ValueError):
            MODULE.plan(Path('relative'), self.extensions, self.cli, self.workspace)
        (self.extensions / 'ms-dotnettools.csharp-1.0.0/package.json').unlink()
        with self.assertRaises(ValueError):
            self.proposal()

    def test_refuses_profile_escape_and_workspace_or_extension_overlap(self):
        with self.assertRaises(ValueError):
            MODULE.below(self.root / 'outside', self.state.resolve())
        with self.assertRaises(ValueError):
            MODULE.plan(self.workspace, self.extensions, self.cli, self.workspace)
        with self.assertRaises(ValueError):
            MODULE.plan(self.extensions, self.extensions, self.cli, self.workspace)
        proposal = self.proposal() | {'Root': str(self.root / 'outside')}
        with self.assertRaises(ValueError):
            MODULE.prepare(proposal)


if __name__ == '__main__':
    unittest.main()
