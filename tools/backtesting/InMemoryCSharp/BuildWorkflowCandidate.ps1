param(
    [Parameter(Mandatory)][string] $SourceRecipe,
    [Parameter(Mandatory)][string] $V33References,
    [Parameter(Mandatory)][string] $StorageAssembly,
    [Parameter(Mandatory)][string] $OutputDirectory
)
$ErrorActionPreference='Stop'
# Reuse the complete existing Domain source/overlay/exclusion recipe; never alter source or frozen packages.
[xml]$project=Get-Content -Raw -LiteralPath $SourceRecipe
$output=[IO.Path]::GetFullPath($OutputDirectory).Replace('\','/')
$references=[IO.Path]::GetFullPath($V33References).Replace('\','/')
$storage=[IO.Path]::GetFullPath($StorageAssembly).Replace('\','/')
if(-not(Test-Path -LiteralPath $storage -PathType Leaf)){throw 'Rebuilt Storage assembly is required.'}
if(-not(Test-Path -LiteralPath "$references/TomasAI.IFM.Domain.Trade.dll" -PathType Leaf)){throw 'Original V33 reference set is required.'}
New-Item -ItemType Directory -Force -Path $output | Out-Null
$project.Project.PropertyGroup.OutputPath="$output/out/"
$items=$project.Project.ItemGroup
@($items.Reference)|ForEach-Object{[void]$items.RemoveChild($_)}
$reference=$project.CreateElement('Reference')
$reference.SetAttribute('Include',"$references/*.dll")
$reference.SetAttribute('Exclude',"$references/TomasAI.IFM.Domain.Trade.dll;$references/TomasAI.IFM.Application.Storage.dll")
[void]$items.AppendChild($reference)
$replacement=$project.CreateElement('Reference');$replacement.SetAttribute('Include',$storage);[void]$items.AppendChild($replacement)
$projectFile="$output/workflow.csproj";$project.Save($projectFile)
$evaluated=(& dotnet msbuild $projectFile -getItem:Compile -nologo | Out-String | ConvertFrom-Json)
if($LASTEXITCODE -ne 0){throw 'Unable to inventory the exact Domain source set.'}
$before=@($evaluated.Items.Compile|ForEach-Object{[pscustomobject]@{Path=$_.FullPath;Sha256=(Get-FileHash -LiteralPath $_.FullPath -Algorithm SHA256).Hash.ToLowerInvariant()}})
& dotnet build $projectFile -o "$output/out" --nologo
if($LASTEXITCODE -ne 0){throw 'Actual Domain source build failed.'}
foreach($source in $before){if((Get-FileHash -LiteralPath $source.Path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $source.Sha256){throw "Source changed during build: $($source.Path)"}}
$receipt=[pscustomobject]@{
    Schema='IFM.InMemoryWorkflowCandidateBuild.v1';SourceRecipe=[IO.Path]::GetFullPath($SourceRecipe)
    SourceRecipeSha256=(Get-FileHash -LiteralPath $SourceRecipe -Algorithm SHA256).Hash.ToLowerInvariant()
    V33References=$references;StorageAssembly=$storage;StorageSha256=(Get-FileHash -LiteralPath $storage -Algorithm SHA256).Hash.ToLowerInvariant()
    ActualDomainAssembly="$output/out/TomasAI.IFM.Domain.Trade.dll"
    ActualDomainSha256=(Get-FileHash -LiteralPath "$output/out/TomasAI.IFM.Domain.Trade.dll" -Algorithm SHA256).Hash.ToLowerInvariant()
    Sources=$before;Qualification='Build provenance only. Normal preparation and runtime qualification remain separate.'
}
$receipt|ConvertTo-Json -Depth 8|Set-Content -LiteralPath "$output/build-receipt.json" -Encoding utf8
