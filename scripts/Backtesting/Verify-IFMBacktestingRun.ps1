[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$ConfigurationPath,
    [Parameter(Mandatory=$true)][string]$SourceManifestSha256,
    [Parameter(Mandatory=$true)][string]$StrategyPresetSha256,
    [Parameter(Mandatory=$true)][string]$StartDate,
    [Parameter(Mandatory=$true)][string]$EndDateInclusive,
    [Parameter(Mandatory=$true)][decimal]$InitialCapitalUsd,
    [Parameter(Mandatory=$true)][string[]]$RequiredClosedPolicies,
    [Parameter(Mandatory=$true)][string]$ReportPath,
    [Guid]$OperationId = [Guid]::NewGuid(),
    [ValidateRange(1,1440)][int]$PhysicalTimeoutMinutes = 180,
    [ValidateRange(0,86400)][double]$PreparationElapsedSeconds = 0,
    [ValidateRange(0,60)][int]$CleanupReserveMinutes = 0,
    [ValidateSet('Historical','SyntheticControlled')][string]$EvidenceKind = 'Historical'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$verificationClock = [Diagnostics.Stopwatch]::StartNew()
. (Join-Path $PSScriptRoot 'Get-BacktestingVerificationBudget.ps1')
function Get-VerificationBudget {
    Get-BacktestingVerificationBudget -ElapsedSeconds $verificationClock.Elapsed.TotalSeconds -TotalSeconds ($PhysicalTimeoutMinutes * 60) -PreparationElapsedSeconds $PreparationElapsedSeconds -CleanupReserveSeconds ($CleanupReserveMinutes * 60)
}
function Assert-VerificationBudget { if ((Get-VerificationBudget).Expired) { throw 'BACKTEST.VERIFICATION.TOTAL_DEADLINE_EXCEEDED' } }
if ((Get-VerificationBudget).StopRequired) { throw 'Insufficient total verification budget for admission and joined cleanup.' }
if (-not [IO.Path]::IsPathRooted($ConfigurationPath) -or -not [IO.Path]::IsPathRooted($ReportPath)) { throw 'Absolute configuration and evidence paths are required.' }
if ($InitialCapitalUsd -le 0 -or $OperationId -eq [Guid]::Empty -or $RequiredClosedPolicies.Count -eq 0) { throw 'Explicit positive capital, operation and required policy coverage are required.' }
foreach ($hash in @($SourceManifestSha256,$StrategyPresetSha256)) {
    if ($hash -cnotmatch '^[0-9a-f]{64}$') { throw 'Exact lowercase source/preset hashes are required.' }
}
foreach ($date in @($StartDate,$EndDateInclusive)) {
    [void][DateTime]::ParseExact($date,'yyyy-MM-dd',[Globalization.CultureInfo]::InvariantCulture)
}
if ($EndDateInclusive -lt $StartDate) { throw 'The selected date range is reversed.' }
$config = Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json
. (Join-Path $PSScriptRoot 'Get-BacktestingRuntimePackages.ps1')
. (Join-Path $PSScriptRoot 'Get-BacktestingHostLifecycleEvidence.ps1')
. (Join-Path $PSScriptRoot 'Wait-BacktestingWorkerJoin.ps1')
$evidenceRoot = [IO.Path]::GetFullPath((Join-Path $config.StateRoot 'qualification')).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not [IO.Path]::GetFullPath($ReportPath).StartsWith($evidenceRoot,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $ReportPath)) { throw 'Evidence must be a new file inside the dedicated qualification directory.' }
$headers = @{ Authorization = 'Bearer ' + ([IO.File]::ReadAllText($config.ControlTokenPath)).Trim() }
$base = 'http://127.0.0.1:' + $config.Port + '/api/backtesting'
function Get-Control([string]$Path) { Assert-VerificationBudget; Invoke-RestMethod -Method Get -Uri ($base + $Path) -Headers $headers -TimeoutSec ([Math]::Max(1, [Math]::Min(30, [Math]::Floor((Get-VerificationBudget).RemainingSeconds)))) }
function Post-Control([string]$Path, $Body) { Assert-VerificationBudget; Invoke-RestMethod -Method Post -Uri ($base + $Path) -Headers $headers -ContentType 'application/json' -Body ($Body | ConvertTo-Json -Depth 10 -Compress) -TimeoutSec ([Math]::Max(1, [Math]::Min(30, [Math]::Floor((Get-VerificationBudget).RemainingSeconds)))) }
function Assert-AcceptedIdentity($Current) {
    if ($null -eq $Current -or $Current.RunId -ne $accepted.RunId -or $Current.Generation -ne $accepted.Generation -or
        $Current.RequestSha256 -cne $accepted.RequestSha256 -or $Current.TargetRegistrySha256 -cne $accepted.TargetRegistrySha256) {
        throw 'The accepted run changed during total-budget supervision.'
    }
}
function Test-NonemptyGuid($Value) {
    $parsed=[Guid]::Empty
    return $null -ne $Value -and [Guid]::TryParse([string]$Value,[ref]$parsed) -and $parsed -ne [Guid]::Empty
}
$scope = if ($EvidenceKind -eq 'SyntheticControlled') { 'ActualPublicSyntheticControlledWorker_NotHistoricalReturns' } else { 'ActualPublicHistoricalWorker' }
$report = [ordered]@{ Version=1; Scope=$scope; EvidenceKind=$EvidenceKind; OperationId=$OperationId; PaidData=$false; LiveOrders=$false; Result='Failed'; RequiredClosedPolicies=$RequiredClosedPolicies }
$runId = $null
$hostIdentity = $null
try {
    $report['RuntimePackages'] = Get-BacktestingRuntimePackages $config
    try { $hostIdentity=(Get-Content -LiteralPath (Join-Path $config.StateRoot 'control/host.json') -Raw | ConvertFrom-Json).Controller } catch { }
    $status = Get-Control '/status'
    if ($status.Mode -ne 'Backtesting' -or -not $status.BootstrapReady -or -not $status.CanStart) { throw 'The exclusive Backtesting controller is not ready to accept a run.' }
    $choices = Get-Control '/inputs'
    $selected = @($choices | Where-Object { $_.SourceManifestSha256 -ceq $SourceManifestSha256 -and $_.StrategyPresetSha256 -ceq $StrategyPresetSha256 })
    if ($selected.Count -ne 1 -or $StartDate -lt $selected[0].FirstDate -or $EndDateInclusive -gt $selected[0].LastDate) { throw 'No exact qualified local source/preset covers this request.' }
    $nameProperty = $selected[0].PSObject.Properties['Name']
    if ($null -ne $nameProperty -and [string]$nameProperty.Value -like 'SYNTHETIC CONTROLLED*' -and $EvidenceKind -ne 'SyntheticControlled') {
        throw 'Synthetic controlled inputs require an explicitly labelled controlled execution report.'
    }
    $input = [ordered]@{OperationId=$OperationId;StartDate=$StartDate;EndDateInclusive=$EndDateInclusive;InitialCapitalUsd=$InitialCapitalUsd;SourceManifestSha256=$SourceManifestSha256;StrategyPresetSha256=$StrategyPresetSha256}
    if ((Get-VerificationBudget).StopRequired) { throw 'Insufficient total verification budget before admission.' }
    $accepted = Post-Control '/start' $input
    $runId = [string]$accepted.RunId
    if ([Guid]::Parse($runId) -eq [Guid]::Empty) { throw 'Start did not return an actual run identity.' }
    $retry = Post-Control '/start' $input
    if ($retry.RunId -ne $accepted.RunId -or $retry.Generation -ne $accepted.Generation -or $retry.RequestSha256 -cne $accepted.RequestSha256) { throw 'Retrying the accepted operation changed its run identity.' }
    $report['Input']=$input; $report['Accepted']=$accepted; $report['IdempotentStartRetry']=$true
    $report['BudgetStopRequested']=$false
    $report['WorkerBudgetRemainingSecondsAtAdmission']=(Get-VerificationBudget).WorkerRemainingSeconds
    $previous = ''
    do {
        $run = Get-Control ('/runs/' + $runId)
        Assert-AcceptedIdentity $run
        Assert-VerificationBudget
        $report['LastObservedRun']=$run
        if ($run.Stage -ne $previous) { Write-Output ('Backtesting ' + $runId + ': ' + $run.Stage); $previous=$run.Stage }
        if ($run.IsTerminal) { break }
        if ((Get-VerificationBudget).StopRequired -and -not $report['BudgetStopRequested']) {
            $report['BudgetStopRequested']=$true
            if ($run.Stage -ne 'Stopping') {
                $report['SafetyStop']=Post-Control '/stop' @{RunId=$accepted.RunId;Generation=$accepted.Generation;ExpectedRevision=$run.Revision;OperationId=[Guid]::NewGuid()}
            }
        }
        Start-Sleep -Milliseconds 1000
    } while ($true)
    Wait-BacktestingWorkerJoin -ReadStatus { Get-Control '/status' } -Accepted $accepted -DeadlineUtc ([DateTime]::MinValue.AddSeconds($PhysicalTimeoutMinutes * 60 - $PreparationElapsedSeconds)) -UtcNow { [DateTime]::MinValue.AddSeconds($verificationClock.Elapsed.TotalSeconds) }
    $report['WorkerJoined']=$true
    $output = Get-Control ('/runs/' + $runId + '/output')
    $report['Terminal']=$run; $report['Output']=$output
    Assert-VerificationBudget
    if ($report['BudgetStopRequested']) { throw 'The total verification budget required Stop; this attempt cannot pass.' }
    Assert-BacktestingRuntimePackagesUnchanged $report['RuntimePackages'] $config
    if ($run.Stage -ne 'Completed' -or $null -eq $output.Completion -or -not $output.Completion.FinancialReconciled) { throw 'The actual run did not complete with all required reconciliations; inspect retained failure and subscription evidence.' }
    $financial = $output.Results.Financial
    if (-not $financial.Reconciled -or $financial.OpenPositions -ne 0 -or $financial.HeldCapacityRows -ne 0 -or $financial.WorkingCapacityRows -ne 0 -or $financial.PositionCapacityRows -ne 0) { throw 'Cash, P&L, exposure or reserves failed final reconciliation.' }
    $subscriptions = $output.Results.Subscriptions
    if (($subscriptions.Version -isnot [int] -and $subscriptions.Version -isnot [long]) -or $subscriptions.Version -notin @(1,2) -or
        $subscriptions.Reconciled -isnot [bool] -or -not $subscriptions.Reconciled -or
        $subscriptions.Differences -isnot [System.Array] -or @($subscriptions.Differences).Count -ne 0) { throw 'Actual subscription ownership reconciliation proof is required.' }
    $counts = @('ObservedBusinessAuthorities','ExpectedWorkflows','ExpectedOrders','ExpectedPositions','UnknownAuthorities','ActiveBusinessLeases','PendingHandoffs','PendingProjectionEvents','RejectedProjectionEvents','PendingOutbox')
    foreach ($name in $counts) {
        $value = $subscriptions.$name
        if (($value -isnot [int] -and $value -isnot [long]) -or $value -lt 0 -or $value -gt 1000000) { throw 'Subscription counts must be bounded nonnegative integers.' }
    }
    if ($subscriptions.Version -eq 1 -and ($subscriptions.ExpectedWorkflows -le 0 -or $subscriptions.ExpectedOrders -le 0 -or $subscriptions.ExpectedPositions -le 0 -or
        $subscriptions.ObservedBusinessAuthorities -lt ($subscriptions.ExpectedWorkflows + $subscriptions.ExpectedOrders + $subscriptions.ExpectedPositions))) { throw 'Subscription proof does not cover the actual completed trade owners.' }
    if ($subscriptions.Version -eq 2) {
        $coverage=$subscriptions.SingleActorExecution
        foreach($name in @('ActualOpeningOrders','ActualClosingOrders','ClosedPositions','GrantSourceEventId','OwnerEpoch')) {
            if($null -eq $coverage -or ($coverage.$name -isnot [int] -and $coverage.$name -isnot [long]) -or $coverage.$name -le 0) {
                throw 'Single actor ownership counts and committed source identities must be positive integers.'
            }
        }
        if ($null -eq $coverage -or $coverage.Version -ne 1 -or $coverage.Route -cne 'SingleActorNativeSession.v1' -or
            $coverage.Reconciled -isnot [bool] -or -not $coverage.Reconciled -or @($coverage.Differences).Count -ne 0 -or
            $coverage.Native.Completed -isnot [bool] -or -not $coverage.Native.Completed -or
            $coverage.Native.RunId -ne $accepted.RunId -or $coverage.Native.Generation -ne $accepted.Generation -or
            -not (Test-NonemptyGuid $coverage.Native.WorkerGenerationId) -or $coverage.Native.InputFrames -le 0 -or
            $coverage.Native.DefinitionSha256 -cnotmatch '^[0-9a-f]{64}$' -or $coverage.ExactContract -cne $coverage.Native.Contract -or
            -not (Test-NonemptyGuid $coverage.GrantId) -or $coverage.GrantSourceEventId -le 0 -or
            [string]::IsNullOrWhiteSpace($coverage.ActorLane) -or $coverage.OwnerEpoch -le 0 -or
            $coverage.ActualOpeningOrders -ne $financial.EstablishedTrades -or $coverage.ActualClosingOrders -ne $financial.ClosedTrades -or
            $coverage.ClosedPositions -ne $financial.ClosedTrades -or @($coverage.PositionIds).Count -ne $financial.ClosedTrades -or
            @($coverage.PositionIds | Select-Object -Unique).Count -ne @($coverage.PositionIds).Count -or
            @($coverage.OpeningWorkflowIds).Count -ne $subscriptions.ExpectedWorkflows -or
            @($coverage.OpeningWorkflowIds | Where-Object { -not (Test-NonemptyGuid $_) }).Count -ne 0 -or
            $subscriptions.ExpectedWorkflows -le 0 -or $subscriptions.ExpectedOrders -ne 0 -or $subscriptions.ExpectedPositions -ne 0 -or
            $subscriptions.ObservedBusinessAuthorities -lt $subscriptions.ExpectedWorkflows -or
            @($coverage.OriginalActorSourceEventIds).Count -ne ($coverage.ActualOpeningOrders + $coverage.ActualClosingOrders) -or
            @($coverage.OriginalActorSourceEventIds | Where-Object { $_ -le 0 }).Count -ne 0 -or
            @($coverage.OriginalActorSourceEventIds | Select-Object -Unique).Count -ne @($coverage.OriginalActorSourceEventIds).Count) {
            throw 'Single actor subscription proof lacks authenticated native-session, workflow, order or position ownership.'
        }
    }
    foreach ($name in @('UnknownAuthorities','ActiveBusinessLeases','PendingHandoffs','PendingProjectionEvents','RejectedProjectionEvents','PendingOutbox')) {
        if ($subscriptions.$name -ne 0) { throw ('Subscription ownership or delivery work remains pending: ' + $name) }
    }
    foreach ($policy in $RequiredClosedPolicies) {
        $closed = @($financial.StrategyTrades | Where-Object { $_.Policy -ceq $policy -and $_.Status -eq 'Closed' -and $_.ClosedAtUtc -and @($_.OpeningFills).Count -gt 0 -and @($_.ClosingFills).Count -gt 0 -and (Test-NonemptyGuid $_.DecisionId) -and (Test-NonemptyGuid $_.OpeningWorkflowId) })
        if ($closed.Count -eq 0) { throw ('No actual fully opened and closed strategy trade proves policy ' + $policy) }
    }
    $report['Result']='Passed'
    Assert-VerificationBudget
}
catch {
    $report['Error']=$_.Exception.Message
    try { $report['HostLifecycle']=Get-BacktestingHostLifecycleEvidence $config.StateRoot $hostIdentity }
    catch { $report['HostLifecycleCaptureFailureType']=$_.Exception.GetType().Name }
    if ($runId) {
        try {
            $current=Get-Control ('/runs/' + $runId)
            Assert-AcceptedIdentity $current
            if (-not $current.IsTerminal -and $current.Stage -ne 'Stopping') {
                $report['SafetyStop']=Post-Control '/stop' @{RunId=$runId;Generation=$current.Generation;ExpectedRevision=$current.Revision;OperationId=[Guid]::NewGuid()}
            }
        } catch { $report['StopRequiresReconciliation']=$true }
    }
    throw
}
finally {
    $report['TotalBudget']=Get-VerificationBudget
    if ($report['TotalBudget'].Expired) { $report['Result']='Failed'; $report['Error']='BACKTEST.VERIFICATION.TOTAL_DEADLINE_EXCEEDED' }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($ReportPath)) | Out-Null
    $bytes=[Text.UTF8Encoding]::new($false).GetBytes(($report | ConvertTo-Json -Depth 60))
    $file=[IO.File]::Open($ReportPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
    try { $file.Write($bytes,0,$bytes.Length); $file.Flush($true) } finally { $file.Dispose() }
}
if ($report['Result'] -ne 'Passed') { throw 'The verification did not finish within its total physical budget.' }
Write-Output ("Actual public {0} policy opening/closing and financial/subscription reconciliation passed." -f $EvidenceKind)
