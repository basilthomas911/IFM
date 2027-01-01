param(
    [Parameter(Mandatory)][string]$Workspace,
    [Parameter(Mandatory)][string]$ReferencePackage,
    [Parameter(Mandatory)][string]$OutputRoot
)
$ErrorActionPreference = 'Stop'
$workspacePath = [IO.Path]::GetFullPath($Workspace)
$packagePath = [IO.Path]::GetFullPath($ReferencePackage)
$outputPath = [IO.Path]::GetFullPath($OutputRoot)
$core = Join-Path $workspacePath 'TomasAI.IFM.Application.Api.Server.Core'
$oldHooks = Join-Path $workspacePath 'TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay\CoreInfraV3'
$generation = Join-Path $outputPath ('current-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))
[void][IO.Directory]::CreateDirectory($generation)
$sources = Join-Path $generation 'source'
[void][IO.Directory]::CreateDirectory($sources)
$aliases = @(
 'using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;',
 'using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;',
 'using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;',
 'using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;'
) -join "`r`n"
$aliases += "`r`n"
$rows = @()
foreach ($old in Get-ChildItem -LiteralPath (Join-Path $oldHooks 'Overrides') -Recurse -Filter '*.cs' | Sort-Object FullName) {
    $relative = [IO.Path]::GetRelativePath((Join-Path $oldHooks 'Overrides'), $old.FullName)
    $original = Join-Path $core $relative
    if (-not [IO.File]::Exists($original)) { throw ('Current Core source missing: ' + $relative) }
    $target = Join-Path $sources $relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    $body = [IO.File]::ReadAllText($original)
    [IO.File]::WriteAllText($target, $aliases + $body, [Text.UTF8Encoding]::new($false))
    $generated = [IO.File]::ReadAllText($target)
    if (-not $generated.StartsWith($aliases, [StringComparison]::Ordinal) -or
        $generated.Substring($aliases.Length) -cne $body) { throw ('Non-alias change: ' + $relative) }
    $rows += [pscustomobject]@{ RelativePath = $relative; CurrentSource = $original; HookedSource = $target;
        CurrentSourceSha256 = (Get-FileHash -LiteralPath $original -Algorithm SHA256).Hash.ToLowerInvariant();
        HookedSourceSha256 = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant();
        CurrentBodyPreservedExactly = $true }
}
$effects = Join-Path $sources 'CoreFileEffects.cs'
[IO.File]::WriteAllBytes($effects, [IO.File]::ReadAllBytes((Join-Path $oldHooks 'CoreFileEffects.cs')))
function Escape([string]$value) { [Security.SecurityElement]::Escape($value) }
$exclude = @((Join-Path $core 'obj\**'), (Join-Path $core 'bin\**'), (Join-Path $core '.artifacts\**')) + @($rows.CurrentSource)
$compile = '<Compile Include="' + (Escape (Join-Path $core '**\*.cs')) + '" Exclude="' + (Escape ($exclude -join ';')) + '"/>' +
    '<Compile Include="' + (Escape (Join-Path $sources '**\*.cs')) + '"/>'
$references = @()
foreach ($dll in Get-ChildItem -LiteralPath $packagePath -Filter '*.dll' | Sort-Object Name) {
    if ($dll.BaseName -eq 'TomasAI.IFM.Application.Api.Server.Core') { continue }
    try { $identity = [Reflection.AssemblyName]::GetAssemblyName($dll.FullName) }
    catch [BadImageFormatException] { continue }
    $references += '<Reference Include="' + (Escape $identity.Name) + '"><HintPath>' +
        (Escape $dll.FullName) + '</HintPath><Private>false</Private></Reference>'
}
if (-not [IO.File]::Exists((Join-Path $packagePath 'TomasAI.IFM.Application.Backtesting.CaseAccess.dll'))) {
    throw 'The current compatible package must include CaseAccess.'
}
$project = Join-Path $generation 'Core.Resident.AccessReference.csproj'
$xml = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework>' +
 '<AssemblyName>TomasAI.IFM.Application.Api.Server.Core</AssemblyName><ImplicitUsings>enable</ImplicitUsings>' +
 '<Nullable>enable</Nullable><LangVersion>14.0</LangVersion><EnableDefaultCompileItems>false</EnableDefaultCompileItems>' +
 '<NoWarn>CS8600;CS8601;CS8602;CS8603;CS8604;CS8618;CS8625;CS9113;CS8632</NoWarn></PropertyGroup>' +
 '<ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/>' + $compile + ($references -join '') +
 '<Using Include="TomasAI.IFM.Application.EventModelActor"/><Using Include="TomasAI.IFM.Application.EventSourcing"/>' +
 '</ItemGroup></Project>'
[IO.File]::WriteAllText($project, $xml)
$output = Join-Path $generation 'out'
$log = Join-Path $generation 'build.log'
& dotnet build $project '-p:UseSnapshotContracts=true' -o $output --nologo -v quiet *> $log
$exit = $LASTEXITCODE
$manifest = [ordered]@{ Contract = 'Backtesting.CurrentCoreAccessOverlay.v1'; Workspace = $workspacePath;
    ReferencePackage = $packagePath; Project = $project; Output = $output; BuildExitCode = $exit;
    HookedSourceCount = $rows.Count; HookedSources = $rows; AllHookedBodiesPreservedExactly = $true;
    StaleOverrideBodiesCompiled = $false; CoreFileEffectsSha256 = (Get-FileHash -LiteralPath $effects -Algorithm SHA256).Hash.ToLowerInvariant() }
if ($exit -eq 0) {
    $assembly = Join-Path $output 'TomasAI.IFM.Application.Api.Server.Core.dll'
    $manifest.AssemblyPath = $assembly
    $manifest.AssemblySha256 = (Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash.ToLowerInvariant()
}
$manifestPath = Join-Path $generation 'current-source-manifest.json'
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 8))
if ($exit -ne 0) { Get-Content -LiteralPath $log -Tail 30; throw ('Current Core overlay build failed: ' + $generation) }
[pscustomobject]@{ Contract = $manifest.Contract; ManifestPath = $manifestPath;
    AssemblyPath = $manifest.AssemblyPath; AssemblySha256 = $manifest.AssemblySha256;
    HookedSourceCount = $rows.Count; AllHookedBodiesPreservedExactly = $true; BuildExitCode = $exit } | ConvertTo-Json
