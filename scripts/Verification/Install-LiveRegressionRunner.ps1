[CmdletBinding()]
param(
 [string]$Repository='basilthomas911/IFM',
 [string]$Root=(Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'IFM/LiveRegressionRunner'),
 [Parameter(Mandatory)][string]$EstablishedTradeId,
 [Parameter(Mandatory)][string]$Underlying,
 [string]$ApiUrl='http://localhost:22543',
 [string]$NatsUrl='nats://127.0.0.1:4222'
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if(-not $IsWindows){throw 'Install this runner in the interactive Windows development desktop session'}
if($Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$'){throw 'Invalid GitHub repository'}
$Root=[IO.Path]::GetFullPath($Root)
[IO.Directory]::CreateDirectory($Root) | Out-Null
$token=$env:GH_TOKEN
if(-not $token){
 $owner=$Repository.Split('/')[0]
 $previousInteractive=$env:GCM_INTERACTIVE
 try{
  $env:GCM_INTERACTIVE='never'
  $credential="protocol=https`nhost=github.com`nusername=$owner`n`n" | git credential fill 2>$null
 }finally{$env:GCM_INTERACTIVE=$previousInteractive}
 if($LASTEXITCODE -ne 0){throw 'GitHub administrator authentication is required'}
 $token=($credential | Where-Object {$_ -like 'password=*'}).Substring(9)
}
$headers=@{Authorization="Bearer $token";Accept='application/vnd.github+json'}
$api="https://api.github.com/repos/$Repository"
$repositoryInfo=Invoke-RestMethod $api -Headers $headers
if(-not $repositoryInfo.permissions.admin){throw 'Repository administrator access is required to provision a runner'}
# All external fork contributors must be reviewed before their workflows can run.
$policy=Invoke-RestMethod "$api/actions/permissions/fork-pr-contributor-approval" -Headers $headers
$policy | ConvertTo-Json | Set-Content (Join-Path $Root 'fork-approval-before.json')
Invoke-RestMethod "$api/actions/permissions/fork-pr-contributor-approval" -Method Put -Headers $headers -ContentType application/json -Body '{"approval_policy":"all_external_contributors"}' | Out-Null
$release=Invoke-RestMethod https://api.github.com/repos/actions/runner/releases/latest -Headers $headers
$asset=@($release.assets | Where-Object name -match '^actions-runner-win-x64-.*\.zip$')
if($asset.Count -ne 1 -or $asset[0].digest -notmatch '^sha256:([a-f0-9]{64})$'){throw 'Official runner release must supply a SHA-256 digest'}
$expected=$matches[1]
$archive=Join-Path $Root $asset[0].name
if(-not(Test-Path $archive)){Invoke-WebRequest $asset[0].browser_download_url -OutFile $archive}
if((Get-FileHash $archive -Algorithm SHA256).Hash -ne $expected){throw 'GitHub runner release checksum mismatch'}
$runner=Join-Path $Root 'runner'
if(-not(Test-Path (Join-Path $runner '.runner'))){
 Expand-Archive -LiteralPath $archive -DestinationPath $runner -Force
 $registration=Invoke-RestMethod "$api/actions/runners/registration-token" -Method Post -Headers $headers
 Push-Location $runner
 try{
  & ./config.cmd --unattended --url "https://github.com/$Repository" --token $registration.token --name "IFM-Live-$env:COMPUTERNAME" --labels ifm-live-development --work _work
  if($LASTEXITCODE -ne 0){throw 'Runner registration failed'}
 }finally{Pop-Location}
}
@{apiUrl=$ApiUrl;natsUrl=$NatsUrl;establishedTradeId=$EstablishedTradeId;underlying=$Underlying;uiProcessName='TomasAI.IFM.UI.Rust.eGui'} | ConvertTo-Json | Set-Content (Join-Path $Root 'live-settings.json')
$launcher=Join-Path $Root 'Start-Runner.ps1'
@'
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot 'runner')
& ./run.cmd *> (Join-Path $PSScriptRoot 'runner-console.log')
'@ | Set-Content $launcher
$user=[Security.Principal.WindowsIdentity]::GetCurrent().Name
$action=New-ScheduledTaskAction -Execute (Get-Command pwsh).Source -Argument ('-NoProfile -WindowStyle Hidden -File "'+$launcher+'"')
$trigger=New-ScheduledTaskTrigger -AtLogOn -User $user
$principal=New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings=New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -StartWhenAvailable
Register-ScheduledTask -TaskName 'IFM Live Regression Runner' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
Start-ScheduledTask -TaskName 'IFM Live Regression Runner'
Write-Output 'Dedicated Windows runner registered. Interactive logon startup configured; fork workflows require approval from every external contributor.'
