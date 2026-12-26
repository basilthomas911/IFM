param(
 [Parameter(Mandatory)][string]$ReadyReport,
 [Parameter(Mandatory)][string]$ReleaseMarker,
 [ValidateRange(1,60)][int]$MaximumMinutes=30
)
$ErrorActionPreference='Stop'
$source='D:\Docker\wsl\data\disk\docker_data.vhdx'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$evidence=[IO.Path]::GetFullPath((Join-Path $repo '.artifacts/w13/evidence'))+[IO.Path]::DirectorySeparatorChar
foreach($path in @($ReadyReport,$ReleaseMarker)){
 $absolute=[IO.Path]::GetFullPath($path)
 if(-not $absolute.StartsWith($evidence,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $absolute)){throw 'New owned evidence paths required.'}
 for($at=$absolute;$at;$at=[IO.Path]::GetDirectoryName($at)){
  if((Test-Path -LiteralPath $at)-and((Get-Item -LiteralPath $at -Force).Attributes-band[IO.FileAttributes]::ReparsePoint)){throw 'Linked evidence paths rejected.'}
 }
}
$ready=[IO.Path]::GetFullPath($ReadyReport);$release=[IO.Path]::GetFullPath($ReleaseMarker);$ended=$ready+'.released.json'
if(Test-Path -LiteralPath $ended){throw 'New end receipt required.'}
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($ready))|Out-Null
$before=Get-Item -LiteralPath $source
$lease=[IO.FileStream]::new($source,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
$started=[DateTimeOffset]::UtcNow;$self=[Diagnostics.Process]::GetCurrentProcess()
try{
 $header=[byte[]]::new(1048576);$lease.ReadExactly($header)
 $record=[ordered]@{Schema='IFM.Backtesting.LegacySourceReadFenceLease.v1';SourceImage=$source;SourceImageBytes=$before.Length;SourceLastWriteUtcTicks=$before.LastWriteTimeUtc.Ticks;SourceFirstMiBSha256=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($header));ReadOnlyFileAccess=$true;FileShare='Read';WriteAndDeleteSharingAllowed=$false;ProcessId=$PID;ProcessStartedUtcTicks=$self.StartTime.ToUniversalTime().Ticks;LeaseAcquiredAtUtc=$started;MaximumMinutes=$MaximumMinutes;OriginalDataModified=$false}
 $bytes=[Text.Encoding]::UTF8.GetBytes(($record|ConvertTo-Json -Depth 6))
 $stream=[IO.FileStream]::new($ready,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 try{$stream.Write($bytes);$stream.Flush($true)}finally{$stream.Dispose()}
 Write-Output 'Read-only source lease acquired; write/delete sharing denied. No source content changed.'
 while(-not(Test-Path -LiteralPath $release)-and[DateTimeOffset]::UtcNow-$started-lt[TimeSpan]::FromMinutes($MaximumMinutes)){Start-Sleep -Milliseconds 500}
 $after=Get-Item -LiteralPath $source
 if($after.Length-ne$before.Length-or$after.LastWriteTimeUtc.Ticks-ne$before.LastWriteTimeUtc.Ticks){throw 'Source identity changed while fenced.'}
}
finally{
 $lease.Dispose();$self.Dispose()
 $end=[ordered]@{Schema='IFM.Backtesting.LegacySourceReadFenceRelease.v1';ReadyReport=$ready;ReleasedAtUtc=[DateTimeOffset]::UtcNow;ReleaseRequested=(Test-Path -LiteralPath $release);OriginalDataModified=$false}
 [IO.File]::WriteAllText($ended,($end|ConvertTo-Json -Depth 5))
}
