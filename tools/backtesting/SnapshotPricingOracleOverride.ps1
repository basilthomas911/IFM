# Post-run helper. Requires the bounded Pin/Verify/ReadJson/Within functions from its owning wrapper.
function ReadReviewedPricingOracleOverride([string]$path,[string]$sha,$original) {
 if([string]::IsNullOrWhiteSpace($path)-and[string]::IsNullOrWhiteSpace($sha)){return $null}
 if([string]::IsNullOrWhiteSpace($path)-or$sha-cnotmatch'^[0-9a-f]{64}$'){throw 'ORACLE.OVERRIDE_PIN_REQUIRED'}
 $receipt=Pin $path 16777216;if($receipt.Sha256-cne$sha){throw 'ORACLE.OVERRIDE_RECEIPT_PIN'}
 $r=ReadJson $receipt.Path 16777216
 if($r.Schema-cne'IFM.SP10.ImmutablePricingOracleOverride.v1'-or$r.CaseRawBytesChanged-ne$false-or[IO.Path]::GetFullPath($r.SourceRoot)-cne[IO.Path]::GetFullPath($original.Source.Root)){throw 'ORACLE.OVERRIDE_SCOPE'}
 $null=Verify $r.OriginalSourceReceipt 16777216
 if($r.OriginalSourceReceipt.Sha256-cne$original.Receipt.Sha256-or$r.OriginalSourceReceipt.Path-cne$original.Receipt.Path){throw 'ORACLE.ORIGINAL_SOURCE_SUBJECT'}
 $oldIndex=Verify $r.OriginalExpectedIndex 1048576
 if($oldIndex.Path-cne(Join-Path $original.Source.Root 'expected-index.json')){throw 'ORACLE.ORIGINAL_INDEX_PATH'}
 $newIndex=Verify $r.ExpectedIndex 1048576;$null=Within $r.OracleRoot $newIndex.Path
 $index=ReadJson $newIndex.Path 1048576
 if($index.schema-cne'IFM.SP10.MatrixExpectedIndex.v1'-or@($index.expected).Count-ne@($original.Index.expected).Count-or@($r.Overrides).Count-ne@($original.Index.expected).Count){throw 'ORACLE.OVERRIDE_ROSTER'}
 $null=Verify $r.IndependentDerivation 16777216;$null=Verify $r.IndependentReview 16777216
 $review=ReadJson $r.IndependentReview.Path 16777216
 if($review.Schema-cne'IFM.SP10.IndependentPricingOracleReview.v1'-or$review.Accepted-ne$true-or$review.ObservedRuntimeRecordsRead-ne$false-or$review.ApplicationCodeChanged-ne$false-or$review.StrategyEvaluations-ne0-or$review.DatabaseOperations-ne0-or$review.DerivationPin.Sha256-cne$r.IndependentDerivation.Sha256){throw 'ORACLE.INDEPENDENT_REVIEW_SCOPE'}
 $byCase=@{}
 foreach($item in $r.Overrides){
  $before=@($original.Index.expected|Where-Object{$_.caseAlias-ceq$item.CaseAlias-and$_.caseSha256-ceq$item.CaseSha256})
  $after=@($index.expected|Where-Object{$_.caseAlias-ceq$item.CaseAlias-and$_.caseSha256-ceq$item.CaseSha256})
  if($before.Count-ne1-or$after.Count-ne1-or$byCase.ContainsKey($item.CaseSha256)){throw 'ORACLE.CASE_ROSTER_OR_DUPLICATE'}
  $before=$before[0];$after=$after[0]
  if($item.OriginalExpectedSha256-cne$before.expectedSha256-or$item.OriginalExpected.Sha256-cne$before.expectedSha256-or$item.OriginalExpected.Path-cne$before.expectedPath-or$item.RevisedExpected.Sha256-cne$after.expectedSha256-or$item.RevisedExpected.Path-cne$after.expectedPath){throw 'ORACLE.EXPECTED_SUBJECT'}
  $old=Verify $item.OriginalExpected 1048576;$new=Verify $item.RevisedExpected 1048576;$null=Within $r.OracleRoot $new.Path
  # Case aliases are opaque; boundary supplements intentionally use shorter directory names.
  $casePath=Within $original.Source.Root (Join-Path (Split-Path -Parent $old.Path) 'case.json')
  $caseRelative=[IO.Path]::GetRelativePath($original.Source.Root,$casePath);$caseFiles=@($original.Source.Files|Where-Object{$_.Path.Replace([char]'/',[IO.Path]::DirectorySeparatorChar)-ceq$caseRelative})
  if($caseFiles.Count-ne1-or$caseFiles[0].Sha256-cne$item.CaseSha256){throw 'ORACLE.RAW_CASE_NOT_ORIGINAL'}
  $null=Verify ([ordered]@{Path=(Join-Path $original.Source.Root $caseFiles[0].Path);Bytes=$caseFiles[0].Bytes;Sha256=$caseFiles[0].Sha256}) 33554432
  $oldNode=[Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($old.Path));$newNode=[Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($new.Path))
  $changedPaths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
  foreach($change in $item.AllowedChanges){
   if(-not$changedPaths.Add($change.path)){throw 'ORACLE.DUPLICATE_CHANGE_PATH'}
   if($change.path-cnotmatch'^/prepared/(0|[1-9][0-9]*)/brokerLimit$'){throw 'ORACLE.UNSUPPORTED_CHANGE_PATH'}
   $ordinal=[int]$Matches[1];if($ordinal-ge$oldNode['prepared'].AsArray().Count){throw 'ORACLE.CHANGE_ORDINAL'}
   $oldValue=$oldNode['prepared'][$ordinal]['brokerLimit'];$declared=[Text.Json.Nodes.JsonNode]::Parse(($change.before|ConvertTo-Json -Compress))
   if(-not[Text.Json.Nodes.JsonNode]::DeepEquals($oldValue,$declared)){throw 'ORACLE.CHANGE_BEFORE_CONFLICT'}
   $oldNode['prepared'][$ordinal]['brokerLimit']=[Text.Json.Nodes.JsonNode]::Parse(($change.after|ConvertTo-Json -Compress))
  }
  if(-not[Text.Json.Nodes.JsonNode]::DeepEquals($oldNode,$newNode)){throw 'ORACLE.UNLISTED_EXPECTATION_CHANGE'}
  $byCase[$item.CaseSha256]=$new
 }
 return [ordered]@{Receipt=$receipt;ByCase=$byCase;Index=$index;OriginalSource=$original.Receipt}
}
