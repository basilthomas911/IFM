# Separate post-run tuple correction. Requires owning wrapper's Pin/Verify/ReadJson/Within.
function ReadReviewedRegimeTupleOverride([string]$path,[string]$sha,$original) {
 if([string]::IsNullOrWhiteSpace($path)-and[string]::IsNullOrWhiteSpace($sha)){return $null}
 if([string]::IsNullOrWhiteSpace($path)-or$sha-cnotmatch'^[0-9a-f]{64}$'){throw 'TUPLE.PIN_REQUIRED'}
 $pin=Pin $path 16777216;if($pin.Sha256-cne$sha){throw 'TUPLE.RECEIPT_PIN'};$r=ReadJson $pin.Path 16777216
 $caseSha='28bd0d73b0bec180881f7320a8396819ce0b3aebd6617c2f9140f90f79f0cd49'
 if($r.Schema-cne'IFM.SP10.ImmutableRegimeTupleOracleOverride.v1'-or$r.CaseRawBytesChanged-ne$false-or$r.CaseSha256-cne$caseSha-or$r.CaseAlias-cne'AfternoonBullFade.OutsideWindow'-or[IO.Path]::GetFullPath($r.SourceRoot)-cne[IO.Path]::GetFullPath($original.Source.Root)){throw 'TUPLE.SCOPE'}
 $null=Verify $r.OriginalSourceReceipt 16777216
 if($r.OriginalSourceReceipt.Sha256-cne$original.Receipt.Sha256-or$r.OriginalSourceReceipt.Path-cne$original.Receipt.Path){throw 'TUPLE.SOURCE_SUBJECT'}
 $oldIndex=Verify $r.OriginalExpectedIndex 1048576
 if($oldIndex.Path-cne(Join-Path $original.Source.Root 'expected-index.json')){throw 'TUPLE.INDEX_SUBJECT'}
 $row=@($original.Index.expected|Where-Object{$_.caseAlias-ceq$r.CaseAlias-and$_.caseSha256-ceq$caseSha})
 if($row.Count-ne1){throw 'TUPLE.CASE_ROSTER'};$row=$row[0]
 $before=Verify $r.OriginalExpected 1048576;$after=Verify $r.RevisedExpected 1048576;$null=Within $r.OracleRoot $after.Path
 if($before.Path-cne$row.expectedPath-or$before.Sha256-cne$row.expectedSha256){throw 'TUPLE.EXPECTED_SUBJECT'}
 $casePath=Join-Path (Split-Path -Parent $before.Path) 'case.json';$null=Within $original.Source.Root $casePath
 $relative=[IO.Path]::GetRelativePath($original.Source.Root,$casePath);$caseEntry=@($original.Source.Files|Where-Object{$_.Path.Replace([char]'/',[IO.Path]::DirectorySeparatorChar)-ceq$relative})
 if($caseEntry.Count-ne1-or$caseEntry[0].Sha256-cne$caseSha){throw 'TUPLE.CASE_NOT_SEALED'}
 $actualCase=Verify $r.CasePin 33554432;if($actualCase.Path-cne$casePath-or$actualCase.Sha256-cne$caseSha-or$actualCase.Bytes-ne$caseEntry[0].Bytes){throw 'TUPLE.CASE_SUBJECT'}
 $null=Verify $r.IndependentDerivation 16777216;$null=Verify $r.IndependentReview 16777216
 $review=ReadJson $r.IndependentReview.Path 16777216
 foreach($field in @('Accepted','ObservedRuntimeRecordsRead','SourceInputBytesChanged','ApplicationCodeChanged')){if($review.$field-isnot[bool]){throw 'TUPLE.REVIEW_BOOLEAN_TYPE'}}
 $null=Verify $review.DerivationPin 16777216
 if($review.DerivationPin.Path-cne$r.IndependentDerivation.Path){throw 'TUPLE.DERIVATION_SUBJECT'}
 if($review.Schema-cne'IFM.SP10.IndependentRegimeTupleOracleReview.v1'-or$review.Accepted-ne$true-or$review.ObservedRuntimeRecordsRead-ne$false-or$review.SourceInputBytesChanged-ne$false-or$review.ApplicationCodeChanged-ne$false-or$review.StrategyEvaluations-ne0-or$review.DatabaseOperations-ne0-or$review.DerivationPin.Sha256-cne$r.IndependentDerivation.Sha256-or$review.CaseSha256-cne$caseSha-or$review.OriginalExpectedSha256-cne$before.Sha256-or$review.RevisedExpectedSha256-cne$after.Sha256){throw 'TUPLE.REVIEW_SCOPE_OR_SUBJECT'}
 $old=[Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($before.Path));$new=[Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($after.Path))
 if($old['caseSha256'].ToString()-cne$caseSha-or$old['groups'][0]['targets'][3]['target'].ToString()-cne'AfternoonBearExtension'-or$old['groups'][0]['targets'][3]['operators'][0]['operator'].ToString()-cne'RegimeDiscovery'-or$old['groups'][0]['targets'][3]['operators'][0]['executionStatus'].ToString()-cne'Evaluated'){throw 'TUPLE.TARGET_OR_OPERATOR_SUBJECT'}
 $allowed=@(
  [ordered]@{path='/groups/0/targets/3/operators/0/decision';before='NotApplicable';after='NotEligible'},
  [ordered]@{path='/groups/0/targets/3/operators/0/reasonCode';before='RD.OUTSIDE_ENTRY_WINDOW';after='RD.WAVE_DIRECTION'})
 function SameTupleChanges($value){
  if(@($value).Count-ne2){return $false};$paths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
  foreach($entry in $value){if(-not$paths.Add($entry.path)){return $false};$literal=@($allowed|Where-Object path -CEQ $entry.path);if($literal.Count-ne1-or$entry.before-cne$literal[0].before-or$entry.after-cne$literal[0].after){return $false}}
  return $true
 }
 if(-not(SameTupleChanges $r.AllowedChanges)-or-not(SameTupleChanges $review.AllowedChanges)){throw 'TUPLE.EXACT_LITERAL_CHANGES_REQUIRED'}
 if($old['groups'][0]['targets'][3]['operators'][0]['decision'].ToString()-cne'NotApplicable'-or$old['groups'][0]['targets'][3]['operators'][0]['reasonCode'].ToString()-cne'RD.OUTSIDE_ENTRY_WINDOW'){throw 'TUPLE.BEFORE_CONFLICT'}
 $old['groups'][0]['targets'][3]['operators'][0]['decision']=[Text.Json.Nodes.JsonValue]::Create('NotEligible')
 $old['groups'][0]['targets'][3]['operators'][0]['reasonCode']=[Text.Json.Nodes.JsonValue]::Create('RD.WAVE_DIRECTION')
 if(-not[Text.Json.Nodes.JsonNode]::DeepEquals($old,$new)){throw 'TUPLE.UNLISTED_EXPECTATION_CHANGE'}
 $byCase=@{};$byCase[$caseSha]=$after
 return [ordered]@{Receipt=$pin;ByCase=$byCase;OriginalSource=$original.Receipt;OriginalExpected=$before}
}
