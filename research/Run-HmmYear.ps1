param(
    [string]$Manifest = 'research/pilots/hmm-year-v1/manifest.json',
    [Parameter(Mandatory)][string]$OutputRoot
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$allowed = [IO.Path]::GetFullPath((Join-Path $repo '.test-results'))
$destination = [IO.Path]::GetFullPath($OutputRoot)
$startedWorkers = [Collections.Generic.List[object]]::new()

function Hash-File([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Require-ResearchPath([string]$Path) {
    $resolved = [IO.Path]::GetFullPath($Path)
    if (-not $resolved.StartsWith($allowed + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Research output must be beneath $allowed : $resolved"
    }
    # Reject directory junctions/symlinks that could redirect writes into the original archive.
    $cursor = $resolved
    while ($cursor -and $cursor.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) {
        if ([IO.Directory]::Exists($cursor)) {
            $directory = [IO.DirectoryInfo]::new($cursor)
            if ($null -ne $directory.LinkTarget) {
                $target = $directory.ResolveLinkTarget($true).FullName
                if (-not ($target.Equals($allowed, [StringComparison]::OrdinalIgnoreCase) -or
                    $target.StartsWith($allowed + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase))) {
                    throw "Research directory link leaves the allowed workspace: $cursor"
                }
            }
        }
        if ($cursor.Equals($allowed, [StringComparison]::OrdinalIgnoreCase)) { break }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
    $resolved
}
function Write-Json([string]$Path, $Value) {
    Require-ResearchPath $Path | Out-Null
    $Value | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $Path -Encoding utf8
}
function Quote-Native([string]$Value) {
    if ($Value.Contains('"') -or $Value.Contains("`r") -or $Value.Contains("`n") -or $Value.Contains([char]0)) {
        throw 'Native arguments cannot contain quotes, newlines or null characters.'
    }
    # Windows CRT quoting: double any trailing backslashes before the closing quote.
    '"' + [regex]::Replace($Value, '(\\+)$', '$1$1') + '"'
}
function Start-ResearchWorker([string]$Name, [string[]]$Arguments) {
    $stdout = Join-Path $destination "logs/$Name.stdout.log"
    $stderr = Join-Path $destination "logs/$Name.stderr.log"
    Require-ResearchPath $stdout | Out-Null
    $argumentLine = ($Arguments | ForEach-Object { Quote-Native $_ }) -join ' '
    $process = Start-Process -FilePath $dotnet -ArgumentList $argumentLine -WorkingDirectory $repo `
        -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
    $worker = [pscustomobject]@{ Name=$Name; Process=$process; Stdout=$stdout; Stderr=$stderr }
    $startedWorkers.Add($worker)
    $worker
}
function Wait-ResearchWorkers([object[]]$Workers, [int[]]$AllowedExitCodes) {
    foreach ($worker in $Workers) {
        while (-not $worker.Process.WaitForExit(1000)) { }
        $worker.Process.Refresh()
        $exitCode = $worker.Process.ExitCode
        if ($null -eq $exitCode -or [int]$exitCode -notin $AllowedExitCodes) {
            throw "Worker $($worker.Name) failed with exit $exitCode. Preserved logs: $($worker.Stderr)"
        }
        Write-Output "$($worker.Name) finished with exit $exitCode"
    }
}

function Invoke-Checked([string]$Executable, [string[]]$Arguments, [string]$Stage) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Stage failed with exit $LASTEXITCODE; evidence is preserved in $destination" }
}
function Require-ExistingInput([string]$Path, [string]$ExpectedHash, [string]$OriginalPath = '') {
    $entry = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($entry.PSIsContainer -or (Hash-File $Path) -ne $ExpectedHash) { throw "Frozen existing input/proof mismatch: $Path" }
    $info = [IO.FileInfo]::new($Path)
    if ($OriginalPath -and $null -ne $info.LinkTarget) {
        if (-not $info.ResolveLinkTarget($true).FullName.Equals([IO.Path]::GetFullPath($OriginalPath), [StringComparison]::OrdinalIgnoreCase)) {
            throw "Existing facade link differs from its original source: $Path"
        }
    }
}

Require-ResearchPath $destination | Out-Null
if ($null -ne (Get-Item -LiteralPath $destination -Force -ErrorAction SilentlyContinue)) {
    throw 'Choose a new OutputRoot; all existing experiments are preserved.'
}
[IO.Directory]::CreateDirectory($destination) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $destination 'logs')) | Out-Null
Push-Location $repo
try {
    $manifestPath = [IO.Path]::GetFullPath($Manifest)
    $metadataRoot = Join-Path $repo 'research/pilots/hmm-year-v1'
    $freeze = Get-Content -LiteralPath (Join-Path $metadataRoot 'freeze.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $manifestHash = Hash-File $manifestPath
    if ($manifestHash -ne $freeze.ManifestSha256 -or
        (Hash-File (Join-Path $metadataRoot 'protocol.json')) -ne $freeze.ProtocolSha256) { throw 'Immutable HMM protocol freeze differs.' }
    $amendmentPath = Join-Path $metadataRoot 'optimizer-amendment.json'
    $amendmentHash = Hash-File $amendmentPath
    if ($amendmentHash -ne '1fbe4088b32e94b788d916e4814523a55db85a78071d19719731a6e9e6b30b6c') {
        throw 'Pre-validation optimizer amendment differs from its immutable hash.'
    }
    $amendment = Get-Content -LiteralPath $amendmentPath -Raw -Encoding utf8 | ConvertFrom-Json
    if ($amendment.OriginalManifestSha256 -ne $manifestHash -or
        $amendment.OriginalProtocolSha256 -ne $freeze.ProtocolSha256 -or
        $amendment.NextEvaluationBank -ne 'heads-kkt only; no choice between original and amended banks using validation') {
        throw 'Optimizer amendment source/protocol/bank identity differs.'
    }
    $manifestObject = Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8 | ConvertFrom-Json
    if ($manifestObject.Schema -ne 'HmmYear/v1' -or $manifestObject.Sessions.Count -ne 239 -or
        (Hash-File $manifestObject.ParentQualifiedManifest) -ne $freeze.ParentQualifiedManifestSha256) { throw 'Frozen parent/source chronology differs.' }
    # Source facades are already qualified. Verify them without creating or rewriting archival inputs.
    $compatibilityPath = Join-Path $repo 'research/pilots/indicator-year-v1/compatibility.json'
    $compatibilityHash = $manifestObject.EvidenceSha256.PSObject.Properties['research/pilots/indicator-year-v1/compatibility.json'].Value
    if ((Hash-File $compatibilityPath) -ne $compatibilityHash) { throw 'Proof compatibility metadata differs.' }
    $compatibility = Get-Content -LiteralPath $compatibilityPath -Raw -Encoding utf8 | ConvertFrom-Json
    if ($compatibility.Entries.Count -ne 22) { throw 'Expected22 previously frozen proof facades.' }
    foreach ($entry in $compatibility.Entries) {
        $session = @($manifestObject.Sessions | Where-Object Date -eq $entry.Date)
        if ($session.Count -ne 1 -or $manifestObject.SourceFacades.PSObject.Properties[$entry.Date].Value -ne $entry.SourceFacade) {
            throw 'Facade/source session identity differs.'
        }
        Require-ResearchPath $entry.SourceFacade | Out-Null
        $original = Join-Path $manifestObject.InputRoot $entry.Date
        Require-ExistingInput $entry.OriginalProof $entry.OriginalProofSha256
        Require-ExistingInput $entry.NormalizedProof $entry.NormalizedProofSha256
        Require-ExistingInput $entry.ClockEvidence $entry.ClockEvidenceSha256
        Require-ExistingInput (Join-Path $entry.SourceFacade 'historical-source-proof.json') $entry.NormalizedProofSha256
        Require-ExistingInput (Join-Path $entry.SourceFacade 'trades-all.csv') $session[0].TickSha256 (Join-Path $original 'trades-all.csv')
        Require-ExistingInput (Join-Path $entry.SourceFacade 'warmup-bars.csv') $session[0].WarmupSha256 (Join-Path $original 'warmup-bars.csv')
    }
    $dotnet = (Get-Command dotnet -CommandType Application).Source
    $python = (Get-Command python -CommandType Application).Source
    Invoke-Checked $python @('research/pilots/hmm-year-v1/check_metadata.py') 'Metadata audit'
    $project = Join-Path $repo 'research/FuturesItiHmm.HmmYear.Runner'
    Invoke-Checked $dotnet @('build',$project,'--configuration','Release','--nologo','-v','quiet') 'Research build'
    $dll = Join-Path $project 'bin/Release/net10.0/FuturesItiHmm.HmmYear.Runner.dll'
    Invoke-Checked $dotnet @('test','research/FuturesItiHmm.Tests','--configuration','Release','--nologo','-v','quiet') 'Independent numerical and research regression suite'
    Invoke-Checked $dotnet @($dll,'--self-test') 'Runner self-test'
    Invoke-Checked $python @('research/verify_hmm_year.py','--self-test') 'Independent auditor self-test'
    Write-Json (Join-Path $destination 'run-lock.json') ([ordered]@{ Schema='HmmYearRunLock/v1'; ResearchOnly=$true;
        ManifestSha256=$manifestHash; ProtocolSha256=$freeze.ProtocolSha256; ToolAssemblySha256=(Hash-File $dll);
        OptimizerAmendmentSha256=$amendmentHash;
        ParentQualifiedManifestSha256=$freeze.ParentQualifiedManifestSha256; Dotnet=(& $dotnet --version);
        ValidationExposure=$manifestObject.ExposurePolicy })

    $eventsRoot = Join-Path $destination 'events'
    [IO.Directory]::CreateDirectory($eventsRoot) | Out-Null
    $eventWorkers = @()
    for ($shard=0; $shard -lt 8; $shard++) {
        $eventWorkers += Start-ResearchWorker "events-$shard" @($dll,'--events',$manifestPath,(Join-Path $eventsRoot "shard$shard"),"$shard",'8')
    }
    Wait-ResearchWorkers $eventWorkers @(0)
    $dates = @($manifestObject.Sessions | ForEach-Object Date)
    $seen = @{}
    for ($shard=0; $shard -lt 8; $shard++) {
        $folder = Join-Path $eventsRoot "shard$shard"
        $lock = Get-Content -LiteralPath (Join-Path $folder 'event-lock.json') -Raw -Encoding utf8 | ConvertFrom-Json
        if ($lock.ManifestHash -ne $manifestHash -or $lock.shard -ne $shard -or $lock.shards -ne 8) { throw 'Event shard lock differs.' }
        foreach ($file in Get-ChildItem -LiteralPath $folder -Filter 'events-*.json' -File) {
            $date = $file.BaseName.Substring(7)
            $index = [Array]::IndexOf($dates,[string]$date)
            if ($index -lt 0 -or $index % 8 -ne $shard -or $seen.ContainsKey($date)) { throw 'Duplicate/unexpected native-event day or shard.' }
            $seen[$date] = Hash-File $file.FullName
        }
    }
    if ($seen.Count -ne 239) { throw 'Every frozen source date must have exactly one successful event extraction; no new exclusions allowed.' }
    Write-Json (Join-Path $destination 'event-freeze.json') ([ordered]@{ ManifestSha256=$manifestHash; EventDays=$seen })
    $seedsRoot = Join-Path $destination 'seeds'
    [IO.Directory]::CreateDirectory($seedsRoot) | Out-Null
    $seedWorkers = @()
    foreach ($seed in @(11,29,47)) {
        $seedWorkers += Start-ResearchWorker "seed-$seed" @($dll,'--train-hmm',$manifestPath,$eventsRoot,(Join-Path $seedsRoot "seed$seed"),"$seed")
    }
    # Exit3 records a nonconverged seed; selection still requires at least one valid converged seed.
    Wait-ResearchWorkers $seedWorkers @(0,3)
    $selectedRoot = Join-Path $destination 'selected'
    Invoke-Checked $dotnet @($dll,'--select-hmm',$manifestPath,$eventsRoot,$seedsRoot,$selectedRoot) 'Frozen HMM seed selection'
    $hmmPath = Join-Path $selectedRoot 'hmm.json'
    Invoke-Checked $python @('research/verify_hmm_year.py','--manifest',$manifestPath,'--events',$eventsRoot,
        '--seeds',$seedsRoot,'--model',$hmmPath,'--output',(Join-Path $destination 'independent-hmm-audit.json')) 'Independent HMM audit'
    $frozenHmmHash = Hash-File $hmmPath
    if ($frozenHmmHash -ne $amendment.SelectedHmmSha256) {
        throw 'Selected HMM differs from the optimizer amendment; do not silently amend its frozen experiment.'
    }
    Write-Json (Join-Path $destination 'hmm-freeze.json') ([ordered]@{ ManifestSha256=$manifestHash; HmmSha256=(Hash-File $hmmPath);
        Scope='119 earlier HMM sessions only; no later standardization, EM or occupancy'; ToolAssemblySha256=(Hash-File $dll) })
    $clocksRoot = Join-Path $destination 'clocks'
    [IO.Directory]::CreateDirectory($clocksRoot) | Out-Null
    $clockWorkers = @()
    for ($shard=0; $shard -lt 8; $shard++) {
        $clockWorkers += Start-ResearchWorker "clocks-$shard" @($dll,'--snapshots',$manifestPath,$hmmPath,(Join-Path $clocksRoot "shard$shard"),"$shard",'8')
    }
    Wait-ResearchWorkers $clockWorkers @(0)
    $clockDates = @($manifestObject.Sessions | Where-Object Role -ne 'HmmTraining' | ForEach-Object Date)
    $clockSeen = @{}
    for ($shard=0; $shard -lt 8; $shard++) {
        $folder = Join-Path $clocksRoot "shard$shard"
        $lock = Get-Content -LiteralPath (Join-Path $folder 'clock-lock.json') -Raw -Encoding utf8 | ConvertFrom-Json
        if ($lock.ManifestHash -ne $manifestHash -or $lock.HmmHash -ne (Hash-File $hmmPath) -or $lock.shard -ne $shard -or $lock.shards -ne 8) {
            throw 'Snapshot shard manifest/HMM lock differs.'
        }
        foreach ($file in Get-ChildItem -LiteralPath $folder -Filter 'clock-*.json' -File) {
            if ($file.Name -eq 'clock-lock.json') { continue }
            $date = $file.BaseName.Substring(6)
            $index = [Array]::IndexOf($clockDates,[string]$date)
            if ($index -lt 0 -or $index % 8 -ne $shard -or $clockSeen.ContainsKey($date)) { throw 'Duplicate/unexpected snapshot date or shard.' }
            $clockSeen[$date] = Hash-File $file.FullName
        }
    }
    if ($clockSeen.Count -ne 120) { throw 'All120 head/tuning/validation dates require complete causal clocks.' }
    Write-Json (Join-Path $destination 'clock-freeze.json') ([ordered]@{ ManifestSha256=$manifestHash; HmmSha256=(Hash-File $hmmPath); ClockDays=$clockSeen })
    $headsRoot = Join-Path $destination 'heads-kkt'
    [IO.Directory]::CreateDirectory($headsRoot) | Out-Null
    $headWorkers = @()
    $families = @('GOnly','GDirect','GHMM','GNoMemory')
    foreach ($family in $families) {
        $headWorkers += Start-ResearchWorker "head-kkt-$family" @($dll,'--fit-kkt',$family,$manifestPath,$hmmPath,$clocksRoot,(Join-Path $headsRoot $family))
    }
    Wait-ResearchWorkers $headWorkers @(0)
    $models = [ordered]@{}
    $familyIds = @{ GOnly=1; GDirect=3; GHMM=6; GNoMemory=5 }
    foreach ($family in $families) {
        $path = Join-Path $headsRoot "$family/model.json"
        $head = Get-Content -LiteralPath $path -Raw -Encoding utf8 | ConvertFrom-Json
        if ($head.Schema -ne 'HmmYearHead/v1' -or [int]$head.Family -ne $familyIds[$family] -or
            $head.ManifestHash -ne $manifestHash -or $head.HmmHash -ne (Hash-File $hmmPath) -or
            -not $head.Model.Fit.Converged -or $head.ValidationUsed -or $head.SelectionRole -ne 'Tune only; no refit') {
            throw 'Head model scope, source or convergence mismatch.'
        }
        $optimizerLock = Get-Content -LiteralPath (Join-Path $headsRoot "$family/optimizer-lock.json") -Raw -Encoding utf8 | ConvertFrom-Json
        if ($optimizerLock.Schema -ne 'HmmYearKktOptimizer/v1' -or $optimizerLock.MaximumCombinedUpdates -ne 10000 -or
            $optimizerLock.KktTolerance -ne 1e-6 -or -not $optimizerLock.SameObjective -or
            -not $optimizerLock.SameDataWeightsTransformAndLambdaGrid -or $optimizerLock.ValidationOpened) {
            throw 'Head optimizer lock differs from the pre-validation amendment.'
        }
        $models[$family] = [ordered]@{ Path=$path; Sha256=(Hash-File $path); Lambda=$head.SelectedLambda;
            FittingWaves=$head.FittingWaves; FittingSessions=$head.FittingSessions; FittingSnapshots=$head.FittingSnapshots }
    }
    # This durable model freeze must precede opening validation results for evaluation.
    Write-Json (Join-Path $destination 'model-freeze.json') ([ordered]@{ Schema='HmmYearModelsFrozen/v1';
        ManifestSha256=$manifestHash; ProtocolSha256=$freeze.ProtocolSha256; HmmSha256=(Hash-File $hmmPath);
        OptimizerAmendmentSha256=$amendmentHash; EvaluationBank='heads-kkt';
        HeadParametersAndTransforms='May-June HeadTraining only'; LambdaSelection='July-August Tune only; no refit';
        ValidationUsedForSelection=$false; Models=$models; ToolAssemblySha256=(Hash-File $dll) })
    Invoke-Checked $python @('research/hmm_year_audit_heads.py','--manifest',$manifestPath,'--events',$eventsRoot,
        '--model',$hmmPath,'--clocks',$clocksRoot,'--heads',$headsRoot,'--phase','fit',
        '--output',(Join-Path $destination 'independent-head-audit.json')) 'Independent head fitting/tuning audit'
    foreach ($family in $families) {
        if ((Hash-File $models[$family].Path) -ne $models[$family].Sha256) { throw 'A frozen head changed before validation.' }
    }
    if ((Hash-File $manifestPath) -ne $manifestHash -or (Hash-File $hmmPath) -ne $frozenHmmHash -or
        (Hash-File $amendmentPath) -ne $amendmentHash) {
        throw 'Frozen manifest, selected HMM or optimizer amendment changed during head training.'
    }
    $evaluationRoot = Join-Path $destination 'evaluation'
    Invoke-Checked $dotnet @($dll,'--evaluate',$manifestPath,$hmmPath,$clocksRoot,$headsRoot,$evaluationRoot) 'Reserved validation and full-wave evaluation'
    foreach ($family in $families) {
        if ((Hash-File $models[$family].Path) -ne $models[$family].Sha256) { throw 'A frozen head changed during validation.' }
    }
    if ((Hash-File $manifestPath) -ne $manifestHash -or (Hash-File $hmmPath) -ne $frozenHmmHash -or
        (Hash-File $amendmentPath) -ne $amendmentHash) {
        throw 'Frozen manifest, selected HMM or optimizer amendment changed during validation.'
    }
    Invoke-Checked $python @('research/hmm_year_audit_validation.py','--manifest',$manifestPath,'--events',$eventsRoot,
        '--model',$hmmPath,'--clocks',$clocksRoot,'--heads',$headsRoot,'--freeze',(Join-Path $destination 'model-freeze.json'),
        '--evaluation',$evaluationRoot,'--output',(Join-Path $destination 'independent-validation-audit.json')) 'Independent validation and reconciliation audit'
    Write-Output "Actual HMM research finished: $destination"
}
finally {
    foreach ($worker in $startedWorkers) {
        try { if (-not $worker.Process.HasExited) { Stop-Process -Id $worker.Process.Id -ErrorAction SilentlyContinue } } catch { }
    }
    Pop-Location
}
