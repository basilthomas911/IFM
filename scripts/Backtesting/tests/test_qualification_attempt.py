import json
from pathlib import Path
import subprocess
import tempfile
import unittest

SCRIPTS=Path(__file__).resolve().parents[1]

class InterruptedAttemptTests(unittest.TestCase):
    def test_interrupted_attempt_and_partial_originals_are_preserved_when_selecting_retry(self):
        with tempfile.TemporaryDirectory(prefix='ifm-resume-') as temp:
            root=Path(temp)
            (root/'case').mkdir();(root/'case'/'failed-report.json').write_text('original report')
            (root/'originals').mkdir();(root/'originals'/'partial.json').write_text('original evidence')
            (root/'originals-retry-2').mkdir()
            script=root/'test.ps1'
            script.write_text("param($Root,$Helper)\n$ErrorActionPreference='Stop'\n. $Helper\n"
                "$attempt=New-QualificationAttempt -OutputDirectory $Root -CaseDirectory case -OriginalsName originals\n"
                "$attempt | ConvertTo-Json -Compress\n")
            result=subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(script),
                '-Root',str(root),'-Helper',str(SCRIPTS/'New-QualificationAttempt.ps1')],capture_output=True,text=True,timeout=30)
            self.assertEqual(0,result.returncode,result.stderr)
            selected=json.loads(result.stdout)
            self.assertEqual(root/'case-retry-3',Path(selected['Directory']))
            self.assertEqual(root/'originals-retry-3',Path(selected['Originals']))
            self.assertTrue(Path(selected['Directory']).is_dir())
            self.assertFalse(Path(selected['Originals']).exists())
            self.assertEqual('original report',(root/'case'/'failed-report.json').read_text())
            self.assertEqual('original evidence',(root/'originals'/'partial.json').read_text())

    def test_first_case_failure_leaves_a_resumable_empty_matrix(self):
        with tempfile.TemporaryDirectory(prefix='ifm-matrix-resume-') as temp:
            root=Path(temp);out=root/'matrix'
            names=['AfternoonBullFadeProfit','AfternoonBullFadeLoss','AfternoonBearExtensionProfit','AfternoonBearExtensionLoss']
            # Invalid source deliberately fails before any API/stack/reset operation.
            cases=[dict(QualificationCase=n+'.SingleActor.v2',Source=dict(Sha256='invalid'),Preset=dict(Sha256='invalid'),
                        StartDate='2026-11-04',EndDateInclusive='2026-11-04') for n in names]
            (root/'cases.json').write_text(json.dumps(cases))
            args=['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(SCRIPTS/'Verify-AfternoonLifecycles.ps1'),
                  '-ConfigurationPath',str(root/'absent.json'),'-CasesPath',str(root/'cases.json'),'-OutputDirectory',str(out),'-BaselineOriginals',str(root/'baseline')]
            first=subprocess.run(args,capture_output=True,text=True,timeout=30)
            self.assertNotEqual(0,first.returncode)
            matrix=json.loads((out/'matrix-proof.json').read_text(encoding='utf-8-sig'))
            self.assertEqual([],matrix['Cases']);self.assertEqual(0,matrix['Completed'])
            retry=subprocess.run(args+['-Resume'],capture_output=True,text=True,timeout=30)
            self.assertNotEqual(0,retry.returncode) # Same controlled validation failure, not an existing-directory failure.
            self.assertTrue((out/names[0]).is_dir());self.assertTrue((out/(names[0]+'-retry-2')).is_dir())
            self.assertNotIn('DirectoryExist',retry.stderr)

if __name__=='__main__':unittest.main()
