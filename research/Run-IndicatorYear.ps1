param(
    [string]$Manifest = 'research/pilots/indicator-year-v1/manifest.json',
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
function Ensure-LinkedInput([string]$Source, [string]$Target, [string]$ExpectedHash) {
    Require-ResearchPath $Target | Out-Null
    $entry = Get-Item -LiteralPath $Target -Force -ErrorAction SilentlyContinue
    if ($null -eq $entry) {
        try {
            New-Item -ItemType SymbolicLink -Path $Target -Target $Source -ErrorAction Stop | Out-Null
        }
        catch {
            # A failed link must not leave an entry that a copy could overwrite or follow.
            if ($null -ne (Get-Item -LiteralPath $Target -Force -ErrorAction SilentlyContinue)) { throw }
            Copy-Item -LiteralPath $Source -Destination $Target -ErrorAction Stop
        }
        $entry = Get-Item -LiteralPath $Target -Force
    }
    if ($entry.PSIsContainer) { throw "Expected a source file: $Target" }
    $info = [IO.FileInfo]::new($Target)
    if ($null -ne $info.LinkTarget) {
        $actualTarget = $info.ResolveLinkTarget($true).FullName
        if (-not [IO.Path]::GetFullPath($actualTarget).Equals([IO.Path]::GetFullPath($Source), [StringComparison]::OrdinalIgnoreCase)) {
            throw "Existing source link points somewhere unexpected: $Target"
        }
    }
    if ((Hash-File $Target) -ne $ExpectedHash) { throw "Frozen input hash mismatch: $Target" }
}

Require-ResearchPath $destination | Out-Null
if ($null -ne (Get-Item -LiteralPath $destination -Force -ErrorAction SilentlyContinue)) {
    throw 'Choose a new OutputRoot; all existing experiment evidence is preserved.'
}
[IO.Directory]::CreateDirectory($destination) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $destination 'logs')) | Out-Null
Push-Location $repo
try {
    $manifestPath = [IO.Path]::GetFullPath($Manifest)
    $metaRoot = Join-Path $repo 'research/pilots/indicator-year-v1'
    $frozen = Get-Content -LiteralPath (Join-Path $metaRoot 'freeze.json') -Raw | ConvertFrom-Json
    $parentHash = Hash-File $manifestPath
    if ($parentHash -ne $frozen.ManifestSha256) { throw 'Parent manifest differs from its immutable metadata freeze.' }
    $parent = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $compatibilityPath = Join-Path $metaRoot 'compatibility.json'
    if ((Hash-File $compatibilityPath) -ne $frozen.CompatibilitySha256) { throw 'Compatibility metadata freeze mismatch.' }
    $compatibility = Get-Content -LiteralPath $compatibilityPath -Raw | ConvertFrom-Json
    if ($parent.Schema -ne 'IndicatorYear/v1' -or $parent.Sessions.Count -ne 257 -or $compatibility.Entries.Count -ne 22) {
        throw 'Unexpected frozen year metadata shape.'
    }
    $inputRoot = [IO.Path]::GetFullPath($parent.InputRoot)
    foreach ($entry in $compatibility.Entries) {
        if ($entry.Date -notmatch '^\d{4}-\d{2}-\d{2}$') { throw 'Invalid facade date.' }
        $session = @($parent.Sessions | Where-Object Date -eq $entry.Date)
        if ($session.Count -ne 1) { throw 'Facade must identify one frozen session.' }
        $facadeProperty = $parent.SourceFacades.PSObject.Properties[$entry.Date]
        if ($null -eq $facadeProperty -or $facadeProperty.Value -ne $entry.SourceFacade) { throw 'Facade map mismatch.' }
        $facade = Require-ResearchPath $entry.SourceFacade
        [IO.Directory]::CreateDirectory($facade) | Out-Null
        if ((Hash-File $entry.OriginalProof) -ne $entry.OriginalProofSha256 -or
            (Hash-File $entry.NormalizedProof) -ne $entry.NormalizedProofSha256 -or
            (Hash-File $entry.ClockEvidence) -ne $entry.ClockEvidenceSha256) { throw 'Proof compatibility evidence changed.' }
        $originalFolder = [IO.Path]::GetFullPath((Join-Path $inputRoot $entry.Date))
        if (-not $originalFolder.StartsWith($inputRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Original source directory escapes the frozen archive.'
        }
        Ensure-LinkedInput (Join-Path $originalFolder 'trades-all.csv') (Join-Path $facade 'trades-all.csv') $session[0].TickSha256
        Ensure-LinkedInput (Join-Path $originalFolder 'warmup-bars.csv') (Join-Path $facade 'warmup-bars.csv') $session[0].WarmupSha256
        $facadeProof = Join-Path $facade 'historical-source-proof.json'
        $proofEntry = Get-Item -LiteralPath $facadeProof -Force -ErrorAction SilentlyContinue
        if ($null -eq $proofEntry) { Copy-Item -LiteralPath $entry.NormalizedProof -Destination $facadeProof }
        if ((Hash-File $facadeProof) -ne $entry.NormalizedProofSha256) {
            throw "Existing normalized proof differs; it will not be overwritten: $facadeProof"
        }
    }
    $dotnet = (Get-Command dotnet -CommandType Application).Source
    $project = Join-Path $repo 'research/FuturesItiHmm.IndicatorYear.Runner'
    & $dotnet build $project --configuration Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Year research runner build failed.' }
    $dll = Join-Path $project 'bin/Release/net10.0/FuturesItiHmm.IndicatorYear.Runner.dll'
    & $dotnet $dll --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Year runner self-test failed.' }
    & python research/verify_indicator_year.py --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Independent auditor self-test failed.' }

    $replayRoot = Join-Path $destination 'replay'
    [IO.Directory]::CreateDirectory($replayRoot) | Out-Null
    $replayWorkers = @()
    for ($shard=0; $shard -lt 8; $shard++) {
        $replayWorkers += Start-ResearchWorker "replay-$shard" @($dll,'--replay',$manifestPath,(Join-Path $replayRoot "shard$shard"),"$shard",'8')
    }
    Wait-ResearchWorkers $replayWorkers @(0,3)
    $attempted = @{}
    $qualified = [Collections.Generic.List[string]]::new()
    $failures = [Collections.Generic.List[object]]::new()
    $originalDates = @($parent.Sessions | ForEach-Object Date)
    for ($shard=0; $shard -lt 8; $shard++) {
        $lock = Get-Content -LiteralPath (Join-Path $replayRoot "shard$shard/manifest-lock.json") -Raw | ConvertFrom-Json
        if ($lock.ManifestHash -ne $parentHash -or $lock.shard -ne $shard -or $lock.shards -ne 8) { throw 'Replay shard manifest lock mismatch.' }
        $summaryPath = Join-Path $replayRoot "shard$shard/replay-summary.json"
        $summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
        foreach ($item in @($summary.Sessions)) {
            if ($attempted.ContainsKey($item.Date)) { throw "Duplicate replay attempt: $($item.Date)" }
            $index = [Array]::IndexOf($originalDates, [string]$item.Date)
            if ($index -lt 0 -or $index % 8 -ne $shard -or $item.Role -ne $parent.Sessions[$index].Role) { throw 'Replay success date/role/shard mismatch.' }
            $attempted[$item.Date] = 'Qualified'
            $qualified.Add($item.Date)
        }
        foreach ($item in @($summary.Failures)) {
            if ($attempted.ContainsKey($item.Date) -or $item.Status -ne 'QualificationFailed') { throw 'Duplicate/invalid failure ledger entry.' }
            $index = [Array]::IndexOf($originalDates, [string]$item.Date)
            if ($index -lt 0 -or $index % 8 -ne $shard -or $item.Role -ne $parent.Sessions[$index].Role) { throw 'Replay failure date/role/shard mismatch.' }
            $attempted[$item.Date] = 'QualificationFailed'
            $failures.Add($item)
        }
    }
    if ($attempted.Count -ne 257 -or @($originalDates | Where-Object { -not $attempted.ContainsKey($_) }).Count -ne 0 -or
        @($attempted.Keys | Where-Object { $_ -notin $originalDates }).Count -ne 0) { throw 'Every admitted date must appear exactly once in the qualification ledger.' }
    foreach ($failure in $failures) {
        $original = @($parent.Sessions | Where-Object Date -eq $failure.Date)[0]
        if ($failure.Role -ne $original.Role) { throw 'Failure role differs from frozen source role.' }
    }
    $rule = 'Outcome-blind legacy strict source qualification. No date-boundary shifts, source/bar fabrication or model-based exclusions. Empty trade intervals are not automatically proof of provider corruption.'
    $ledgerPath = Join-Path $destination 'qualification-ledger.json'
    $kept = @($parent.Sessions | Where-Object { $attempted[$_.Date] -eq 'Qualified' })
    $counts = [ordered]@{ Qualified=[ordered]@{}; Failures=[ordered]@{} }
    foreach ($role in @('Fit','Tune','Validation')) {
        $counts.Qualified[$role] = @($kept | Where-Object Role -eq $role).Count
        $counts.Failures[$role] = @($failures | Where-Object Role -eq $role).Count
        if ($counts.Qualified[$role] -eq 0) { throw "No qualified $role sessions remain." }
    }
    Write-Json $ledgerPath ([ordered]@{ ParentManifestSha256=$parentHash; Rule=$rule; Qualified=@($qualified | Sort-Object); Failures=@($failures | Sort-Object Date); Counts=$counts })
    $qualifiedManifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    $qualifiedManifest.Sessions = $kept
    $qualifiedManifest | Add-Member -NotePropertyName ParentManifestSha256 -NotePropertyValue $parentHash
    $qualifiedManifest | Add-Member -NotePropertyName QualificationLedgerSha256 -NotePropertyValue (Hash-File $ledgerPath)
    $qualifiedManifest | Add-Member -NotePropertyName QualificationPolicy -NotePropertyValue $rule
    $qualifiedPath = Join-Path $destination 'qualified-manifest.json'
    Write-Json $qualifiedPath $qualifiedManifest
    & python research/verify_indicator_year.py --metadata $qualifiedPath
    if ($LASTEXITCODE -ne 0) { throw 'Independent metadata/qualification audit failed before fitting.' }

    $modelsRoot = Join-Path $destination 'models'
    [IO.Directory]::CreateDirectory($modelsRoot) | Out-Null
    $fitWorkers = @()
    foreach ($variant in @('G','GEMA','GADX','GBoth')) {
        $fitWorkers += Start-ResearchWorker "fit-$variant" @($dll,'--fit',$variant,$qualifiedPath,$replayRoot,(Join-Path $modelsRoot $variant))
    }
    Wait-ResearchWorkers $fitWorkers @(0)
    $models = [ordered]@{}
    foreach ($variant in @('G','GEMA','GADX','GBoth')) {
        $modelPath = Join-Path $modelsRoot "$variant/model.json"
        $model = Get-Content -LiteralPath $modelPath -Raw | ConvertFrom-Json
        if ($model.Variant -ne $variant -or $model.ManifestHash -ne (Hash-File $qualifiedPath) -or
            -not $model.Model.Fit.Converged -or $model.SelectionRole -ne 'Tune only' -or
            $model.ValidationStatus -ne 'Not opened by fitting/selection') { throw 'Model selection/refit scope or convergence mismatch.' }
        $models[$variant] = [ordered]@{ Path=$modelPath; Sha256=(Hash-File $modelPath); Lambda=$model.SelectedLambda;
            FittingWaves=$model.FittingWaves; FittingSessions=$model.FittingSessions; FittingSnapshots=$model.FittingSnapshots }
    }
    Write-Json (Join-Path $destination 'model-freeze.json') ([ordered]@{ Schema='IndicatorYearModelsFrozen/v1'; ManifestSha256=(Hash-File $qualifiedPath);
        FitParametersAndTransforms='Fit dates only, no Tune or Validation refit'; SelectedLambdaFrom='Tune dates only'; ValidationModelSelection=$false; Models=$models })
    $evaluationRoot = Join-Path $destination 'evaluation'
    & $dotnet $dll --evaluate $qualifiedPath $replayRoot $modelsRoot $evaluationRoot
    if ($LASTEXITCODE -ne 0) { throw 'Reserved validation evaluation failed.' }
    & python research/verify_indicator_year.py $qualifiedPath $replayRoot $modelsRoot $evaluationRoot (Join-Path $destination 'independent-verification.json')
    if ($LASTEXITCODE -ne 0) { throw 'Independent year fitting/validation audit failed.' }
    Write-Output "Year indicator research finished: $destination"
}
finally {
    # Only children started by this wrapper are stopped after a failure/interruption.
    foreach ($worker in $startedWorkers) {
        try { if (-not $worker.Process.HasExited) { Stop-Process -Id $worker.Process.Id -ErrorAction SilentlyContinue } } catch { }
    }
    Pop-Location
}
