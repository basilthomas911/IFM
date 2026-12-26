param([Parameter(Mandatory)][string]$Admission,[Parameter(Mandatory)][string]$AdmissionSha256,[switch]$Execute)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
function Assert-UniqueJson([System.Text.Json.JsonElement]$Value,[int]$Depth=0){
 if($Depth -gt 64){throw 'FINANCIAL.LIFECYCLE.WRAPPER.JSON_DEPTH'}
 if($Value.ValueKind -eq [System.Text.Json.JsonValueKind]::Object){$seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal);foreach($p in $Value.EnumerateObject()){if(-not $seen.Add($p.Name)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.DUPLICATE_JSON_PROPERTY'};Assert-UniqueJson -Value $p.Value -Depth ($Depth+1)}}
 elseif($Value.ValueKind -eq [System.Text.Json.JsonValueKind]::Array){foreach($item in $Value.EnumerateArray()){Assert-UniqueJson -Value $item -Depth ($Depth+1)}}
}
function Read-CheckedJson([string]$Path){
 if((Get-Item -LiteralPath $Path).Length -gt 1048576){throw 'FINANCIAL.LIFECYCLE.WRAPPER.JSON_BYTE_BOUND'}
 $raw=[IO.File]::ReadAllText($Path);$document=[System.Text.Json.JsonDocument]::Parse($raw)
 try{Assert-UniqueJson $document.RootElement}finally{$document.Dispose()};return ($raw|ConvertFrom-Json)
}
function Same-Pin($a,$b){return $a -and $b -and $a.Path -ceq $b.Path -and $a.Bytes -eq $b.Bytes -and $a.Sha256 -ceq $b.Sha256}
function Require-Pin($pin){
 if(-not $pin -or -not [IO.Path]::IsPathFullyQualified($pin.Path) -or $pin.Bytes -lt 1 -or $pin.Bytes -gt 536870912 -or $pin.Sha256 -cnotmatch '^[0-9a-f]{64}$'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.BOUNDED_ABSOLUTE_PIN_REQUIRED'}
 $path=[IO.Path]::GetFullPath($pin.Path)
 for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.LINK_FORBIDDEN'}}
 $item=Get-Item -LiteralPath $path
 if($item.PSIsContainer -or $item.Length -ne $pin.Bytes -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $pin.Sha256){throw ('FINANCIAL.LIFECYCLE.WRAPPER.CHANGED_PIN: '+$path)}
}
function Join-Consoles($Captures){
 $tasks=[Threading.Tasks.Task[]]@($Captures|ForEach-Object Completion);$all=[Threading.Tasks.Task]::WhenAll($tasks)
 try{$null=$all.Wait(5000)}catch{}
 if(-not $all.IsCompleted){foreach($capture in $Captures){$capture.CancelAndCloseInput()};try{$null=$all.Wait(5000)}catch{}}
 $rows=@();foreach($capture in $Captures){if($capture.Completion.IsCompletedSuccessfully){$rows+=$capture.Completion.Result}}
 $failure=if(-not $all.IsCompleted){'ConsoleDrainJoinUncertain'}elseif(@($rows).Count -ne @($Captures).Count -or @($rows|Where-Object {-not $_.EofObserved -or $_.FailureCategory -or $_.Overflow}).Count){'ConsoleEvidenceIncomplete'}else{$null}
 return [pscustomobject]@{Joined=$all.IsCompleted;Evidence=$rows;Failure=$failure}
}
function Get-ObservedOwnerIdentity([scriptblock]$Observe,[scriptblock]$RemainingSeconds,[int]$ExpectedProcessId,[long]$ExpectedStartedUtcTicks,[string]$ExpectedImage,[string]$ExpectedSha256){
 while($true){
  if((& $RemainingSeconds) -le 0){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_IDENTITY_ORIGINAL_DEADLINE_EXPIRED'}
  # Query exceptions are terminal and preserve their original category/message.
  $observed=& $Observe
  if($observed.Exited){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_EXITED_BEFORE_IDENTITY'}
  if($observed.ProcessId -ne $ExpectedProcessId -or $observed.StartedUtcTicks -ne $ExpectedStartedUtcTicks){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_IDENTITY_CHANGED'}
  $observedImage=$observed.Image
  if([string]::IsNullOrWhiteSpace($observedImage)){ $remaining=& $RemainingSeconds; if($remaining -le 0){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_IDENTITY_ORIGINAL_DEADLINE_EXPIRED'}; Start-Sleep -Milliseconds ([int][Math]::Min(50,[Math]::Floor($remaining*1000)));continue }
  if($observedImage -cne $ExpectedImage){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ACTUAL_OWNER_IMAGE_MISMATCH'}
  $observedSha256=(Get-FileHash -LiteralPath $observedImage -Algorithm SHA256).Hash.ToLowerInvariant()
  if($observedSha256 -cne $ExpectedSha256){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ACTUAL_OWNER_IMAGE_MISMATCH'}
  if((& $RemainingSeconds) -le 0){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_IDENTITY_ORIGINAL_DEADLINE_EXPIRED'}
  return [ordered]@{ProcessId=$observed.ProcessId;StartedUtcTicks=$observed.StartedUtcTicks;Image=$observedImage;ImageSha256=$observedSha256}
 }
}
function Read-ReportedRetainedOwnerFailure([string]$Path,[Guid]$ExpectedStartOperationId){
 # The original owner publishes this evidence before retaining its physical
 # resources. Reporting its failure never proves a join or permits cleanup.
 if(-not (Test-Path -LiteralPath $Path -PathType Leaf)){return $null}
 try{$value=Read-CheckedJson $Path}
 catch{
  $cause=$_.Exception.GetBaseException()
  if($cause -is [System.Text.Json.JsonException] -or $cause -is [System.IO.IOException]){return $null}
  throw
 }
 $observedStart=[Guid]::Empty
 if($value.Contract -cne 'FinancialLifecycleOwnerEvidence.v1' -or
    $value.Completed -isnot [bool] -or $value.SafeInfrastructureStop -isnot [bool] -or
    $value.DevelopmentStarted -isnot [bool] -or
    ($value.Completed -and ($value.Retired -isnot [bool] -or $value.Retired -ne $false -or
      $value.Joined -isnot [bool] -or $value.Joined -ne $true -or $value.State.Current.Phase -cne 'Terminal')) -or
    $value.SafeInfrastructureStop -ne $false -or
    $value.DevelopmentStarted -ne $false -or $value.Failure -isnot [string] -or
    [string]::IsNullOrWhiteSpace($value.Failure) -or $ExpectedStartOperationId -eq [Guid]::Empty -or
    -not [Guid]::TryParse([string]$value.State.Current.StartOperationId,[ref]$observedStart) -or
    $observedStart -ne $ExpectedStartOperationId){return $null}
 return [pscustomobject]@{OriginalEvidence=$Path;OriginalFailure=$value.Failure;ResourcesRetained=$true;JoinProven=$false}
}
function Require-B4MorningBullLifecycleCase($Case,$Infrastructure,$AllPins){
 if($Case.profile -cne 'ApplicationLifecycle'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.MORNING_BULL_PROFIT_ONLY'}
 if($Case.caseId -ceq 'SP12.MorningBull.Profit.ApplicationLifecycle.v2'){return}
 if($Case.caseId -cne 'B4.MorningBull.SelectedDual.Profit.v1'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.MORNING_BULL_PROFIT_ONLY'}
 $bull=@($Case.snapshots|Where-Object {$_.identity.strategyCode -ceq 'MorningBull'})
 if(@($Case.snapshots).Count -ne 4 -or $bull.Count -ne 1 -or @($Case.assertions).Count -ne 0){throw 'FINANCIAL.LIFECYCLE.WRAPPER.SELECTED_CASE_SHAPE_REQUIRED'}
 $recipe=$bull[0].extensions.'ES.Daily.ResolvedProtectionConstruction.v1'
 if($recipe.type -cne 'Map' -or $recipe.value.schema.value -cne 'ES.Daily.ProtectionConstruction.v2' -or $recipe.value.strategyCode.value -cne 'MorningBull' -or $recipe.value.exitPolicyVersion.value -cne 'MorningBull.DualExtension.EntryFrozenAtr.FullExtremeField.v1' -or $recipe.value.declaredRoundTripCostUsd.type -cne 'Decimal' -or $recipe.value.declaredRoundTripCostUsd.value -cne '2' -or $recipe.value.costModelId.value -cne 'SyntheticControlled.RoundTripCommission2.NoSlippage.v1' -or $recipe.value.costPriceBasis.value -cne 'ActualFillPerOneES' -or $recipe.value.suppliesExecutionReadiness.value -ne $false){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_SELECTED_RECIPE_REQUIRED'}
 Require-Pin $Infrastructure.StaticInputs
 if(@($AllPins|Where-Object {Same-Pin $_ $Infrastructure.StaticInputs}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.SELECTED_STATIC_PIN_REQUIRED'}
 $static=Read-CheckedJson $Infrastructure.StaticInputs.Path;$seed=$static.SelectedExitAtrSeed
 $raw=@($Case.causalSourceManifests|Where-Object {$_.id -ceq 'Raw.DBN'});$bars=@($Case.causalSourceManifests|Where-Object {$_.id -ceq 'completed-five-minute-bars.msgpack'})
 if(-not $seed -or $raw.Count -ne 1 -or $bars.Count -ne 1 -or $seed.OriginalSourceSha256 -cne $raw[0].contentSha256 -or $seed.CompletedBars.Sha256 -cne $bars[0].contentSha256 -or $seed.AvailableByNs -le 0){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_SELECTED_SEED_SOURCE_REQUIRED'}
 Require-Pin $seed.CompletedBars
 if(@($AllPins|Where-Object {Same-Pin $_ $seed.CompletedBars}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.SELECTED_SEED_PIN_REQUIRED'}
}
function Get-ProfitLifecycleCaseSpec([string]$CaseId){
 switch -CaseSensitive ($CaseId){
  'B4.MorningBull.SelectedDual.Profit.v1' {return [pscustomobject]@{CaseId=$CaseId;Target='MorningBull';Role='MorningBullProfit.FirstFinancialLifecycle';Schema='ES.Daily.ProtectionConstruction.v2';Policy='ES.Daily.MorningBull.GuardedEntry.v1';ExitVersion='MorningBull.DualExtension.EntryFrozenAtr.FullExtremeField.v1'}}
  'B5.MorningBear.SelectedDD1750.Profit.v1' {return [pscustomobject]@{CaseId=$CaseId;Target='MorningBear';Role='MorningBearProfit.BasicFinancialLifecycle';Schema='ES.Daily.ProtectionConstruction.v2';Policy='ES.Daily.MorningBear.ATR10.Drawdown2000.v1';ExitVersion='MorningBear.PeakMarkedDrawdown1750.PerContract.v1'}}
  'B5.AfternoonBullFade.QualifiedPressure.Profit.v1' {return [pscustomobject]@{CaseId=$CaseId;Target='AfternoonBullFade';Role='AfternoonBullFadeProfit.BasicFinancialLifecycle';Schema='ES.Daily.ProtectionConstruction.v1';Policy='ES.Daily.AfternoonBull.ExtensionFade.v1';ExitVersion=$null}}
  'B5.AfternoonBearExtension.QualifiedPressure.Profit.v1' {return [pscustomobject]@{CaseId=$CaseId;Target='AfternoonBearExtension';Role='AfternoonBearExtensionProfit.BasicFinancialLifecycle';Schema='ES.Daily.ProtectionConstruction.v1';Policy='ES.Daily.AfternoonBear.ExtensionShort.v1';ExitVersion=$null}}
  default {throw 'FINANCIAL.LIFECYCLE.WRAPPER.FINITE_PROFIT_CASE_REQUIRED'}
 }
}
function Require-ProfitLifecycleCase($Case,$Infrastructure,$AllPins,[string]$Role,[string]$CasePath){
 $spec=Get-ProfitLifecycleCaseSpec $Case.caseId
 if($Case.profile -cne 'ApplicationLifecycle' -or $Role -cne $spec.Role){throw 'FINANCIAL.LIFECYCLE.WRAPPER.CASE_ROLE_MISMATCH'}
 $expectedTargets=@('AfternoonBearExtension','AfternoonBullFade','MorningBear','MorningBull')
 $actualTargets=@($Case.snapshots|ForEach-Object {$_.identity.strategyCode}|Sort-Object)
 if(@($Case.snapshots).Count -ne 4 -or ($actualTargets -join '|') -cne ($expectedTargets -join '|') -or @($Case.assertions).Count -ne 0){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_FOUR_TARGET_CASE_REQUIRED'}
 if($spec.Target -ceq 'MorningBull'){Require-B4MorningBullLifecycleCase $Case $Infrastructure $AllPins;return}
 $target=@($Case.snapshots|Where-Object {$_.identity.strategyCode -ceq $spec.Target})
 $recipe=$target[0].extensions.'ES.Daily.ResolvedProtectionConstruction.v1'
 if($recipe.type -cne 'Map' -or $recipe.value.schema.value -cne $spec.Schema -or $recipe.value.strategyCode.value -cne $spec.Target -or $recipe.value.policyId.value -cne $spec.Policy -or $recipe.value.provenanceKind.value -cne 'CodeOwned' -or $recipe.value.scope.value -cne 'OrderConstructionOnly' -or $recipe.value.suppliesExecutionReadiness.type -cne 'Boolean' -or $recipe.value.suppliesExecutionReadiness.value -isnot [bool] -or $recipe.value.suppliesExecutionReadiness.value -ne $false){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_PROFIT_RECIPE_REQUIRED'}
 foreach($name in @('schema','strategyCode','policyId','provenanceKind','scope','profileId','profilePayloadSha256','configurationSha256','implementationSha256','implementationMvid','contentHash')){if($recipe.value.$name.type -cne 'String'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.TYPED_RECIPE_FIELDS_REQUIRED'}}
 $fieldCount=@($recipe.value.PSObject.Properties).Count;$expectedCount=if($spec.Target -ceq 'MorningBear'){17}else{13}
 if($fieldCount -ne $expectedCount -or $recipe.value.contentHash.value -cnotmatch '^[a-f0-9]{64}$' -or $recipe.value.profilePayloadSha256.value -cnotmatch '^[a-f0-9]{64}$' -or $recipe.value.configurationSha256.value -cnotmatch '^[a-f0-9]{64}$' -or $recipe.value.implementationSha256.value -cnotmatch '^[a-f0-9]{64}$'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.CANONICAL_RECIPE_IDENTITY_REQUIRED'}
 if($spec.Target -ceq 'MorningBear'){
  if($recipe.value.exitPolicyVersion.value -cne $spec.ExitVersion -or $recipe.value.publishedDrawdownUsd.type -cne 'Decimal' -or $recipe.value.publishedDrawdownUsd.value -cne '1750' -or $recipe.value.declaredRoundTripCostUsd.type -cne 'Null' -or $recipe.value.costModelId.type -cne 'Null' -or $recipe.value.costPriceBasis.type -cne 'Null'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_BEAR_1750_RECIPE_REQUIRED'}
 }else{
  if($null -ne $recipe.value.PSObject.Properties['exitPolicyVersion'] -or $recipe.value.publishedDrawdownUsd.type -cne 'Null'){throw 'FINANCIAL.LIFECYCLE.WRAPPER.LEGACY_AFTERNOON_RECIPE_REQUIRED'}
 }
 Require-Pin $Infrastructure.StaticInputs
 if(@($AllPins|Where-Object {Same-Pin $_ $Infrastructure.StaticInputs}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.STATIC_PIN_REQUIRED'}
 $raw=@($Case.causalSourceManifests|Where-Object {$_.id -ceq 'Raw.DBN'})
 if($raw.Count -ne 1 -or $raw[0].contentSha256 -cnotmatch '^[a-f0-9]{64}$' -or [string]::IsNullOrWhiteSpace($raw[0].locator) -or [IO.Path]::IsPathRooted($raw[0].locator) -or @($raw[0].locator -split '[\\/]'|Where-Object {$_ -in @('.','..')}).Count){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_RAW_SOURCE_REQUIRED'}
 $rawPath=[IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $CasePath) $raw[0].locator))
 $rawPin=@($AllPins|Where-Object {[IO.Path]::GetFullPath($_.Path) -ceq $rawPath -and $_.Sha256 -ceq $raw[0].contentSha256})
 if($rawPin.Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.RAW_SOURCE_CLOSED_PIN_REQUIRED'};Require-Pin $rawPin[0]
 $static=Read-CheckedJson $Infrastructure.StaticInputs.Path
 if($static.SelectedExitAtrSeed){$seed=$static.SelectedExitAtrSeed;Require-Pin $seed.CompletedBars;if($seed.OriginalSourceSha256 -cne $raw[0].contentSha256 -or @($AllPins|Where-Object {Same-Pin $_ $seed.CompletedBars}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OPTIONAL_SEED_SOURCE_PIN_REQUIRED'}}
}
function Require-B4DParent([string]$DeclaredParent){
 if(-not [IO.Path]::IsPathFullyQualified($DeclaredParent) -or @($DeclaredParent -split '[\\/]' | Where-Object {$_ -in @('.','..')}).Count){throw 'B4.DROOT.EXACT_NAMED_PARENT_REQUIRED'}
 $parent=[IO.Path]::GetFullPath($DeclaredParent).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
 if(-not $parent.Equals('D:\IFM\Backtesting\B3-Control',[StringComparison]::OrdinalIgnoreCase)){throw 'B4.DROOT.EXACT_NAMED_PARENT_REQUIRED'}
 for($part=$parent;$part;$part=[IO.Path]::GetDirectoryName($part)){
  if(Test-Path -LiteralPath $part){$item=Get-Item -LiteralPath $part -Force;if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or -not $item.PSIsContainer){throw 'B4.DROOT.LINK_OR_NON_DIRECTORY_FORBIDDEN'}}
 }
 return $parent
}
$gatePath=[IO.Path]::GetFullPath($Admission,$repo)
if((Get-Item -LiteralPath $gatePath).Length -gt 1048576 -or (Get-FileHash -LiteralPath $gatePath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $AdmissionSha256){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_ROOT_REVIEW_REQUIRED'}
$gate=Read-CheckedJson $gatePath
if($gate.Version -ne 1 -or $gate.Contract -cne 'FinancialLifecycleRootLaunch.v1' -or $gate.RootAdmitted -ne $true -or $gate.DevelopmentAllowed -ne $false -or $gate.LiveBrokerAllowed -ne $false -or $gate.StrategyEvaluationAllowed -ne $true -or $gate.OrderSubmissionAllowed -ne $true -or $gate.LifecycleAllowed -ne $true -or $gate.StandingLifecycleStopReleased -ne $true -or $gate.Role -cnotin @('MorningBullProfit.FirstFinancialLifecycle','MorningBearProfit.BasicFinancialLifecycle','AfternoonBullFadeProfit.BasicFinancialLifecycle','AfternoonBearExtensionProfit.BasicFinancialLifecycle')){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXPLICIT_RELEASED_LIFECYCLE_ADMISSION_REQUIRED'}
$criticalPins=@($gate.OwnerAdmissionTemplate,$gate.PrivateRootRecipe,$gate.ParentPackage,$gate.ChildPackage,$gate.Profile,$gate.Case,$gate.EffectPolicy,$gate.OwnerExecutable,$gate.Wrapper,$gate.PostgresInitializer,$gate.ConsoleHelper,$gate.Resources,$gate.IndependentOracle,$gate.ResultVerifier)+@($gate.FinancialFundingOracle|Where-Object {$_})
$allPins=@($criticalPins+@($gate.Pins)|Sort-Object -Property Path -Unique)
foreach($pin in $allPins){Require-Pin $pin}
$prototype=Read-CheckedJson $gate.OwnerAdmissionTemplate.Path
$recipe=Read-CheckedJson $gate.PrivateRootRecipe.Path
$startId=[Guid]::Parse($gate.StartOperationId)
if($startId -eq [Guid]::Empty -or $prototype.Version -ne 1 -or $prototype.Contract -cne 'FinancialLifecycleOwnerAdmission.v1' -or $prototype.FinancialLifecycleAuthorized -ne $true -or $prototype.SingleAttemptOnly -ne $true -or [Guid]::Parse($prototype.StartOperationId) -ne $startId -or $null -eq $prototype.PSObject.Properties['OwnerConfiguration'] -or $null -ne $prototype.OwnerConfiguration){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXPLICIT_SINGLE_ATTEMPT_TEMPLATE_REQUIRED'}
foreach($pair in @(@($prototype.OwnerPackage,$gate.ParentPackage),@($prototype.ChildPackage,$gate.ChildPackage),@($prototype.Profile,$gate.Profile),@($prototype.Case,$gate.Case),@($prototype.EffectPolicy,$gate.EffectPolicy))){if(-not (Same-Pin $pair[0] $pair[1])){throw 'FINANCIAL.LIFECYCLE.WRAPPER.TEMPLATE_SCOPE_CHANGED'}}
Require-Pin $prototype.InfrastructureAdmission
if(@($allPins|Where-Object{Same-Pin $_ $prototype.InfrastructureAdmission}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.INFRASTRUCTURE_PIN_NOT_IN_CLOSED_ROSTER'}
$infrastructure=Read-CheckedJson $prototype.InfrastructureAdmission.Path
if($infrastructure.Contract -cne 'FinancialPretradeOwnerAdmission.v1' -or $infrastructure.Version -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_INFRASTRUCTURE_INPUT_REQUIRED'}
foreach($pair in @(@($infrastructure.OwnerPackage,$gate.ParentPackage),@($infrastructure.ChildPackage,$gate.ChildPackage),@($infrastructure.Profile,$gate.Profile),@($infrastructure.Case,$gate.Case),@($infrastructure.EffectPolicy,$gate.EffectPolicy))){if(-not (Same-Pin $pair[0] $pair[1])){throw 'FINANCIAL.LIFECYCLE.WRAPPER.INFRASTRUCTURE_SCOPE_CHANGED'}}
$privateComponentParent=Require-B4DParent $gate.PrivateComponentParentRoot
$expectedRoot=Join-Path $privateComponentParent ('financial-lifecycle-'+$startId.ToString('N'))
if(@($recipe.ComponentRoot -split '[\\/]'|Where-Object {$_ -in @('.','..')}).Count){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_REVIEWED_FRESH_ROOT_RECIPE_REQUIRED'}
if($recipe.Version -ne 1 -or $recipe.Contract -cne 'FinancialLifecyclePrivateRootRecipe.v1' -or $recipe.OwnerConfigurationBinding -cne 'ExactPrivateInitializerOwnerFilePin.v1' -or -not [IO.Path]::IsPathFullyQualified($recipe.ComponentRoot) -or [IO.Path]::GetFullPath($recipe.ComponentRoot) -cne $expectedRoot){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_REVIEWED_FRESH_ROOT_RECIPE_REQUIRED'}
$case=Read-CheckedJson $gate.Case.Path
Require-ProfitLifecycleCase $case $infrastructure $allPins $gate.Role $gate.Case.Path
$parent=Read-CheckedJson $gate.ParentPackage.Path
$child=Read-CheckedJson $gate.ChildPackage.Path
if(@($parent.Files|Where-Object{Same-Pin $_ $gate.OwnerExecutable}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_SEALED_PARENT_ASSETS_REQUIRED'}
foreach($member in @($parent.Files)+@($child.Files)){if(@($allPins|Where-Object{Same-Pin $_ $member}).Count -ne 1){throw 'FINANCIAL.LIFECYCLE.WRAPPER.COMPLETE_PACKAGE_ROSTER_REQUIRED'}}
foreach($module in @('SnapshotFinancialLifecycleLaunch','SnapshotFinancialLifecycleOwner')){if(-not $parent.AssemblySelection.$module){throw 'FINANCIAL.LIFECYCLE.WRAPPER.REQUIRED_LIFECYCLE_MODULE_MISSING'}}
if(-not $child.AssemblySelection.SnapshotFinancialLifecycleLaunch){throw 'FINANCIAL.LIFECYCLE.WRAPPER.REQUIRED_CHILD_DISPATCH_MISSING'}
if([IO.Path]::GetFullPath($gate.Wrapper.Path) -cne $PSCommandPath -or [IO.Path]::GetFullPath($gate.PostgresInitializer.Path) -cne (Join-Path $PSScriptRoot 'Invoke-FinancialLifecyclePostgres-v1-D.ps1')){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_HELPERS_REQUIRED'}
if([IO.Path]::GetFullPath($gate.ResultVerifier.Path) -cne (Join-Path $PSScriptRoot 'Test-EsDailyProfitLifecycleResult-v1.ps1')){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_EXTERNAL_VERIFIER_REQUIRED'}
$pgPort=[int]$gate.PrivatePostgresPort;$natsPort=[int]$gate.PrivateNatsPort
if($pgPort -ne 16432 -or $natsPort -ne 15222){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXACT_PRIVATE_PORTS_REQUIRED'}
$natsUri=[Uri]$infrastructure.NatsUrl
if($natsUri.Scheme -cne 'nats' -or $natsUri.Host -cne '127.0.0.1' -or $natsUri.Port -ne $natsPort -or $natsUri.UserInfo -or $natsUri.Query -or $natsUri.Fragment -or $natsUri.AbsolutePath -notin @('','/')){throw 'FINANCIAL.LIFECYCLE.WRAPPER.NATS_ADMISSION_PORT_MISMATCH'}
if(@($gate.Pins).Count -lt 1 -or @($gate.Pins).Count -gt 4096 -or (@($gate.Pins|ForEach-Object Bytes)|Measure-Object -Sum).Sum -gt 4294967296){throw 'FINANCIAL.LIFECYCLE.WRAPPER.CLOSED_PACKAGE_BOUND'}
$resource=Get-Content -LiteralPath $gate.Resources.Path -Raw|ConvertFrom-Json
if($resource.totalAttemptPhysicalSeconds -ne 1800 -or $resource.cleanupReservePhysicalSeconds -ne 60 -or $resource.limits.processMemoryBytes -ne 4294967296){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ORIGINAL_FINITE_BUDGET_REQUIRED'}
if(-not $Execute){[ordered]@{ValidatedOnly=$true;InfrastructureStarted=$false;LifecycleExecuted=$false;Pins=@($gate.Pins).Count}|ConvertTo-Json;return}
if(Test-Path -LiteralPath $expectedRoot){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXISTING_ATTEMPT_WILL_NOT_BE_REUSED'}
if(Get-NetTCPConnection -State Listen -LocalPort $pgPort,$natsPort -ErrorAction SilentlyContinue){throw 'FINANCIAL.LIFECYCLE.WRAPPER.EXISTING_SERVICES_WILL_NOT_BE_REUSED'}
$root=[IO.Path]::GetFullPath($recipe.ComponentRoot)
$ownerFile=Join-Path $root 'postgres-owner.json';$evidence=Join-Path $root 'financial-lifecycle-owner-execution.json'
$process=$null;$identity=$null;$captures=@();$held=[Collections.Generic.List[IO.FileStream]]::new();$failure=$null;$exitCode=$null;$stopRequested=$false;$cleanupFailures=@();$ownerEvidence=$null;$assertionResult=$null;$assertionPin=$null;$assertionPath=$null;$safe=$false;$entered=[DateTime]::UtcNow;$timer=[Diagnostics.Stopwatch]::StartNew()
try{
 foreach($pin in $allPins){$held.Add([IO.File]::Open($pin.Path,'Open','Read','Read'))}
 if(-not('Ifm.Sp12RootConsoleV2.Capture'-as[type])){Add-Type -Path $gate.ConsoleHelper.Path}
 & $gate.PostgresInitializer.Path -Action Start -ComponentRoot $root -Port $pgPort|Out-Null
 $ownerPin=[ordered]@{Path=$ownerFile;Bytes=(Get-Item -LiteralPath $ownerFile).Length;Sha256=(Get-FileHash -LiteralPath $ownerFile -Algorithm SHA256).Hash.ToLowerInvariant()}
 $runtimeAdmission=$prototype.PSObject.Copy();$runtimeAdmission.OwnerConfiguration=$ownerPin
 $runtimeAdmissionPath=Join-Path $root 'financial-lifecycle-runtime-admission.json'
 $admissionBytes=[Text.UTF8Encoding]::new($false).GetBytes(($runtimeAdmission|ConvertTo-Json -Depth 16 -Compress));$file=[IO.File]::Open($runtimeAdmissionPath,'CreateNew','Write','None');try{$file.Write($admissionBytes);$file.Flush($true)}finally{$file.Dispose()}
 $runtimeAdmissionHash=(Get-FileHash -LiteralPath $runtimeAdmissionPath -Algorithm SHA256).Hash.ToLowerInvariant()
 $start=[Diagnostics.ProcessStartInfo]::new($gate.OwnerExecutable.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WorkingDirectory=Split-Path -Parent $gate.OwnerExecutable.Path;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($arg in @('--lifecycle',$runtimeAdmissionPath,$runtimeAdmissionHash,$ownerFile,$evidence)){$start.ArgumentList.Add($arg)}
 foreach($key in @($start.Environment.Keys)){if($key -notin @('SystemRoot','WINDIR','PATH','COMSPEC','PROCESSOR_ARCHITECTURE','NUMBER_OF_PROCESSORS')){$null=$start.Environment.Remove($key)}}
 $start.Environment['TEMP']=Join-Path $root 'runtime-temp';$start.Environment['TMP']=$start.Environment['TEMP'];$null=[IO.Directory]::CreateDirectory($start.Environment['TEMP'])
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start;if(-not $process.Start()){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_START_FAILED'}
 $budget=[Ifm.Sp12RootConsoleV2.CaptureBudget]::new(1048576)
 $captures=@([Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardOutput.BaseStream,(Join-Path $root 'owner.stdout.bin'),$budget),[Ifm.Sp12RootConsoleV2.Capture]::new($process.StandardError.BaseStream,(Join-Path $root 'owner.stderr.bin'),$budget))
 $identity=Get-ObservedOwnerIdentity -Observe { $process.Refresh();[pscustomobject]@{Exited=$process.HasExited;ProcessId=$process.Id;StartedUtcTicks=$process.StartTime.ToUniversalTime().Ticks;Image=if($process.HasExited){$null}else{$process.MainModule.FileName}} } -RemainingSeconds { ($resource.totalAttemptPhysicalSeconds+$resource.cleanupReservePhysicalSeconds+60)-$timer.Elapsed.TotalSeconds } -ExpectedProcessId $process.Id -ExpectedStartedUtcTicks $process.StartTime.ToUniversalTime().Ticks -ExpectedImage $gate.OwnerExecutable.Path -ExpectedSha256 $gate.OwnerExecutable.Sha256
 while(-not $process.WaitForExit(100)){
  if($null -ne (Read-ReportedRetainedOwnerFailure -Path $evidence -ExpectedStartOperationId $startId)){
   throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_REPORTED_FAILURE_RESOURCES_RETAINED'
  }
  if(-not $stopRequested -and ($timer.Elapsed.TotalSeconds -ge $resource.totalAttemptPhysicalSeconds -or $budget.Overflow -or @($captures|Where-Object {$_.Completion.IsCompletedSuccessfully -and $_.Completion.Result.FailureCategory}).Count)){
   [IO.File]::WriteAllText((Join-Path $root 'normal-owner-stop.request'),'Root finite physical or console bound reached');$stopRequested=$true
  }
  if($timer.Elapsed.TotalSeconds -ge ($resource.totalAttemptPhysicalSeconds+$resource.cleanupReservePhysicalSeconds+60)){throw 'FINANCIAL.LIFECYCLE.WRAPPER.OWNER_NOT_JOINED_RESOURCES_RETAINED'}
 }
 $exitCode=$process.ExitCode
 if(Test-Path -LiteralPath $evidence){$ownerEvidence=Get-Content -LiteralPath $evidence -Raw|ConvertFrom-Json}
 if($exitCode -ne 0){throw ('FINANCIAL.LIFECYCLE.WRAPPER.OWNER_NONZERO_EXIT: '+$exitCode)}
 if($ownerEvidence.Contract -cne 'FinancialLifecycleOwnerEvidence.v1' -or $ownerEvidence.Completed -ne $true -or $ownerEvidence.Retired -ne $true -or $ownerEvidence.Joined -ne $true -or $ownerEvidence.FinancialReconciled -ne $true -or $ownerEvidence.FinancialLifecycleExecuted -ne $true){throw 'FINANCIAL.LIFECYCLE.WRAPPER.ACTUAL_FINANCIAL_RESULT_REQUIRED'}
 if($ownerEvidence.SafeInfrastructureStop -ne $true){throw 'FINANCIAL.LIFECYCLE.WRAPPER.AUTHENTICATED_WRITER_JOIN_REQUIRED'}
 foreach($pin in @($gate.Case,$gate.IndependentOracle,$gate.ResultVerifier)+@($gate.FinancialFundingOracle|Where-Object {$_})){Require-Pin $pin}
 $assertionPath=Join-Path $root 'independent-lifecycle-assertions.json'
 $verifyArguments=@{Root=$root;OwnerEvidence=$evidence;Oracle=$gate.IndependentOracle.Path;Output=$assertionPath;CaseFile=$gate.Case.Path;CaseSha256=$gate.Case.Sha256};if($gate.FinancialFundingOracle){$verifyArguments.FundingOracle=$gate.FinancialFundingOracle.Path}
 $assertionResult=(& $gate.ResultVerifier.Path @verifyArguments)|ConvertFrom-Json
 if($assertionResult.Passed -ne $true){throw 'FINANCIAL.LIFECYCLE.WRAPPER.INDEPENDENT_ASSERTIONS_REQUIRED'}
}catch{$failure=$_.Exception.Message}
finally{
 $joined=$null -eq $process -or $process.HasExited
 $console=Join-Consoles $captures
 if($console.Failure -and -not $failure){$failure=$console.Failure}
 if(-not $ownerEvidence -and (Test-Path -LiteralPath $evidence)){try{$ownerEvidence=Get-Content -LiteralPath $evidence -Raw|ConvertFrom-Json}catch{}}
 $safe=$joined -and $console.Joined -and (($null -eq $process) -or $ownerEvidence.SafeInfrastructureStop -eq $true)
 try{
  if(-not $safe){throw 'FINANCIAL.LIFECYCLE.WRAPPER.UNPROVEN_WRITER_JOIN_PRIVATE_RESOURCES_RETAINED'}
  if(Get-NetTCPConnection -State Listen -LocalPort $natsPort -ErrorAction SilentlyContinue){throw 'FINANCIAL.LIFECYCLE.WRAPPER.NATS_NOT_JOINED'}
  if(Test-Path -LiteralPath $ownerFile){& $gate.PostgresInitializer.Path -Action Stop -ComponentRoot $root -Port $pgPort|Out-Null}
  elseif(Test-Path -LiteralPath (Join-Path $root 'postgres/data/postmaster.pid')){throw 'FINANCIAL.LIFECYCLE.WRAPPER.PARTIAL_INITIALIZATION_REQUIRES_OWNED_RECOVERY'}
 }catch{$cleanupFailures+=$_.Exception.Message}
 if($assertionPath -and (Test-Path -LiteralPath $assertionPath)){$assertionPin=[ordered]@{Path=$assertionPath;Bytes=(Get-Item -LiteralPath $assertionPath).Length;Sha256=(Get-FileHash -LiteralPath $assertionPath -Algorithm SHA256).Hash.ToLowerInvariant()};if(-not $assertionResult){try{$assertionResult=Read-CheckedJson $assertionPath}catch{}}}
 if(Test-Path -LiteralPath $root){[ordered]@{Contract='FinancialLifecycleRootInvocation.v1';Admission=$gatePath;AdmissionSha256=$AdmissionSha256;Root=$root;Owner=$identity;OwnerJoined=$joined;ExitCode=$exitCode;ConsoleJoined=$console.Joined;ConsoleFailure=$console.Failure;ConsoleEvidence=$console.Evidence;SafeInfrastructureStop=$safe;UncertainResourcesRetained=((-not $safe) -or $cleanupFailures.Count -gt 0);Failure=$failure;CleanupFailures=@($cleanupFailures);StopRequested=$stopRequested;Evidence=$evidence;PhysicalSeconds=$timer.Elapsed.TotalSeconds;DevelopmentStarted=$false;StrategyEvaluated=$ownerEvidence.FinancialLifecycleExecuted;FinancialLifecycleExecuted=$ownerEvidence.FinancialLifecycleExecuted;IndependentAssertions=$assertionPin;IndependentAssertionsPassed=($assertionResult.Passed -eq $true);HappyLifecycleQualified=($assertionResult.Passed -eq $true -and -not $failure -and $safe -and $cleanupFailures.Count -eq 0)}|ConvertTo-Json -Depth 10|Set-Content -LiteralPath (Join-Path $root 'root-invocation.json')}
 if($process -and $joined){$process.Dispose()};foreach($file in $held){$file.Dispose()}
}
if($failure -or $cleanupFailures.Count){throw ('Financial lifecycle invocation failed; evidence retained at '+$root+'; '+$failure+'; '+($cleanupFailures -join ', '))}
Get-Content -LiteralPath $evidence -Raw

