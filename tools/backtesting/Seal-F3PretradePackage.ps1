param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Destination,[Parameter(Mandatory)][string]$EntryName,[Parameter(Mandatory)][string]$ProfileId,[Parameter(Mandatory)][ValidateSet('ComponentOnly','BootstrapReady')][string]$Qualification,[string]$RuntimeVersion='11.0.1',[string]$RuntimeIdentifier='win-x64')
$ErrorActionPreference='Stop'
$sourceRoot=[IO.Path]::GetFullPath($Source);$destinationRoot=[IO.Path]::GetFullPath($Destination)
if(-not(Test-Path -LiteralPath $sourceRoot -PathType Container) -or (Test-Path -LiteralPath $destinationRoot)){throw 'F3.SEAL.ORIGINAL_SOURCE_AND_FRESH_DESTINATION_REQUIRED'}
function Pin([string]$Path){$i=Get-Item -LiteralPath $Path;return [ordered]@{Path=$i.FullName;Bytes=$i.Length;Sha256=(Get-FileHash -LiteralPath $i.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
function NoLinks([string]$Path){for($part=$Path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'F3.SEAL.LINK_FORBIDDEN'}}}
NoLinks $sourceRoot;NoLinks $destinationRoot
$sourceFiles=@(Get-ChildItem -LiteralPath $sourceRoot -File -Recurse|Sort-Object FullName)
if($sourceFiles.Count -lt 1 -or $sourceFiles.Count -gt 4096){throw 'F3.SEAL.CLOSED_FILE_ROSTER_BOUND'}
$null=[IO.Directory]::CreateDirectory($destinationRoot);$originals=@()
foreach($file in $sourceFiles){NoLinks $file.FullName;$before=Pin $file.FullName;if($before.Bytes -gt 536870912){throw 'F3.SEAL.FILE_BYTE_BOUND'};$relative=[IO.Path]::GetRelativePath($sourceRoot,$file.FullName);$target=Join-Path $destinationRoot $relative;$null=[IO.Directory]::CreateDirectory((Split-Path -Parent $target));Copy-Item -LiteralPath $file.FullName -Destination $target;$after=Pin $target;if($before.Bytes -ne $after.Bytes -or $before.Sha256 -cne $after.Sha256){throw 'F3.SEAL.COPY_CHANGED'};$originals+=[ordered]@{Original=$before;Copy=$after}}
$selection=[ordered]@{}
foreach($file in Get-ChildItem -LiteralPath $destinationRoot -File -Recurse -Filter '*.dll'){
 $stream=[IO.File]::OpenRead($file.FullName);$pe=[Reflection.PortableExecutable.PEReader]::new($stream)
 try{if($pe.HasMetadata){$reader=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe);if($reader.IsAssembly){$name=$reader.GetString($reader.GetAssemblyDefinition().Name);if(-not $name.EndsWith('.resources',[StringComparison]::Ordinal)){if($selection.Contains($name)){throw ('F3.SEAL.AMBIGUOUS_MANAGED_OWNER: '+$name)};$selection[$name]=$file.FullName}}}}finally{$pe.Dispose();$stream.Dispose()}
}
$entry=Join-Path $destinationRoot $EntryName
if(-not(Test-Path -LiteralPath $entry -PathType Leaf) -or -not(Test-Path -LiteralPath ([IO.Path]::ChangeExtension($entry,'.deps.json'))) -or -not(Test-Path -LiteralPath ([IO.Path]::ChangeExtension($entry,'.runtimeconfig.json')))){throw 'F3.SEAL.ORIGINAL_ENTRY_CLOSURE_REQUIRED'}
$files=@(Get-ChildItem -LiteralPath $destinationRoot -File -Recurse|Sort-Object FullName|ForEach-Object {Pin $_.FullName})
$manifest=[ordered]@{Version=1;Contract='SnapshotSharedCSharp.v1';ProfileId=$ProfileId;Qualification=$Qualification;RuntimeVersion=$RuntimeVersion;Files=$files;EntryAssembly=(Pin $entry);AssemblySelection=$selection;RuntimeIdentifier=$RuntimeIdentifier}
$path=Join-Path $destinationRoot 'runtime-pretrade-package.json';$manifest|ConvertTo-Json -Depth 15|Set-Content -LiteralPath $path
[ordered]@{Contract='F3.PretradePackageSeal.v1';Manifest=(Pin $path);CopiedFiles=$originals;SourceClosedOutput=$sourceRoot;SourceSeal=(Pin $PSCommandPath);ClosureLoadValidationPending=$true;DevelopmentStarted=$false;LifecycleExecuted=$false}|ConvertTo-Json -Depth 12
