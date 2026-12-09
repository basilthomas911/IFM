"""Freeze mechanics only: synthetic bytes are never executed as an engine."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

SCRIPT = Path(__file__).resolve().parents[1] / 'Freeze-IFMBacktestingEngine.ps1'
SHELL = shutil.which('pwsh') or shutil.which('powershell')


@unittest.skipUnless(SHELL, 'PowerShell is required for the actual script.')
class EngineArchiveTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(prefix='ifm-engine-freeze-test-')
        self.root = Path(self.directory.name).resolve()
        self.assertTrue(self.root.is_relative_to(Path(tempfile.gettempdir()).resolve()))
        self.source = self.root / 'synthetic-not-executable.bin'
        self.original = b'synthetic archive test bytes; never execute'
        self.source.write_bytes(self.original)
        self.digest = hashlib.sha256(self.original).hexdigest()
        self.state = self.root / 'dedicated-state'

    def tearDown(self):
        self.assertTrue(self.root.is_relative_to(Path(tempfile.gettempdir()).resolve()))
        self.directory.cleanup()

    def freeze(self, digest=None):
        return subprocess.run([SHELL, '-NoLogo', '-NoProfile', '-File', str(SCRIPT),
                               '-ExecutablePath', str(self.source), '-ExpectedSha256', digest or self.digest,
                               '-StateRoot', str(self.state)], capture_output=True, text=True, timeout=30)

    def test_freeze_copies_bytes_and_retry_preserves_existing_artifact(self):
        first = self.freeze()
        self.assertEqual(0, first.returncode, first.stderr)
        receipt = json.loads(first.stdout)
        archived = Path(receipt['Path'])
        self.assertEqual(self.original, archived.read_bytes())
        self.assertEqual(self.digest, receipt['Sha256'])
        self.assertEqual(len(self.original), receipt['Bytes'])
        modified = archived.stat().st_mtime_ns
        again = self.freeze()
        self.assertEqual(0, again.returncode, again.stderr)
        self.assertEqual(receipt, json.loads(again.stdout))
        self.assertEqual(modified, archived.stat().st_mtime_ns)
        self.source.write_bytes(b'later mutable build output')
        self.assertEqual(self.original, archived.read_bytes())

    def test_wrong_qualified_hash_fails_before_creating_state(self):
        result = self.freeze('a' * 64)
        self.assertNotEqual(0, result.returncode)
        self.assertFalse(self.state.exists())

    def test_changed_archive_is_never_overwritten_or_accepted(self):
        first = self.freeze()
        self.assertEqual(0, first.returncode, first.stderr)
        archived = Path(json.loads(first.stdout)['Path'])
        archived.write_bytes(b'tampered artifact')
        result = self.freeze()
        self.assertNotEqual(0, result.returncode)
        self.assertEqual(b'tampered artifact', archived.read_bytes())
        self.assertFalse(list(archived.parent.glob('*.pending')))


if __name__ == '__main__':
    unittest.main()
