"""Execute the real PowerShell join regression without starting services."""
from pathlib import Path
import shutil
import subprocess
import unittest


class BacktestingWorkerJoinTests(unittest.TestCase):
    @unittest.skipUnless(shutil.which("pwsh"), "PowerShell is required for the Windows verifier")
    def test_actual_worker_join_fences_and_original_deadline(self):
        script = Path(__file__).with_name("Test-BacktestingWorkerJoin.ps1")
        result = subprocess.run(
            [shutil.which("pwsh"), "-NoProfile", "-File", str(script)],
            capture_output=True, text=True, timeout=15,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Passed 5 worker-join regression cases", result.stdout)


if __name__ == "__main__":
    unittest.main()
