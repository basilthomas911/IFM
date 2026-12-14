param([switch]$SkipNats,[string[]]$NativeTests,[string]$NatsFilter,[string]$ArtifactsDirectory,[string]$NatsStartAt)
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$testWorker = $null
$containerName = 'ifm-standalone-protocol-' + [Guid]::NewGuid().ToString('N')
$containerStarted = $false
$priorTestUrl = $env:IFM_STANDALONE_TEST_NATS_URL
$priorOrderJournal = $env:IFM_STANDALONE_ORDER_JOURNAL
$env:IFM_STANDALONE_ORDER_JOURNAL = Join-Path $repoRoot (".artifacts/native-order-journals/" + [Guid]::NewGuid().ToString("N"))
$clientKeys=@('DOTNET_ENVIRONMENT','IFM_UI_CONFIG_PATH','IFM_UI_NATS_URL','IFM_UI_NATS_TOKEN','IFM_UI_NATS_CREDENTIALS','IFM_UI_MARKETDATA_NATS_URL','IFM_UI_MARKETDATA_SCOPE','IFM_UI_BROKER_ACCOUNT_ALIAS','IFM_UI_BROKER_ENVIRONMENT','TradeBroker__AccountAlias','TradeBroker__Environment','TradeBroker__Emulator__AccountAlias','IFM_UI_ACTOR_HEALTH_URL','IFM_UI_STATUS_CONSOLE_URL','IFM_UI_OPERATIONS_HEALTH_URL','IFM_UI_LIVE_PIPELINE_HEALTH_URL')
$priorClientSettings=@{};foreach($key in $clientKeys){$priorClientSettings[$key]=[Environment]::GetEnvironmentVariable($key,'Process')}
$profileDirectory=Join-Path $repoRoot ('.artifacts/standalone-verification-profiles/'+[Guid]::NewGuid().ToString('N'))
Push-Location $repoRoot
try {
    # Native children distinguish an absent variable from an empty value. On
    # Windows SetEnvironmentVariable(null) leaves an empty native variable.
    foreach($key in $clientKeys){Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue}
    New-Item -ItemType Directory -Force -Path $profileDirectory | Out-Null
    $env:IFM_UI_CONFIG_PATH=Join-Path $profileDirectory 'ui-client.Development.json'
    '{}' | Set-Content -LiteralPath $env:IFM_UI_CONFIG_PATH -Encoding UTF8
    $env:DOTNET_ENVIRONMENT='Development';$env:IFM_UI_BROKER_ACCOUNT_ALIAS='IFM-EMULATOR-PAPER';$env:IFM_UI_BROKER_ENVIRONMENT='Emulator';$env:IFM_UI_MARKETDATA_SCOPE='nativecompat'
    function Invoke-Checked([string]$Executable, [string[]]$Arguments) {
        $previousPreference = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            & $Executable @Arguments 2>&1 | ForEach-Object { $_.ToString() }
            $nativeExitCode = $LASTEXITCODE
        } finally { $ErrorActionPreference = $previousPreference }
        if ($nativeExitCode -ne 0) { throw "$Executable failed with exit code $nativeExitCode" }
    }
    $project = 'TomasAI.IFM.UI.Rust.eGui/tools/ContractFixtures/ContractFixtures.csproj'
    $fixtures = 'TomasAI.IFM.UI.Rust.eGui/tests/fixtures/backend'
    $artifacts = if($ArtifactsDirectory){[IO.Path]::GetFullPath($ArtifactsDirectory)}else{Join-Path $repoRoot '.artifacts/standalone-contract-tool'}
    Invoke-Checked -Executable dotnet -Arguments @('build', $project, '--artifacts-path', $artifacts)
    $oracle = Join-Path $artifacts 'bin/ContractFixtures/debug/ContractFixtures.dll'
    Invoke-Checked -Executable dotnet -Arguments @($oracle, $fixtures)
    Invoke-Checked -Executable python -Arguments @('TomasAI.IFM.UI.Rust.eGui/tools/audit_native_ownership.py')
    # Serialize MSVC links: parallel debug/PDB links intermittently fail on this
    # Windows workstation even when the same target succeeds in isolation.
    # Service/controller tests do not launch the desktop. Avoid relinking the
    # GUI executable for each isolated protocol gate; normal/release builds
    # retain the default desktop feature and are verified at packaging.
    $testArguments=@('test','--jobs','1','--locked','--no-default-features','--manifest-path','TomasAI.IFM.UI.Rust.eGui/Cargo.toml')
    if($NativeTests) {
        foreach($test in (@('backend_codec')+$NativeTests|Select-Object -Unique)) {
            if($test -notmatch '^[A-Za-z0-9_]+$'){throw 'Invalid native test name'}
            $testArguments+=@('--test',$test)
        }
    } else {$testArguments+=@('--tests','--no-fail-fast')}
    Invoke-Checked -Executable cargo -Arguments $testArguments
    Invoke-Checked -Executable dotnet -Arguments @($oracle, $fixtures, 'TomasAI.IFM.UI.Rust.eGui/target/cross-language')
    if (-not $SkipNats) {
        $natsArguments=@('test', '--jobs', '1', '--locked', '--no-default-features', '--manifest-path', 'TomasAI.IFM.UI.Rust.eGui/Cargo.toml', '--test', 'backend_nats')
        if($NatsFilter){if($NatsFilter -notmatch '^[A-Za-z0-9_]+$'){throw 'Invalid integration filter'};$natsArguments+=$NatsFilter}
        # Compile/link before starting the finite-lived responder. A slow MSVC
        # link must not consume the integration fixture's five-minute lifetime.
        Invoke-Checked -Executable cargo -Arguments ($natsArguments+@('--no-run'))
        Invoke-Checked -Executable docker -Arguments @('run', '-d', '--name', $containerName, '-p', '127.0.0.1::4222', 'nats:2.12.0-alpine')
        $containerStarted = $true
        $port = (& docker port $containerName 4222/tcp).Trim().Split(':')[-1]
        if ($LASTEXITCODE -ne 0 -or $port -eq '4222') { throw 'Could not allocate isolated NATS port' }
        $env:IFM_STANDALONE_TEST_NATS_URL = "nats://127.0.0.1:$port"
        $env:IFM_UI_NATS_URL=$env:IFM_STANDALONE_TEST_NATS_URL
        # Every protocol case owns a fresh managed responder. These fixtures
        # deliberately have mutable modes; sharing them makes a previous case's
        # routing/clock/account state leak into unrelated tests.
        function Stop-CompatibilityResponder {
            if($script:testWorker){
                if(!$script:testWorker.HasExited){Stop-Process -Id $script:testWorker.Id -Force; $script:testWorker.WaitForExit()}
                $script:testWorker.Dispose();$script:testWorker=$null
            }
        }
        function Start-CompatibilityResponder([string]$suffix) {
            Stop-CompatibilityResponder
            $log=Join-Path $repoRoot ('.artifacts/'+$containerName+'-'+$suffix+'.log')
            $errorLog=Join-Path $repoRoot ('.artifacts/'+$containerName+'-'+$suffix+'-error.log')
            $workerArguments='"'+$oracle+'" "'+(Join-Path $repoRoot $fixtures)+'" --serve '+$env:IFM_STANDALONE_TEST_NATS_URL
            $script:testWorker=Start-Process -FilePath dotnet -ArgumentList $workerArguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError $errorLog
            $readyDeadline=[DateTime]::UtcNow.AddSeconds(30)
            while(!(Test-Path $log) -or !(Select-String -LiteralPath $log -Pattern '^READY:' -Quiet)){
                if($script:testWorker.HasExited -or [DateTime]::UtcNow -ge $readyDeadline){throw "Compatibility responder did not become ready; inspect $errorLog"}
                Start-Sleep -Milliseconds 100
            }
        }
        $listed=@(Invoke-Checked -Executable cargo -Arguments ($natsArguments+@('--','--ignored','--list')))
        $cases=@($listed|ForEach-Object{if($_ -match '^([A-Za-z_][A-Za-z0-9_:]*): test$'){$matches[1]}})
        if(!$cases.Count){throw 'Integration filter matched no declared tests.'}
        if($NatsStartAt){
            if($NatsFilter){throw 'Choose a filter or a resume point, not both.'}
            $start=[Array]::IndexOf($cases,$NatsStartAt)
            if($start -lt 0){throw 'Protocol resume point is not a declared case.'}
            Write-Host ("Partial protocol verification: resuming at "+$NatsStartAt+"; earlier cases require separate passing evidence.")
            $cases=@($cases|Select-Object -Skip $start)
        }

        $index=0
        foreach($case in $cases){
            Start-CompatibilityResponder ('backend-'+$index);$index++
            try{
                $runArguments=@('test','--jobs','1','--locked','--no-default-features','--manifest-path','TomasAI.IFM.UI.Rust.eGui/Cargo.toml','--test','backend_nats',$case,'--','--ignored','--exact','--nocapture','--test-threads=1')
                Invoke-Checked -Executable cargo -Arguments $runArguments | Tee-Object -Variable integrationOutput
                if(!($integrationOutput -match 'test result: ok\. 1 passed')){throw "Integration case did not execute exactly once: $case"}
            }finally{Stop-CompatibilityResponder}
        }
        if(!$NatsFilter){
            Start-CompatibilityResponder 'status-console'
            try{Invoke-Checked -Executable cargo -Arguments @('test','--jobs','1','--locked','--no-default-features','--manifest-path','TomasAI.IFM.UI.Rust.eGui/Cargo.toml','--test','status_console_replay','--','--ignored','--nocapture')}
            finally{Stop-CompatibilityResponder}
        }
        # Integration operations persist their receipts after the initial native
        # tests. Re-open those exact files through the unchanged managed stores.
        Invoke-Checked -Executable dotnet -Arguments @($oracle, $fixtures, 'TomasAI.IFM.UI.Rust.eGui/target/cross-language')
    }
} finally {
    if ($testWorker -and -not $testWorker.HasExited) { Stop-Process -Id $testWorker.Id -Force }
    if ($containerStarted) { & docker rm -f $containerName | Out-Null }
    $env:IFM_STANDALONE_TEST_NATS_URL = $priorTestUrl
    $env:IFM_STANDALONE_ORDER_JOURNAL = $priorOrderJournal
    foreach($key in $clientKeys){
        if($null -eq $priorClientSettings[$key]){Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue}
        else{Set-Item -LiteralPath "Env:$key" -Value $priorClientSettings[$key]}
    }
    Pop-Location
}
