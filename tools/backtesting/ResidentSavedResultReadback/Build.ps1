param([Parameter(Mandatory)][string]$ReferencePackage,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $OutputDirectory){throw 'Build directory already exists; preserve prior outputs.'}
[void][IO.Directory]::CreateDirectory($OutputDirectory)
$references=@();$pins=@()
foreach($file in Get-ChildItem -LiteralPath $ReferencePackage -File -Filter '*.dll'|Sort-Object Name){
 try{$identity=[Reflection.AssemblyName]::GetAssemblyName($file.FullName)}catch{continue}
 $references+='<Reference Include="'+$identity.Name+'"><HintPath>'+[Security.SecurityElement]::Escape($file.FullName)+'</HintPath><Private>false</Private></Reference>'
 $pins+=[pscustomobject]@{Name=$identity.Name;Path=$file.FullName;Sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
}
$project='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType><AssemblyName>ResidentSavedResultReadback</AssemblyName><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><LangVersion>14.0</LangVersion><EnableDefaultCompileItems>false</EnableDefaultCompileItems><AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath><OutputPath>'+[Security.SecurityElement]::Escape((Join-Path $OutputDirectory 'out'))+'</OutputPath></PropertyGroup><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/><Compile Include="'+[Security.SecurityElement]::Escape((Join-Path $PSScriptRoot 'Program.cs'))+'"/>'+($references-join'')+'</ItemGroup></Project>'
$path=Join-Path $OutputDirectory 'Readback.csproj';[IO.File]::WriteAllText($path,$project)
& dotnet build $path -p:UseSnapshotContracts=true --nologo -v:q *> (Join-Path $OutputDirectory 'build.log')
if($LASTEXITCODE-ne0){Get-Content -LiteralPath (Join-Path $OutputDirectory 'build.log') -Tail 20;throw 'Readback verifier compile failed.'}
foreach($pin in $pins){if((Get-FileHash -LiteralPath $pin.Path -Algorithm SHA256).Hash.ToLowerInvariant()-ne$pin.Sha256){throw 'Reference DLL changed during helper build.'}}
$dll=Join-Path $OutputDirectory 'out\ResidentSavedResultReadback.dll'
[pscustomobject]@{Schema='NormalResidentArchiveReadback.Build.v1';Tool=$dll;ToolSha256=(Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant();Source=Join-Path $PSScriptRoot 'Program.cs';SourceSha256=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'Program.cs') -Algorithm SHA256).Hash.ToLowerInvariant();ReferencePackage=[IO.Path]::GetFullPath($ReferencePackage);References=$pins;Compiled=$true;Executed=$false;SaveCalls=0;FinancialActions=0}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $OutputDirectory 'build-manifest.json')
Write-Output $dll
