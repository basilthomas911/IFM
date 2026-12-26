param([Parameter(Mandatory)][string]$EvidenceRoot)
$ErrorActionPreference='Stop'
$wrapper=Join-Path $PSScriptRoot '../Invoke-SP11bPrivateNormalAudit.ps1'
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile((Resolve-Path $wrapper),[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'WRAPPER_PARSE_FAILED'}
$fn=$ast.Find({param($n)$n-is[Management.Automation.Language.FunctionDefinitionAst]-and$n.Name-ceq'Invoke-NormalAuditCleanupEvidence'},$true)
Invoke-Expression $fn.Extent.Text
New-Item -ItemType Directory -Path $EvidenceRoot|Out-Null
$rows=@()
foreach($case in @(@('original','cleanup'),@('','cleanup'),@('original',''),@('',''))){
 $file=Join-Path $EvidenceRoot ([Guid]::NewGuid().ToString('N')+'.json')
 $r=Invoke-NormalAuditCleanupEvidence $case[0] {if($case[1]){throw $case[1]}} {param($primary,$cleanup)[ordered]@{Primary=$primary;Cleanup=@($cleanup)}|ConvertTo-Json|Set-Content $file}
 $read=Get-Content $file -Raw|ConvertFrom-Json
 if($read.Primary-cne$case[0]-or$read.Cleanup.Count-ne[bool]$case[1]-or$r.CleanupFailures.Count-ne[bool]$case[1]){throw 'PRESERVATION_ASSERT_FAILED'}
 $rows+=@{Primary=$read.Primary;Cleanup=$read.Cleanup;File=$file;Sha256=(Get-FileHash $file).Hash.ToLowerInvariant()}
}
[ordered]@{Schema='IFM.NormalAudit.WrapperCleanupGuards.v1';Passed=4;Wrapper=(Get-FileHash $wrapper).Hash.ToLowerInvariant();Cases=$rows;InfrastructureInvoked=$false}|ConvertTo-Json -Depth 10|Set-Content (Join-Path $EvidenceRoot 'qualification.json')
Get-FileHash (Join-Path $EvidenceRoot 'qualification.json')
