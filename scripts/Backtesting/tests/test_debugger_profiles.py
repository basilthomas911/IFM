"""Debugger selection guards only; no process is launched or attached."""
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[3]


class BacktestingDebuggerProfileTests(unittest.TestCase):
    def setUp(self):
        self.launch = json.loads((ROOT / '.vscode/launch.json').read_text(encoding='utf-8-sig'))

    def test_native_helper_requires_explicit_process_selection_and_exact_source(self):
        helpers = [item for item in self.launch['configurations']
                   if item['name'] == '_IFM: Backtesting native child (attach verified PID)']
        self.assertEqual(len(helpers), 1)
        helper = helpers[0]
        self.assertEqual(helper['type'], 'cppvsdbg')
        self.assertEqual(helper['request'], 'attach')
        self.assertEqual(helper['processId'], '${command:pickProcess}')
        self.assertIs(helper['requireExactSource'], True)
        self.assertIs(helper['presentation']['hidden'], True)
        for key in ['program', 'processName', 'preLaunchTask', 'postDebugTask', 'args', 'env', 'environment']:
            self.assertNotIn(key, helper)

    def test_only_two_public_profiles_and_neither_auto_attaches_a_child(self):
        public = [item['name'] for item in self.launch['configurations']
                  if not item.get('presentation', {}).get('hidden', False)]
        compounds = [item for item in self.launch['compounds']
                     if not item.get('presentation', {}).get('hidden', False)]
        public += [item['name'] for item in compounds]
        self.assertEqual(public, ['Backtesting: API + Rust eGui + Rust Market Data',
                                  'API + Rust eGui + Rust Market Data (Development)'])
        native = '_IFM: Backtesting native child (attach verified PID)'
        self.assertTrue(all(native not in item['configurations'] for item in compounds))
        self.assertEqual(compounds[0]['configurations'], ['_IFM: Backtesting control host (compound)'])

    def test_managed_helper_uses_only_supported_attach_fields_not_invented_hot_reload_flags(self):
        helper = next(item for item in self.launch['configurations']
                      if item['name'] == '_IFM: Backtesting managed worker (attach verified PID; isolated profile)')
        self.assertEqual(helper['type'], 'coreclr')
        self.assertEqual(helper['request'], 'attach')
        self.assertEqual(helper['processId'], '${command:pickProcess}')
        self.assertIs(helper['requireExactSource'], True)
        self.assertIs(helper['presentation']['hidden'], True)
        for key in ['hotReloadEnabled', 'enableHotReload', 'hotReload', 'program', 'preLaunchTask', 'postDebugTask', 'env']:
            self.assertNotIn(key, helper)


if __name__ == '__main__':
    unittest.main()
