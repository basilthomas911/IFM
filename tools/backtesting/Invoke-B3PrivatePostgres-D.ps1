param([Parameter(Mandatory)][ValidateSet('Start','Stop')][string]$Action,
      [Parameter(Mandatory)][string]$ComponentRoot,
      [ValidateRange(0,65535)][int]$Port=0)
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Require-B3DParent([string]$DeclaredParent){
 if(-not [IO.Path]::IsPathFullyQualified($DeclaredParent) -or @($DeclaredParent -split '[\\/]' | Where-Object {$_ -in @('.','..')}).Count){throw 'B3.DROOT.EXACT_NAMED_PARENT_REQUIRED'}
 $parent=[IO.Path]::GetFullPath($DeclaredParent).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
 if(-not $parent.Equals('D:\IFM\Backtesting\B3-Control',[StringComparison]::OrdinalIgnoreCase)){throw 'B3.DROOT.EXACT_NAMED_PARENT_REQUIRED'}
 for($part=$parent;$part;$part=[IO.Path]::GetDirectoryName($part)){
  if(Test-Path -LiteralPath $part){$item=Get-Item -LiteralPath $part -Force;if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or -not $item.PSIsContainer){throw 'B3.DROOT.LINK_OR_NON_DIRECTORY_FORBIDDEN'}}
 }
 return $parent
}
function Require-B3DComponentRoot([string]$DeclaredRoot){
 if(-not [IO.Path]::IsPathFullyQualified($DeclaredRoot) -or @($DeclaredRoot -split '[\\/]' | Where-Object {$_ -in @('.','..')}).Count){throw 'B3.DROOT.FRESH_GUID_CHILD_REQUIRED'}
 $candidate=[IO.Path]::GetFullPath($DeclaredRoot)
 $parent=Require-B3DParent ([IO.Path]::GetDirectoryName($candidate))
 if([IO.Path]::GetFileName($candidate) -cnotmatch '^b3-prepared-readiness-[0-9a-f]{32}$'){throw 'B3.DROOT.FRESH_GUID_CHILD_REQUIRED'}
 for($part=$candidate;$part;$part=[IO.Path]::GetDirectoryName($part)){
  if(Test-Path -LiteralPath $part){$item=Get-Item -LiteralPath $part -Force;if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or -not $item.PSIsContainer){throw 'B3.DROOT.LINK_OR_NON_DIRECTORY_FORBIDDEN'}}
 }
 return $candidate
}
$taskRoot=Require-B3DComponentRoot $ComponentRoot
$tools=Join-Path $repoRoot '.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin'
$pgData=Join-Path $taskRoot 'postgres/data'
$ownerPath=Join-Path $taskRoot 'postgres-owner.json'
function PrivateDirectory([string]$Path){
    [IO.Directory]::CreateDirectory($Path)|Out-Null
    $acl=[Security.AccessControl.DirectorySecurity]::new();$acl.SetAccessRuleProtection($true,$false)
    foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    }
    Set-Acl -LiteralPath $Path -AclObject $acl
}
function NewText([string]$Path,[string]$Value){
    $file=[IO.File]::Open($Path,'CreateNew','Write','None')
    try{$bytes=[Text.UTF8Encoding]::new($false).GetBytes($Value);$file.Write($bytes);$file.Flush($true)}finally{$file.Dispose()}
}
function Native([string]$Name,[string[]]$Arguments){
    $start=[Diagnostics.ProcessStartInfo]::new((Join-Path $tools $Name))
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    $start.WorkingDirectory=$taskRoot
    foreach($arg in $Arguments){$start.ArgumentList.Add($arg)}
    $keep=@('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')
    foreach($key in @($start.Environment.Keys)){if($key -notin $keep){$start.Environment.Remove($key)|Out-Null}}
    $start.Environment['TEMP']=Join-Path $taskRoot 'runtime-temp';$start.Environment['TMP']=$start.Environment['TEMP']
    $process=[Diagnostics.Process]::new();$process.StartInfo=$start
    try{
        if(-not $process.Start()){throw 'Component helper failed to start'}
        $output=$process.StandardOutput.ReadToEndAsync();$errorOutput=$process.StandardError.ReadToEndAsync()
        if(-not $process.WaitForExit(30000)){throw ('Private helper timeout: '+$Name)}
        # pg_ctl's retained server can inherit a pipe handle after pg_ctl itself joins.
        # Never use pipe EOF as the server/parent lifetime proof.
        $outputComplete=$output.Wait(1000);$errorComplete=$errorOutput.Wait(1000)
        $stdout=if($outputComplete){$output.GetAwaiter().GetResult()}else{'NotCaptured_InheritedInfrastructureHandle'}
        $stderr=if($errorComplete){$errorOutput.GetAwaiter().GetResult()}else{'NotCaptured_InheritedInfrastructureHandle'}
        if(-not $outputComplete){$process.StandardOutput.Dispose()}
        if(-not $errorComplete){$process.StandardError.Dispose()}
        if($stdout.Length+$stderr.Length -gt 1048576){throw 'Component helper output bound exceeded'}
        if($process.ExitCode -ne 0){throw ('Private helper failed: '+$Name+' '+$stderr)}
        return [ordered]@{Executable=$Name;ExecutableSha256=(Get-FileHash -LiteralPath $start.FileName -Algorithm SHA256).Hash.ToLowerInvariant();ExitCode=$process.ExitCode;Stdout=$stdout;Stderr=$stderr;OutputComplete=$outputComplete;ErrorOutputComplete=$errorComplete}
    }finally{$process.Dispose()}
}
if($Action -eq 'Start'){
    if($Port -eq 0){$Port=15432};if($Port -lt 1024){throw 'Private unprivileged PostgreSQL port required'}
    if(Test-Path -LiteralPath $taskRoot){throw 'Component Start must use a never-used directory'}
    if(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue){throw 'Selected PG component port is occupied; no service is adopted'}
    PrivateDirectory $taskRoot;PrivateDirectory (Join-Path $taskRoot 'postgres');PrivateDirectory (Join-Path $taskRoot 'runtime-temp')
    $secret=Join-Path $taskRoot 'pg-admin.secret'
    NewText $secret ([Convert]::ToHexStringLower([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)))
    $initialization=Native 'initdb.exe' @('-D',$pgData,'-U','ifm_w04_admin','--pwfile',$secret,'--auth-local=scram-sha-256','--auth-host=scram-sha-256','--locale=C','--encoding=UTF8','--no-instructions')
    $control=Native 'pg_controldata.exe' @('-D',$pgData)
    $systemId=[regex]::Match($control.Stdout,'Database system identifier:\s*(\d+)').Groups[1].Value
    if(-not $systemId){throw 'Exact fresh PostgreSQL system identifier unavailable'}
    $instance=[Guid]::NewGuid().ToString('N')
    $markerPath=Join-Path $taskRoot 'infrastructure-owner.json'
    NewText $markerPath (([ordered]@{Version=2;InfrastructureInstance=$instance;PostgresSystemIdentifier=$systemId;PostgresDataDirectory=$pgData}|ConvertTo-Json)+"`n")
    $hba=Join-Path $pgData 'pg_hba.conf'
    PrivateDirectory (Join-Path $pgData 'ifm-owned-hba')
    $baseHba=[IO.File]::ReadAllText($hba)
    NewText (Join-Path $taskRoot 'postgres/pg_hba-original-before-start.conf') $baseHba
    [IO.File]::WriteAllText($hba,"include_dir ifm-owned-hba`n"+$baseHba,[Text.UTF8Encoding]::new($false))
    $started=Native 'pg_ctl.exe' @('-D',$pgData,'-l',(Join-Path $taskRoot 'postgres/server.log'),'-o',("-h 127.0.0.1 -p "+$Port),'-w','start')
    $processId=[int](Get-Content -LiteralPath (Join-Path $pgData 'postmaster.pid') -TotalCount 1)
    $server=Get-Process -Id $processId
    if([IO.Path]::GetFullPath($server.Path) -ne [IO.Path]::GetFullPath((Join-Path $tools 'postgres.exe'))){throw 'Unexpected private server executable'}
    $record=[ordered]@{Schema='IFM.W04.PrivateComponentPostgres.v1';ComponentRoot=$taskRoot;DataDirectory=$pgData;
        InfrastructureInstance=$instance;PostgresSystemIdentifier=$systemId;Host='127.0.0.1';Port=$Port;
        InfrastructureMarkerPath=$markerPath;InfrastructureMarkerSha256=(Get-FileHash -LiteralPath $markerPath -Algorithm SHA256).Hash.ToLowerInvariant();
        PostgresHbaFile=$hba;PostgresHbaSha256=(Get-FileHash -LiteralPath $hba -Algorithm SHA256).Hash.ToLowerInvariant();
        Administrator='ifm_w04_admin';AdministratorSecretFile=$secret;ProcessId=$processId;StartedUtcTicks=$server.StartTime.ToUniversalTime().Ticks;
        ExecutablePath=$server.Path;ExecutableSha256=(Get-FileHash -LiteralPath $server.Path -Algorithm SHA256).Hash.ToLowerInvariant();
        Initialization=$initialization;Control=$control;Start=$started;NormalApplicationStarted=$false;OriginalClusterStarted=$false}
    NewText $ownerPath (($record|ConvertTo-Json -Depth 8)+"`n")
    [pscustomobject]$record|Select-Object Schema,ComponentRoot,DataDirectory,InfrastructureInstance,PostgresSystemIdentifier,ProcessId,NormalApplicationStarted,OriginalClusterStarted|ConvertTo-Json
}else{
    $owner=Get-Content -LiteralPath $ownerPath -Raw|ConvertFrom-Json
    if($owner.Schema -ne 'IFM.W04.PrivateComponentPostgres.v1' -or $owner.ComponentRoot -ne $taskRoot -or $owner.DataDirectory -ne $pgData){throw 'Exact private component ownership required'}
    if($owner.Port -lt 1024 -or $owner.Port -gt 65535 -or ($Port -ne 0 -and $Port -ne $owner.Port)){throw 'Exact private PostgreSQL port ownership required'}
    $Port=[int]$owner.Port
    $server=Get-Process -Id $owner.ProcessId -ErrorAction SilentlyContinue
    if($server -and ($server.StartTime.ToUniversalTime().Ticks -ne $owner.StartedUtcTicks -or $server.Path -ne $owner.ExecutablePath -or (Get-FileHash -LiteralPath $server.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $owner.ExecutableSha256)){throw 'Private server identity changed; refusing shutdown'}
    $stopped=if($server){Native 'pg_ctl.exe' @('-D',$pgData,'-m','fast','-w','stop')}else{@{ExitCode=0;Observation='Original exact PID already exited'}}
    if((Test-Path -LiteralPath (Join-Path $pgData 'postmaster.pid')) -or (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)){throw 'Private server stop not proven'}
    $proof=[ordered]@{Schema='IFM.W04.PrivateComponentPostgresStop.v1';StoppedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');OwnerPath=$ownerPath;OwnerSha256=(Get-FileHash -LiteralPath $ownerPath -Algorithm SHA256).Hash.ToLowerInvariant();Stop=$stopped;PostmasterPidAbsent=$true;SelectedPortAbsent=$true;OriginalClusterStarted=$false}
    NewText (Join-Path $taskRoot ('postgres-stop-'+[Guid]::NewGuid().ToString('N')+'.json')) (($proof|ConvertTo-Json -Depth 6)+"`n")
    $proof|ConvertTo-Json -Depth 6
}
