param([string]$OutputRoot)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if(-not$OutputRoot){$OutputRoot=Join-Path $repo ('.artifacts/sp10/oracle-override-guards/'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'))}
if(Test-Path -LiteralPath $OutputRoot){throw 'TEST.NEW_OUTPUT_REQUIRED'}
$null=New-Item -ItemType Directory -Path $OutputRoot
$wrapper=Join-Path $repo 'tools/backtesting/Invoke-SP10OfflineBatchVerification.OracleRevision.ps1'
$ast=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$null)
foreach($name in @('NoLinks','Within','Pin','Verify','ReadJson','SourceIndex')){
 $definition=@($ast.FindAll({param($n)$n-is[Management.Automation.Language.FunctionDefinitionAst]},$false)|Where-Object Name -CEQ $name)
 if($definition.Count-ne1){throw "TEST.FUNCTION_MISSING.$name"}
 . ([ScriptBlock]::Create($definition[0].Extent.Text))
}
. (Join-Path $PSScriptRoot '../SnapshotPricingOracleOverride.ps1')
$sealed=Join-Path $repo '.artifacts/sp10/pricing-oracle-supplement-v1/20261219T233444539766Z'
$results=[Collections.Generic.List[object]]::new()
function SaveTest([string]$path,$value){[IO.File]::WriteAllText($path,($value|ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false));return Pin $path 16777216}
function Original([string]$family){$p=ReadJson (Join-Path $sealed "$family/oracle-override.json");return SourceIndex $p.OriginalSourceReceipt.Path $p.OriginalSourceReceipt.Sha256 $(if($family-ceq'matrix12'){'IFM.SP10.ImmutableSyntheticMatrixCaseReceipt.v1'}else{'IFM.SP10.ImmutableAFBearWindowSupplementReceipt.v1'})}
function Check([string]$name,[string]$expected,[scriptblock]$edit,[string]$family='matrix12'){
 $dir=Join-Path $OutputRoot $name;$null=New-Item -ItemType Directory -Path $dir
 $r=ReadJson (Join-Path $sealed "$family/oracle-override.json");$original=Original $family
 & $edit $r $dir $original
 $p=SaveTest (Join-Path $dir 'override.json') $r
 try{$actual=ReadReviewedPricingOracleOverride $p.Path $p.Sha256 $original;if($expected){throw "TEST.EXPECTED_REJECTION.$expected"};$results.Add(@{Name=$name;Passed=$true;Observed='Accepted';Cases=$actual.ByCase.Count})}
 catch{if(-not$expected-or$_.Exception.Message-cne$expected){throw};$results.Add(@{Name=$name;Passed=$true;Observed=$_.Exception.Message})}
}
Check 'positive-matrix' '' {} 'matrix12'
Check 'positive-afbear' '' {} 'afbear3'
Check 'source-mismatch' 'ORACLE.OVERRIDE_SCOPE' {param($r)$r.SourceRoot=Split-Path -Parent $r.SourceRoot}
Check 'source-receipt-mismatch' 'ORACLE.ORIGINAL_SOURCE_SUBJECT' {param($r)$r.OriginalSourceReceipt=$r.IndependentDerivation}
Check 'index-mismatch' 'ORACLE.ORIGINAL_INDEX_PATH' {param($r)$r.OriginalExpectedIndex=$r.ExpectedIndex}
Check 'case-mismatch' 'ORACLE.CASE_ROSTER_OR_DUPLICATE' {param($r)$r.Overrides[0].CaseSha256='0'*64}
Check 'raw-case-subject-mismatch' 'ORACLE.RAW_CASE_NOT_ORIGINAL' {param($r,$d,$o)$o.Source.Files[0].Sha256='0'*64;$first=$r.Overrides[0];$relative=[IO.Path]::GetRelativePath($o.Source.Root,(Join-Path (Split-Path -Parent $first.OriginalExpected.Path) 'case.json'));@($o.Source.Files|Where-Object {$_.Path.Replace([char]'/',[IO.Path]::DirectorySeparatorChar)-ceq$relative})[0].Sha256='0'*64}
Check 'duplicate-price-path' 'ORACLE.DUPLICATE_CHANGE_PATH' {param($r)$item=@($r.Overrides|Where-Object {$_.AllowedChanges.Count-gt0})[0];$item.AllowedChanges=@($item.AllowedChanges[0],$item.AllowedChanges[0])}
Check 'wrong-before' 'ORACLE.CHANGE_BEFORE_CONFLICT' {param($r)$item=@($r.Overrides|Where-Object {$_.AllowedChanges.Count-gt0})[0];$item.AllowedChanges[0].before=123.25}
Check 'non-price-path' 'ORACLE.UNSUPPORTED_CHANGE_PATH' {param($r)$item=@($r.Overrides|Where-Object {$_.AllowedChanges.Count-gt0})[0];$item.AllowedChanges[0].path='/groups/0/groupId'}
Check 'review-not-accepted' 'ORACLE.INDEPENDENT_REVIEW_SCOPE' {param($r,$d)$review=ReadJson $r.IndependentReview.Path;$review.Accepted=$false;$r.IndependentReview=SaveTest (Join-Path $d 'review.json') $review}
Check 'review-runtime-derived' 'ORACLE.INDEPENDENT_REVIEW_SCOPE' {param($r,$d)$review=ReadJson $r.IndependentReview.Path;$review.ObservedRuntimeRecordsRead=$true;$r.IndependentReview=SaveTest (Join-Path $d 'review.json') $review}
Check 'unlisted-nonprice-change' 'ORACLE.UNLISTED_EXPECTATION_CHANGE' {param($r,$d)
 $r.OracleRoot=$d;$index=ReadJson $r.ExpectedIndex.Path
 foreach($item in $r.Overrides){
  $expected=ReadJson $item.RevisedExpected.Path
  if($item.CaseAlias-ceq$r.Overrides[0].CaseAlias){$expected.scope='Unlisted mutation'}
  $pin=SaveTest (Join-Path $d ($item.CaseAlias+'.json')) $expected
  $item.RevisedExpected=$pin
  $entry=@($index.expected|Where-Object caseAlias -CEQ $item.CaseAlias)[0];$entry.expectedPath=$pin.Path;$entry.expectedSha256=$pin.Sha256
 }
 $r.ExpectedIndex=SaveTest (Join-Path $d 'index.json') $index
}
$receipt=[ordered]@{Schema='IFM.SP10.PricingOracleOverrideGuardTests.v1';Passed=$results.Count;Failed=0;Helper=(Pin (Join-Path $PSScriptRoot '../SnapshotPricingOracleOverride.ps1'));Wrapper=(Pin $wrapper);TestSource=(Pin $PSCommandPath);ImmutableOracleRoot=$sealed;Results=$results.ToArray();ApplicationInvoked=$false;DatabaseOpened=$false;StrategyEvaluations=0}
$pin=SaveTest (Join-Path $OutputRoot 'qualification.json') $receipt
$pin|ConvertTo-Json
