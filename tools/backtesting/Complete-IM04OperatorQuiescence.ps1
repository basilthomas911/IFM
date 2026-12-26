param([switch]$Execute)
$ErrorActionPreference='Stop'
$taskRoot='D:\IFM\Backtesting\B3-Control\financial-lifecycle-abdca710e7a84dabbb3bd88dd35f24ca'
$archive='D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\operator-quiescence-abdca-31b2264966be4ab78cbff19cf7bc52f2'
function Hash($p){(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()}
function Read($p){Get-Content -LiteralPath $p -Raw|ConvertFrom-Json -Depth 100}
function WriteNew($p,$v){$f=[IO.File]::Open($p,'CreateNew','Write','None');try{$f.Write([Text.UTF8Encoding]::new($false).GetBytes(($v|ConvertTo-Json -Depth 50)));$f.Flush($true)}finally{$f.Dispose()}}
$incomplete=Read (Join-Path $archive 'operator-quiescence-incomplete.json')
$db=Read (Join-Path $archive 'actual-empty-database.json')
if($incomplete.Root -ne $taskRoot -or $incomplete.Failure -ne 'Parent has live children' -or $db.SystemIdentifier -ne '7722991792188011796' -or $db.UserTables -ne 0 -or $db.RuntimeSessions -ne 0){throw 'Original stopped-writer checkpoint required'}
$dump=Join-Path $archive 'complete-private-database.dump'
$f=[IO.File]::OpenRead($dump);try{$b=[byte[]]::new(5);$f.ReadExactly($b);if([Text.Encoding]::ASCII.GetString($b) -ne 'PGDMP'){throw 'Preserved dump required'}}finally{$f.Dispose()}
if((Get-Process -Id 3400,25596,15284 -ErrorAction SilentlyContinue) -or (Get-NetTCPConnection -State Listen -LocalPort 16432,15222 -ErrorAction SilentlyContinue)){throw 'Original private writer or port live'}
$ret=Read (Join-Path $taskRoot 'financial-lifecycle-owner-execution.json.originals-retained.json')
$id=$ret.OriginalController
$parent=Get-Process -Id 14720 -ErrorAction Stop
$handle=$parent.SafeHandle
if($id.ProcessId -ne 14720 -or $parent.StartTime.ToUniversalTime().Ticks -ne 639337459669245984 -or $parent.Path -ne $id.ExecutablePath -or (Hash $parent.Path) -ne '45952d8e1c1b6eabdd8dc00814a3752e68363fc82f40491c46f49f689d56e5a9'){throw 'Original idle parent identity required'}
$children=@(Get-CimInstance Win32_Process -Filter 'ParentProcessId=14720')
if($children.Count -ne 1 -or $children[0].ProcessId -ne 6768 -or $children[0].ExecutablePath -ne 'C:\Windows\system32\conhost.exe' -or [Math]::Abs(($children[0].CreationDate.ToUniversalTime()-$parent.StartTime.ToUniversalTime()).TotalSeconds) -gt 1){throw 'Only original Windows console child permitted'}
if((Get-AuthenticodeSignature -LiteralPath $children[0].ExecutablePath).Status -ne 'Valid'){throw 'Signed Windows console required'}
$ledger=@{};Get-ChildItem -LiteralPath (Join-Path $taskRoot 'financial-lifecycle-controller') -Recurse -File -Filter '*.json'|ForEach-Object {$ledger[$_.FullName]=Hash $_.FullName}
if(-not $Execute){@{Validated=$true;Parent=14720;OnlyChild='Original signed Windows console';WritersStopped=$true;ProcessesStopped=0}|ConvertTo-Json;return}
$parent.Kill();if(-not $parent.WaitForExit(10000)){throw 'Idle parent did not exit'}
foreach($p in $ledger.Keys){if((Hash $p) -ne $ledger[$p]){throw 'Original controller ledger changed'}}
$copyRoot=Join-Path $archive 'retained-files';$null=[IO.Directory]::CreateDirectory($copyRoot)
$copies=[Collections.Generic.List[object]]::new();$q=[Collections.Generic.Queue[string]]::new();$q.Enqueue($taskRoot)
while($q.Count){foreach($source in Get-ChildItem -LiteralPath $q.Dequeue() -Force){if($source.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked source refused'};if($source.PSIsContainer){$q.Enqueue($source.FullName);continue};$relative=[IO.Path]::GetRelativePath($taskRoot,$source.FullName);if($relative.StartsWith('..') -or [IO.Path]::IsPathFullyQualified($relative)){throw 'Copy escaped root'};$dest=Join-Path $copyRoot $relative;$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest));Copy-Item -LiteralPath $source.FullName -Destination $dest;$sha=Hash $source.FullName;if((Hash $dest) -ne $sha){throw 'Copy mismatch'};$copies.Add(@{RelativePath=$relative;Bytes=$source.Length;Sha256=$sha})}}
WriteNew (Join-Path $archive 'retained-files-manifest.json') $copies.ToArray()
$proof=@{Contract='IM04.ConstructionOperatorQuiescence.v1';Root=$taskRoot;RunId=$incomplete.RunId;OperatorQuiesced=$true;OriginalManagedDisposeJoined=$false;FinalPhysicalJoined=$true;FinancialReconciledClaimed=$false;ControllerRetirementClaimed=$false;OriginalFailedUnjoinedLedgerUnchanged=$true;DatabasesDropped=$false;FilesDeleted=$false;AllRemainingFilesCopied=$true;OriginalFilesRetainedInPlace=$true;Dump=$dump;DumpSha256=(Hash $dump);FilesCopied=$copies.Count;ActualEmptyDatabase=$db;PrivateNatsStopped=$true;PrivatePostgresStopped=$true;ExactIdleParentStoppedAfterWriters=$true;OriginalSignedConsoleOnly=$true;SourceSha256=(Hash $PSCommandPath)}
WriteNew (Join-Path $archive 'operator-quiescence-proof.json') $proof
$proof|ConvertTo-Json -Depth 10
