[CmdletBinding()]
param(
    [string]$ConfigurationPath = $(if ($env:IFM_BACKTEST_CONFIGURATION) { $env:IFM_BACKTEST_CONFIGURATION } else { 'E:/IFM/Backtesting/launcher/host-config.json' }),
    [switch]$PackageOnly,
    [switch]$ValidateOnly
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (-not [IO.Path]::IsPathRooted($ConfigurationPath) -or -not (Test-Path -LiteralPath $ConfigurationPath -PathType Leaf)) { throw 'An existing absolute Backtesting host configuration is required. No defaults for capital, costs or latency are assumed.' }
$config = Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
$profileProperty = $config.PSObject.Properties['ExecutionProfile']
$executionProfile = if ($profileProperty) { [string]$profileProperty.Value } else { 'LegacyWorker' }
$resident = $config.Version -eq 2 -and $executionProfile -ceq 'ResidentInMemory'
$legacy = $config.Version -eq 1 -and $executionProfile -ceq 'LegacyWorker'
if ((-not $resident -and -not $legacy) -or [IO.Path]::GetFullPath($config.Workspace).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar) -ne $repositoryRoot.TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)) { throw 'Backtesting configuration belongs to another workspace or version/profile.' }
$requiredPaths = @('StateRoot','OwnershipDirectory','ControlTokenPath')
if ($legacy) { $requiredPaths += @('CredentialsPath','InfrastructureEvidencePath','InputsPath','WorkerExecutablePath','PythonExecutablePath','ResourceScriptPath') }
foreach ($field in $requiredPaths) {
    if (-not [IO.Path]::IsPathRooted([string]$config.$field)) { throw "Backtesting $field must be an absolute path." }
}
$state = [IO.Path]::GetFullPath($config.StateRoot)
if ($state.StartsWith($repositoryRoot.TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Backtesting state and secrets must remain outside the repository.' }
if (-not [IO.Path]::GetFullPath($config.ControlTokenPath).StartsWith($state.TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'The private Backtesting token must remain in its dedicated state directory.' }
$package = Join-Path $state 'launcher'
foreach ($field in $(if ($legacy) { @('CredentialsPath','InfrastructureEvidencePath','InputsPath','PythonExecutablePath','ResourceScriptPath') } else { @() })) {
    if (-not (Test-Path -LiteralPath ([string]$config.$field) -PathType Leaf)) { throw "Backtesting $field is unavailable." }
}
if ($config.Port -lt 1024 -or $config.Port -gt 65535) { throw 'An explicit nonprivileged Backtesting loopback port is required.' }
if ($ValidateOnly) { Write-Output 'Backtesting launch configuration validated; no process or mutable run data was changed.'; return }
New-Item -ItemType Directory -Force -Path $package | Out-Null
$managedArtifacts = Join-Path $state 'package-build'
if (-not $PackageOnly) {
    & dotnet publish (Join-Path $repositoryRoot 'TomasAI.IFM.Application.Backtesting.Launcher/TomasAI.IFM.Application.Backtesting.Launcher.csproj') -c Debug --no-self-contained -o (Join-Path $package 'Launcher') --artifacts-path $managedArtifacts -p:UseArtifactsOutput=true -p:UseSharedCompilation=false -m:1 -nodeReuse:false --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Backtesting launcher build failed.' }
    $debugDirectory = Join-Path $package 'debug-private'
    New-Item -ItemType Directory -Force -Path $debugDirectory | Out-Null
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & icacls $debugDirectory /inheritance:r /grant:r "*$($sid):(OI)(CI)F" /grant:r '*S-1-5-18:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot restrict the Backtesting debugger handoff directory.' }
    $envFile = Join-Path $debugDirectory 'handoff.env'
    $launcher = Join-Path $package 'Launcher/TomasAI.IFM.Application.Backtesting.Launcher.exe'
    $debugExecutable = Join-Path $package 'Host/TomasAI.IFM.Application.Backtesting.Host.exe'
    $startAt = [DateTime]::UtcNow
    $previousParent = $env:IFM_STACK_PREPARATION_PARENT_PID
    try {
        $env:IFM_STACK_PREPARATION_PARENT_PID = [string]$PID
        $helper = Start-Process -FilePath $launcher -ArgumentList @('--prepare-for-debug',('"'+$ConfigurationPath+'"'),('"'+$debugExecutable+'"'),('"'+$envFile+'"')) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $package 'prepare.log') -RedirectStandardError (Join-Path $package 'prepare-error.log')
    } finally { $env:IFM_STACK_PREPARATION_PARENT_PID = $previousParent }
    $ready = $envFile + '.ready.json'
    while (-not $helper.HasExited) {
        if ((Test-Path -LiteralPath $ready) -and (Get-Item -LiteralPath $ready).LastWriteTimeUtc -ge $startAt) {
            $receipt = Get-Content -LiteralPath $ready -Raw | ConvertFrom-Json
            if ($receipt.Parent.ProcessId -eq $helper.Id) { Write-Output 'Backtesting prepared with retained exclusive ownership. Starting the debugger transfers that ownership to its control host.'; return }
        }
        Start-Sleep -Milliseconds 200
        $helper.Refresh()
    }
    throw 'Backtesting preparation failed. Inspect the retained prepare-error.log and prepare.log; no Development process was stopped.'
}
# Called by the real lease owner; only isolated package paths are written here.
$managedPackages = ,@('TomasAI.IFM.Application.Backtesting.Host','Host')
if ($legacy) { $managedPackages += ,@('TomasAI.IFM.Application.Backtesting.RunHost','Worker') }
foreach ($entry in $managedPackages) {
    $project = Join-Path $repositoryRoot ($entry[0] + '/' + $entry[0] + '.csproj')
    & dotnet publish $project -c Debug --no-self-contained -o (Join-Path $package $entry[1]) --artifacts-path $managedArtifacts -p:UseArtifactsOutput=true -p:UseSharedCompilation=false -m:1 -nodeReuse:false --nologo
    if ($LASTEXITCODE -ne 0) { throw "Backtesting $($entry[0]) publish failed." }
}
$previousTarget = $env:CARGO_TARGET_DIR
try {
    $env:CARGO_TARGET_DIR = Join-Path $state 'ui-build'
    & cargo build --manifest-path (Join-Path $repositoryRoot 'TomasAI.IFM.UI.Rust.eGui/Cargo.toml') --locked --offline -j 2
    if ($LASTEXITCODE -ne 0) { throw 'Backtesting Rust eGui build failed.' }
    $ui = Join-Path $package 'UI'; New-Item -ItemType Directory -Force -Path $ui | Out-Null
    Copy-Item -LiteralPath (Join-Path $env:CARGO_TARGET_DIR 'debug/ifm-ui-egui.exe') -Destination (Join-Path $ui 'ifm-ui-egui.exe')
    Copy-Item -LiteralPath (Join-Path $env:CARGO_TARGET_DIR 'debug/ifm_ui_egui.pdb') -Destination (Join-Path $ui 'ifm_ui_egui.pdb')
} finally { $env:CARGO_TARGET_DIR = $previousTarget }
if (-not (Test-Path -LiteralPath $config.ControlTokenPath)) {
    $tokenDirectory = Split-Path -Parent $config.ControlTokenPath
    $existingPrivate = $false
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    if ((Test-Path -LiteralPath $tokenDirectory) -and @(Get-ChildItem -LiteralPath $tokenDirectory -Force).Count -gt 0) {
        $acl = Get-Acl -LiteralPath $tokenDirectory
        $allowed = @($sid,'S-1-5-18')
        $foreign = @($acl.Access | Where-Object { $_.AccessControlType -eq 'Allow' -and $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed })
        if (-not $acl.AreAccessRulesProtected -or $foreign.Count -ne 0) { throw 'Refusing to change permissions on a nonempty unowned token directory.' }
        $existingPrivate = $true
    }
    New-Item -ItemType Directory -Force -Path $tokenDirectory | Out-Null
    if (-not $existingPrivate) {
        & icacls $tokenDirectory /inheritance:r /grant:r "*$($sid):(OI)(CI)F" /grant:r '*S-1-5-18:(OI)(CI)F' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Cannot restrict the Backtesting token directory.' }
    }
    $bytes = New-Object byte[] 32; $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    $token = [BitConverter]::ToString($bytes).Replace('-','').ToLowerInvariant()
    [IO.File]::WriteAllText($config.ControlTokenPath,$token,[Text.UTF8Encoding]::new($false))
}
if ($resident) { Write-Output 'Resident Backtesting host and Rust eGui package built. No preparation, worker or run was started.' }
else { Write-Output 'Backtesting control host, historical worker and Rust eGui package built. No run was started.' }
