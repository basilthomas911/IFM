param([Parameter(Mandatory)][string]$Original,[Parameter(Mandatory)][string]$Optimized,[Parameter(Mandatory)][string]$NewRoot)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $NewRoot){throw 'Fresh test directory required'}
$null=[IO.Directory]::CreateDirectory($NewRoot)
function Functions([string]$Path){$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($Path,[ref]$tokens,[ref]$errors);if($errors.Count){throw 'Wrapper syntax error'};return (($ast.FindAll({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)|ForEach-Object {$_.Extent.Text})-join "`n")}
$old=New-Module -Name OriginalPinGuards -ScriptBlock ([scriptblock]::Create((Functions $Original)))
$fast=New-Module -Name FastPinGuards -ScriptBlock ([scriptblock]::Create((Functions $Optimized)))
$rows=[Collections.Generic.List[object]]::new()
function Pin([string]$Path){[pscustomobject]@{Path=[IO.Path]::GetFullPath($Path);Bytes=([IO.FileInfo]::new($Path)).Length;Sha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($Path)))}}
function Check([string]$Name,$Value,[bool]$Expected){
 $outcomes=@();foreach($module in @($old,$fast)){$accepted=$true;try{& $module {param($pin)Require-Pin $pin} $Value}catch{$accepted=$false};$outcomes+=$accepted}
 if($outcomes[0] -ne $Expected -or $outcomes[1] -ne $Expected){throw "Guard equivalence failed: $Name"};$rows.Add([pscustomobject]@{Name=$Name;OriginalAccepted=$outcomes[0];OptimizedAccepted=$outcomes[1];Passed=$true})
}
$file=Join-Path $NewRoot 'value.bin';[IO.File]::WriteAllBytes($file,[byte[]](1,2,3,4));$pin=Pin $file
Check ValidPin $pin $true
Check ChangedLength ([pscustomobject]@{Path=$pin.Path;Bytes=3;Sha256=$pin.Sha256}) $false
Check ChangedHash ([pscustomobject]@{Path=$pin.Path;Bytes=4;Sha256=('0'*64)}) $false
Check RelativePath ([pscustomobject]@{Path='value.bin';Bytes=4;Sha256=$pin.Sha256}) $false
Check InvalidHashShape ([pscustomobject]@{Path=$pin.Path;Bytes=4;Sha256='wrong'}) $false
Check OversizedDeclaredPin ([pscustomobject]@{Path=$pin.Path;Bytes=536870913;Sha256=$pin.Sha256}) $false
Check MissingFile ([pscustomobject]@{Path=(Join-Path $NewRoot 'absent.bin');Bytes=4;Sha256=$pin.Sha256}) $false
$directory=Join-Path $NewRoot 'real';$null=[IO.Directory]::CreateDirectory($directory);[IO.File]::WriteAllBytes((Join-Path $directory 'value.bin'),[byte[]](1,2,3,4))
$junction=Join-Path $NewRoot 'linked';$null=New-Item -ItemType Junction -Path $junction -Target $directory
$linkPin=[pscustomobject]@{Path=(Join-Path $junction 'value.bin');Bytes=4;Sha256=$pin.Sha256};Check ReparseAncestor $linkPin $false
# Hashes are rechecked on every invocation: no previous success hides mutation.
[IO.File]::WriteAllBytes($file,[byte[]](4,3,2,1));Check ChangedAfterSuccessfulCheck $pin $false
[IO.File]::WriteAllBytes($file,[byte[]](1,2,3,4));Check RestoredExactBytes $pin $true
& $fast {param($p)$script:imClosedPins=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal);$script:imClosedPins.Add($p.Path,$p)} $pin
foreach($test in @(@('ExactClosedMember',$pin,$true),@('WrongClosedBytes',[pscustomobject]@{Path=$pin.Path;Bytes=5;Sha256=$pin.Sha256},$false),@('WrongClosedHash',[pscustomobject]@{Path=$pin.Path;Bytes=4;Sha256=('0'*64)},$false),@('CaseDifferentClosedPath',[pscustomobject]@{Path=$pin.Path.ToUpperInvariant();Bytes=4;Sha256=$pin.Sha256},$false))){
 $expected=@($pin|Where-Object {$_.Path -ceq $test[1].Path -and $_.Bytes -eq $test[1].Bytes -and $_.Sha256 -ceq $test[1].Sha256}).Count -eq 1
 $actual=& $fast {param($p)Test-ClosedPin $p} $test[1]
 if($actual -ne $test[2] -or $actual -ne $expected){throw "Closed roster equivalence failed: $($test[0])"};$rows.Add([pscustomobject]@{Name=$test[0];OriginalAccepted=$expected;OptimizedAccepted=$actual;Passed=$true})
}
$held=[IO.File]::Open($file,'Open','Read','Read');$writeRejected=$false;try{try{[IO.File]::WriteAllBytes($file,[byte[]](9,9,9,9))}catch{$writeRejected=$true}}finally{$held.Dispose()};if(-not $writeRejected){throw 'Held-file mutation was not refused'}
foreach($anchor in @('foreach($pin in $allPins){$held.Add([IO.File]::Open($pin.Path,''Open'',''Read'',''Read''))}','foreach($file in $held){$file.Dispose()}')){if(-not ([IO.File]::ReadAllText($Original).Contains($anchor)) -or -not ([IO.File]::ReadAllText($Optimized).Contains($anchor))){throw 'Held-file lifecycle changed'}}
$rows.Add([pscustomobject]@{Name='HeldFileProtectionAndLifetimeUnchanged';OriginalAccepted=$true;OptimizedAccepted=$true;Passed=$true})
[ordered]@{Schema='IM.FastFinancialPinGuards.Qualification.v1';Passed=$true;Checks=@($rows);InfrastructureStarted=$false;FinancialExecution=$false}|ConvertTo-Json -Depth 6|Tee-Object -FilePath (Join-Path $NewRoot 'result.json')
