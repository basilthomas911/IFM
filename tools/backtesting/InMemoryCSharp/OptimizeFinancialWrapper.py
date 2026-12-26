"""Derive a wrapper with equivalent pin checks and indexed closed-roster lookup.

Never edits the original wrapper or starts a financial owner. Every Require-Pin
call still walks every ancestor and freshly checks file length and SHA256.
"""
import argparse
import hashlib
from pathlib import Path

FAST_PIN = r'''function Require-Pin($pin){
 if(-not $pin -or -not [IO.Path]::IsPathFullyQualified($pin.Path) -or $pin.Bytes -lt 1 -or $pin.Bytes -gt 536870912 -or $pin.Sha256 -cnotmatch '^[0-9a-f]{64}$'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.BOUNDED_ABSOLUTE_PIN_REQUIRED'}
 $path=[IO.Path]::GetFullPath($pin.Path)
 for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){
  if(([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.LINK_FORBIDDEN'}
 }
 $item=[IO.FileInfo]::new($path)
 if(($item.Attributes -band [IO.FileAttributes]::Directory) -or $item.Length -ne $pin.Bytes){throw ('FINANCIAL.LIFECYCLE.WRAPPER.CHANGED_PIN: '+$path)}
 $stream=[IO.File]::Open($path,'Open','Read','Read')
 try{$digest=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream))}finally{$stream.Dispose()}
 if($digest -cne $pin.Sha256){throw ('FINANCIAL.LIFECYCLE.WRAPPER.CHANGED_PIN: '+$path)}
}
'''
ROSTER = r'''$imClosedPins=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
foreach($pin in $allPins){$imClosedPins.Add([string]$pin.Path,$pin)}
function Test-ClosedPin($pin){
 if(-not $pin){return $false};$found=$null
 if(-not $imClosedPins.TryGetValue([string]$pin.Path,[ref]$found)){return $false}
 return (Same-Pin $found $pin)
}
'''


def derive(source, output, profile=False):
    source, output = Path(source).resolve(strict=True), Path(output).resolve()
    text = source.read_text(encoding='utf-8-sig')
    start, end = text.index('function Require-Pin($pin){'), text.index('function Join-Consoles(')
    original = text[start:end]
    for required in ('IsPathFullyQualified', '536870912', 'ReparsePoint', 'Get-FileHash'):
        if required not in original:
            raise ValueError('Exact original complete pin guard required')
    text = text[:start] + FAST_PIN + text[end:]
    roster = '$allPins=@($criticalPins+@($gate.Pins)|Sort-Object -Property Path -Unique)'
    if text.count(roster) != 1:
        raise ValueError('Exact original deduplicated closed roster required')
    text = text.replace(roster, roster + '\n' + ROSTER)
    replacements = {
        '@($allPins|Where-Object{Same-Pin $_ $prototype.InfrastructureAdmission}).Count -ne 1': '-not (Test-ClosedPin $prototype.InfrastructureAdmission)',
        '@($allPins|Where-Object{Same-Pin $_ $member}).Count -ne 1': '-not (Test-ClosedPin $member)',
        '@($allPins|Where-Object {Same-Pin $_ $imStatic.PreparedMarketPublications}).Count -ne 1': '-not (Test-ClosedPin $imStatic.PreparedMarketPublications)',
    }
    for old, new in replacements.items():
        if text.count(old) != 1:
            raise ValueError('Exact original membership guard required: ' + old)
        text = text.replace(old, new)
    # All actual-file rechecks, ancestor walks, held handles, bounds, deadlines,
    # policy guards, financial verification and cleanup remain unchanged.
    if profile:
        text = instrument(text)
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('x', encoding='utf-8', newline='\n') as stream:
        stream.write(text)
    print(hashlib.sha256(output.read_bytes()).hexdigest())


def instrument(text):
    text = text.replace("$ErrorActionPreference='Stop'", "$ErrorActionPreference='Stop'\n$imMarks=[Collections.Generic.List[object]]::new();$imStageClock=[Diagnostics.Stopwatch]::StartNew();function Mark-IM([string]$Name){$imMarks.Add([pscustomobject]@{Stage=$Name;ElapsedMilliseconds=$imStageClock.Elapsed.TotalMilliseconds})}")
    for anchor, name in [('$gate=Read-CheckedJson $gatePath', 'GateRead'),
                         ('foreach($pin in $allPins){Require-Pin $pin}', 'AllPinsVerified'),
                         ('$case=Read-CheckedJson $gate.Case.Path', 'CaseRead'),
                         ('Require-ProfitLifecycleCase $case $infrastructure $allPins $gate.Role $gate.Case.Path', 'CaseStrategyValidated'),
                         ('$child=Read-CheckedJson $gate.ChildPackage.Path', 'PackageManifestsRead'),
                         ("foreach($member in @($parent.Files)+@($child.Files)){if(-not (Test-ClosedPin $member)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.COMPLETE_PACKAGE_ROSTER_REQUIRED'}}", 'PackageRosterValidated')]:
        if text.count(anchor) != 1:
            raise ValueError('Exact profiling anchor required')
        text = text.replace(anchor, anchor + "\nMark-IM '" + name + "'")
    old = 'if(-not $Execute){[ordered]@{ValidatedOnly=$true;InfrastructureStarted=$false;LifecycleExecuted=$false;Pins=@($gate.Pins).Count}|ConvertTo-Json;return}'
    if text.count(old) != 1:
        raise ValueError('Exact metadata-only return required')
    return text.replace(old, "if(-not $Execute){Mark-IM 'FinalPreflight';[ordered]@{ValidatedOnly=$true;InfrastructureStarted=$false;LifecycleExecuted=$false;Pins=@($gate.Pins).Count;Stages=@($imMarks)}|ConvertTo-Json -Depth 5;return}")


if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('--source', required=True)
    p.add_argument('--new-output', required=True)
    p.add_argument('--profile', action='store_true')
    args = p.parse_args()
    derive(args.source, args.new_output, args.profile)
