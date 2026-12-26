$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$wrapper=Join-Path $repo 'tools/backtesting/Invoke-SP11bPrivateNormalAudit.ps1'
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$tokens,[ref]$errors);if($errors.Count){throw 'PARSE_FAILED'}
$node=@($ast.FindAll({param($n)$n-is[Management.Automation.Language.TryStatementAst]-and$n.Finally-and$n.Finally.Extent.Text.Contains('Dispose')},$true)|Sort-Object {$_.Finally.Extent.Text.Length})[0]
if(-not$node){throw 'ACTUAL_DISPOSE_FINALLY_REQUIRED'};$text=$node.Finally.Extent.Text;$block=[ScriptBlock]::Create($text.Substring(1,$text.Length-2))
$process=$null;&$block
$process=[IO.MemoryStream]::new();&$block;if($process.CanRead){throw 'ACTUAL_DISPOSE_NOT_CALLED'}
$root=Join-Path $repo ('.artifacts/sp11b/wrapper-dispose-guards/'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'));New-Item -ItemType Directory $root|Out-Null
[ordered]@{Schema='IFM.NormalAudit.ActualWrapperDisposeGuards.v1';Passed=2;Failed=0;WrapperSha256=(Get-FileHash $wrapper).Hash.ToLowerInvariant();ActualFinallySource=$text;NullProcessDidNotThrow=$true;RealDisposableClosed=$true;InfrastructureInvoked=$false}|ConvertTo-Json -Depth 6|Set-Content (Join-Path $root 'qualification.json')
Get-FileHash (Join-Path $root 'qualification.json')