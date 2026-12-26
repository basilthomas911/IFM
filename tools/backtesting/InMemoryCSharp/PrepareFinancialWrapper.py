"""Derive the existing case-specific wrapper with the stricter IM whole-case budget.

The original wrapper remains immutable. Financial isolation, origin, join, oracle and
retirement checks are retained; this changes only explicit profile selection and timing.
"""
import argparse
import hashlib
from pathlib import Path

def prepare(source,sha256,destination):
    source=Path(source).resolve(strict=True);destination=Path(destination).resolve()
    data=source.read_bytes()
    if hashlib.sha256(data).hexdigest()!=sha256: raise ValueError('Original wrapper pin changed')
    text=data.decode('utf-8-sig')
    old="if($resource.totalAttemptPhysicalSeconds -ne 1800 -or $resource.cleanupReservePhysicalSeconds -ne 60 -or $resource.limits.processMemoryBytes -ne 4294967296){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_FINITE_BUDGET_REQUIRED'}"
    if text.count(old)!=1: raise ValueError('Exact reviewed budget guard not found')
    strict="if($resource.totalAttemptPhysicalSeconds -ne 120 -or $resource.cleanupReservePhysicalSeconds -ne 45 -or $resource.fixturePreparationBudget.value -ne 75 -or $resource.limits.phaseTimeout.value -ne 75 -or $resource.limits.processMemoryBytes -ne 4294967296){throw 'IM.FINANCIAL.WHOLE_CASE_BUDGET_REQUIRED'}"
    strict+="\n$imStatic=Read-CheckedJson $infrastructure.StaticInputs.Path\nif($imStatic.InMemoryPreparedReplay -ne $true -or -not $imStatic.PreparedMarketPublications){throw 'IM.FINANCIAL.EXPLICIT_PREPARED_PROFILE_REQUIRED'}\nRequire-Pin $imStatic.PreparedMarketPublications\nif(@($allPins|Where-Object {Same-Pin $_ $imStatic.PreparedMarketPublications}).Count -ne 1){throw 'IM.FINANCIAL.CLOSED_PUBLICATION_PIN_REQUIRED'}"
    text=text.replace(old,strict)
    helper=str(source.parent).replace("'","''")
    text=text.replace('$PSScriptRoot','$originalHelperRoot')
    lines=text.splitlines()
    if not lines[0].startswith('param('): raise ValueError('Expected original parameter declaration')
    lines.insert(1,"$originalHelperRoot='"+helper+"'\n$imCaseClock=[Diagnostics.Stopwatch]::StartNew()")
    text='\n'.join(lines)+'\n'
    text=text.replace('$timer=[Diagnostics.Stopwatch]::StartNew()','$timer=$imCaseClock')
    anchor=" if($assertionPath -and (Test-Path -LiteralPath $assertionPath))"
    if text.count(anchor)!=1: raise ValueError('Expected finalization anchor')
    text=text.replace(anchor," if($timer.Elapsed.TotalSeconds -gt 120 -and -not $failure){$failure='IM.FINANCIAL.WHOLE_CASE_120_SECOND_DEADLINE_EXCEEDED'}\n"+anchor)
    destination.parent.mkdir(parents=True,exist_ok=True)
    with destination.open('x',encoding='utf-8',newline='\n') as output: output.write(text)
    print(hashlib.sha256(destination.read_bytes()).hexdigest())

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--source',required=True);p.add_argument('--source-sha256',required=True);p.add_argument('--new-output',required=True)
    a=p.parse_args();prepare(a.source,a.source_sha256,a.new_output)
