"""Execute the actual driver's pure final-proof guard; no HTTP/stack/order calls."""
import copy
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

class DriverSubscriptionProofTests(unittest.TestCase):
    def test_actual_driver_guard_requires_complete_flat_semantic_ownership_proof(self):
        scripts=Path(__file__).resolve().parents[1]
        source=(scripts/'Verify-IFMBacktestingRun.ps1').read_text()
        start=source.index('    $subscriptions = $output.Results.Subscriptions')
        end=source.index('    foreach ($policy in $RequiredClosedPolicies)',start)
        guard=source[start:end]
        good=dict(Version=1,Reconciled=True,Differences=[],ObservedBusinessAuthorities=3,
            ExpectedWorkflows=1,ExpectedOrders=1,ExpectedPositions=1,UnknownAuthorities=0,
            ActiveBusinessLeases=0,PendingHandoffs=0,PendingProjectionEvents=0,RejectedProjectionEvents=0,PendingOutbox=0)
        cases=[dict(Name='valid',Proof=good,Expected=True),dict(Name='missing',Proof=None,Expected=False)]
        for field,value in [('Version',True),('Reconciled','true'),('Differences',None),('Differences',['unknown']),
                ('ExpectedWorkflows',0),('ExpectedOrders',0),('ExpectedPositions',0),('ObservedBusinessAuthorities',2),
                ('UnknownAuthorities',1),('ActiveBusinessLeases',1),('PendingHandoffs',1),('PendingProjectionEvents',1),
                ('RejectedProjectionEvents',1),('RejectedProjectionEvents',True),('RejectedProjectionEvents',-1),('PendingOutbox',1),('ExpectedOrders',True),('ExpectedOrders',-1)]:
            proof=copy.deepcopy(good);proof[field]=value
            cases.append(dict(Name=field+str(value),Proof=proof,Expected=False))
        absent=copy.deepcopy(good);del absent['RejectedProjectionEvents']
        cases.append(dict(Name='missingRejected',Proof=absent,Expected=False))
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp);(root/'cases.json').write_text(json.dumps(cases));(root/'guard.ps1').write_text(guard)
            (root/'test.ps1').write_text("param($Root)\nSet-StrictMode -Version Latest\n$ErrorActionPreference='Stop'\n$guard=[scriptblock]::Create((Get-Content ($Root+'/guard.ps1') -Raw))\nforeach($case in (Get-Content ($Root+'/cases.json') -Raw|ConvertFrom-Json)) { $output=[pscustomobject]@{Results=[pscustomobject]@{Subscriptions=$case.Proof}}; $accepted=$false;try{ & $guard; $accepted=$true }catch{}; if($accepted -ne $case.Expected){throw ('Unexpected acceptance: '+$case.Name)} }\nWrite-Output 'All driver proof cases passed'\n")
            result=subprocess.run(['powershell.exe','-NoProfile','-File',str(root/'test.ps1'),'-Root',str(root)],capture_output=True,text=True,timeout=30)
            self.assertEqual(0,result.returncode,result.stderr)
            self.assertIn('All driver proof cases passed',result.stdout)

if __name__=='__main__':unittest.main()
