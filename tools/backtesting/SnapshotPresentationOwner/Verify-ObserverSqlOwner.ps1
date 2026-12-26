param([Parameter(Mandatory)][string]$OwnerDll,[Parameter(Mandatory)][string]$OwnerSha256,[Parameter(Mandatory)][string]$ActualProbeResult,[Parameter(Mandatory)][string]$ResultSha256,[Parameter(Mandatory)][string]$NewOutput)
$ErrorActionPreference='Stop'
function Pin($p){$i=Get-Item -LiteralPath $p;[ordered]@{Path=$i.FullName;Bytes=$i.Length;Sha256=(Get-FileHash -LiteralPath $p).Hash.ToLowerInvariant()}}
if(Test-Path -LiteralPath $NewOutput){throw 'New immutable output required'}
$owner=Pin $OwnerDll;$result=Pin $ActualProbeResult;if($owner.Sha256-cne$OwnerSha256-or$result.Sha256-cne$ResultSha256){throw 'Observer proof pin mismatch'}
$actual=Get-Content -LiteralPath $ActualProbeResult -Raw|ConvertFrom-Json
if(-not$actual.Passed-or$actual.Contract-cne'SP17.ActualReadonlyObserverSql.v1'-or@($actual.CleanupFailures).Count-ne0){throw 'Actual SQL probe not accepted'}
# Metadata-only constant access; no controller constructor, host, strategy or SQL invocation.
$assembly=[Reflection.Assembly]::LoadFile($owner.Path)
$sql=$assembly.GetType('Ifm.SnapshotPresentationOwner.PresentationObservationSql',$true).GetField('IdentityAndSequences').GetRawConstantValue()
$bytes=[Text.Encoding]::UTF8.GetBytes($sql);$hash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes))
if($hash-cne$actual.SqlSha256){throw 'Actual SQL is not byteexact selected query owner'}
[ordered]@{Schema='SP17.ActualSqlToSelectedControllerBinding.v1';Accepted=$true;ActualSqlProbe=$result;SelectedControllerOwner=$owner;SqlSha256=$hash;ActualModuleMvid=$assembly.ManifestModule.ModuleVersionId.ToString();MetadataOnly=$true;InfrastructureInvoked=$false;Scope='Exact query-constant compatibility only; full presentation invocation remains separate'}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $NewOutput
