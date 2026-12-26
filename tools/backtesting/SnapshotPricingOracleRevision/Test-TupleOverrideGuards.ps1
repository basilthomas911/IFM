param([string]$OutputRoot)
$ErrorActionPreference='Stop';$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if(-not$OutputRoot){$OutputRoot=Join-Path $repo ('.artifacts/sp10/tuple-override-guards/'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'))}
if(Test-Path -LiteralPath $OutputRoot){throw 'TEST.NEW_OUTPUT_REQUIRED'};$null=New-Item -ItemType Directory -Path $OutputRoot
$wrapper=Join-Path $repo 'tools/backtesting/Invoke-SP10OfflineBatchVerification.OracleRevision.ps1';$ast=[Management.Automation.Language.Parser]::ParseFile($wrapper,[ref]$null,[ref]$null)
foreach($name in @('NoLinks','Within','Pin','Verify','ReadJson','SourceIndex')){$f=@($ast.FindAll({param($n)$n-is[Management.Automation.Language.FunctionDefinitionAst]},$false)|Where-Object Name -CEQ $name);if($f.Count-ne1){throw 'TEST.FUNCTION_MISSING'};. ([ScriptBlock]::Create($f[0].Extent.Text))}
. (Join-Path $PSScriptRoot '../SnapshotRegimeTupleOracleOverride.ps1')
$sealed=Join-Path $repo '.artifacts/sp10/regime-boundary-oracle-supplement-v1/20261220T004359461814Z';$results=[Collections.Generic.List[object]]::new()
function SaveTest($path,$value){[IO.File]::WriteAllText($path,($value|ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false));return Pin $path 16777216}
function Check($name,$expected,[scriptblock]$edit){
 $dir=Join-Path $OutputRoot $name;$null=New-Item -ItemType Directory -Path $dir;$r=ReadJson (Join-Path $sealed 'tuple-oracle-override.json');$original=SourceIndex $r.OriginalSourceReceipt.Path $r.OriginalSourceReceipt.Sha256 'IFM.SP10.ImmutableSyntheticMatrixCaseReceipt.v1'
 & $edit $r $dir $original;$p=SaveTest (Join-Path $dir 'override.json') $r
 try{$actual=ReadReviewedRegimeTupleOverride $p.Path $p.Sha256 $original;if($expected){throw "TEST.EXPECTED_REJECTION.$expected"};$results.Add(@{Name=$name;Passed=$true;Observed='Accepted';Cases=$actual.ByCase.Count})}
 catch{if(-not$expected-or$_.Exception.Message-cne$expected){throw};$results.Add(@{Name=$name;Passed=$true;Observed=$_.Exception.Message})}
}
Check 'positive-reviewed-original' '' {}
Check 'source-root' 'TUPLE.SCOPE' {param($r)$r.SourceRoot=Split-Path -Parent $r.SourceRoot}
Check 'source-receipt' 'TUPLE.SOURCE_SUBJECT' {param($r)$r.OriginalSourceReceipt=$r.IndependentDerivation}
Check 'index-subject' 'TUPLE.INDEX_SUBJECT' {param($r)$r.OriginalExpectedIndex=$r.OriginalExpected}
Check 'wrong-case' 'TUPLE.SCOPE' {param($r)$r.CaseSha256='0'*64}
Check 'case-pin' 'TUPLE.CASE_SUBJECT' {param($r)$r.CasePin=$r.OriginalExpected}
Check 'expected-subject' 'TUPLE.EXPECTED_SUBJECT' {param($r)$r.OriginalExpected=$r.RevisedExpected}
Check 'duplicate-path' 'TUPLE.EXACT_LITERAL_CHANGES_REQUIRED' {param($r)$r.AllowedChanges=@($r.AllowedChanges[0],$r.AllowedChanges[0])}
Check 'wrong-before' 'TUPLE.EXACT_LITERAL_CHANGES_REQUIRED' {param($r)$r.AllowedChanges[0].before='Eligible'}
Check 'wrong-after' 'TUPLE.EXACT_LITERAL_CHANGES_REQUIRED' {param($r)$r.AllowedChanges[0].after='Selected'}
Check 'other-stage-path' 'TUPLE.EXACT_LITERAL_CHANGES_REQUIRED' {param($r)$r.AllowedChanges[0].path='/groups/0/targets/3/operators/1/decision'}
Check 'review-not-accepted' 'TUPLE.REVIEW_SCOPE_OR_SUBJECT' {param($r,$d)$review=ReadJson $r.IndependentReview.Path;$review.Accepted=$false;$r.IndependentReview=SaveTest (Join-Path $d 'review.json') $review}
Check 'review-from-runtime' 'TUPLE.REVIEW_SCOPE_OR_SUBJECT' {param($r,$d)$review=ReadJson $r.IndependentReview.Path;$review.ObservedRuntimeRecordsRead=$true;$r.IndependentReview=SaveTest (Join-Path $d 'review.json') $review}
Check 'review-string-boolean' 'TUPLE.REVIEW_BOOLEAN_TYPE' {param($r,$d)$review=ReadJson $r.IndependentReview.Path;$review.Accepted='true';$r.IndependentReview=SaveTest (Join-Path $d 'review.json') $review}
function MutateExpected($r,$d,[scriptblock]$change){$new=ReadJson $r.RevisedExpected.Path;& $change $new;$r.OracleRoot=$d;$r.RevisedExpected=SaveTest (Join-Path $d 'expected.json') $new;$review=ReadJson $r.IndependentReview.Path;$review.RevisedExpectedSha256=$r.RevisedExpected.Sha256;$r.IndependentReview=SaveTest (Join-Path $d 'review.json') $review}
Check 'unlisted-other-tuple' 'TUPLE.UNLISTED_EXPECTATION_CHANGE' {param($r,$d)MutateExpected $r $d {param($v)$v.groups[0].targets[0].operators[0].decision='Eligible'}}
Check 'execution-status' 'TUPLE.UNLISTED_EXPECTATION_CHANGE' {param($r,$d)MutateExpected $r $d {param($v)$v.groups[0].targets[3].operators[0].executionStatus='Failed'}}
Check 'group-outcome' 'TUPLE.UNLISTED_EXPECTATION_CHANGE' {param($r,$d)MutateExpected $r $d {param($v)$v.groups[0].resolution.outcomeCode='ES_DAILY.APPROVED'}}
Check 'economic-scope' 'TUPLE.UNLISTED_EXPECTATION_CHANGE' {param($r,$d)MutateExpected $r $d {param($v)$v.scope='Changed undeclared input'}}
$report=[ordered]@{Schema='IFM.SP10.RegimeTupleOverrideGuardTests.v1';Passed=$results.Count;Failed=0;Helper=(Pin (Join-Path $PSScriptRoot '../SnapshotRegimeTupleOracleOverride.ps1'));Wrapper=(Pin $wrapper);TestSource=(Pin $PSCommandPath);ImmutableSupplementRoot=$sealed;Results=$results.ToArray();ApplicationInvoked=$false;DatabaseOpened=$false;StrategyEvaluations=0;FixtureReviewMutations='Synthetic guard negatives only; never independent review acceptance'}
$p=SaveTest (Join-Path $OutputRoot 'qualification.json') $report;$p|ConvertTo-Json
