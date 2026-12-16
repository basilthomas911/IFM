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
        run='11111111-1111-1111-1111-111111111111'
        execution=dict(Version=1,Route='SingleActorNativeSession.v1',Reconciled=True,Differences=[],
            Native=dict(Completed=True,RunId=run,Generation=1,WorkerGenerationId='22222222-2222-2222-2222-222222222222',InputFrames=100,DefinitionSha256='a'*64,Contract='ES20261218'),
            ExactContract='ES20261218',GrantId='33333333-3333-3333-3333-333333333333',GrantSourceEventId=42,ActorLane='Emulator/Replay/ES/Daily',OwnerEpoch=1,
            ActualOpeningOrders=1,ActualClosingOrders=1,ClosedPositions=1,PositionIds=['actual-position'],OriginalActorSourceEventIds=[43,44],OpeningWorkflowIds=['44444444-4444-4444-4444-444444444444'])
        single=dict(good,Version=2,ObservedBusinessAuthorities=1,ExpectedOrders=0,ExpectedPositions=0,SingleActorExecution=execution)
        cases.append(dict(Name='validSingleActor',Proof=single,Expected=True))
        for field,value in [('Reconciled',False),('Route','Legacy'),('ActualOpeningOrders',True),('ActualClosingOrders',0),
                ('ClosedPositions',0),('GrantSourceEventId',0),('OwnerEpoch',0),('OriginalActorSourceEventIds',[43,43]),
                ('OriginalActorSourceEventIds',[43]),('OriginalActorSourceEventIds',[43,0]),('PositionIds',[]),('OpeningWorkflowIds',[])]:
            proof=copy.deepcopy(single);proof['SingleActorExecution'][field]=value
            cases.append(dict(Name='single-'+field+str(value),Proof=proof,Expected=False))
        for field,value in [('Completed',False),('RunId','55555555-5555-5555-5555-555555555555'),('Generation',2),('InputFrames',0),('Contract','ES20270319')]:
            proof=copy.deepcopy(single);proof['SingleActorExecution']['Native'][field]=value
            cases.append(dict(Name='native-'+field,Proof=proof,Expected=False))
        helper=source[source.index('function Test-NonemptyGuid'):source.index('$scope = if')]
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp);(root/'cases.json').write_text(json.dumps(cases));(root/'guard.ps1').write_text(guard)
            (root/'test.ps1').write_text("param($Root)\nSet-StrictMode -Version Latest\n$ErrorActionPreference='Stop'\n"+helper+"\n$accepted=[pscustomobject]@{RunId='"+run+"';Generation=1};$financial=[pscustomobject]@{EstablishedTrades=1;ClosedTrades=1}\n$guard=[scriptblock]::Create((Get-Content ($Root+'/guard.ps1') -Raw))\nforeach($case in (Get-Content ($Root+'/cases.json') -Raw|ConvertFrom-Json)) { $output=[pscustomobject]@{Results=[pscustomobject]@{Subscriptions=$case.Proof}}; $passed=$false;try{ & $guard; $passed=$true }catch{}; if($passed -ne $case.Expected){throw ('Unexpected acceptance: '+$case.Name)} }\nWrite-Output 'All driver proof cases passed'\n")
            result=subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(root/'test.ps1'),'-Root',str(root)],capture_output=True,text=True,timeout=30)
            self.assertEqual(0,result.returncode,result.stderr)
            self.assertIn('All driver proof cases passed',result.stdout)

if __name__=='__main__':unittest.main()
