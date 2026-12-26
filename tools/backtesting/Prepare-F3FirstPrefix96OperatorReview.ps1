$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$root=Join-Path $repo '.artifacts/w04/private/components/f3-financial-pretrade-96a8330a212a40bb95a7b72bc809a719'
function Pin([string]$path){$i=Get-Item -LiteralPath $path;[ordered]@{Path=$i.FullName;Bytes=$i.Length;Sha256=(Get-FileHash -LiteralPath $i.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Verify($p){$v=Pin $p.Path;if($v.Bytes -ne $p.Bytes -or $v.Sha256 -cne $p.Sha256){throw 'Original evidence changed'}}
$rawPath=Join-Path $root 'operator-quiescence-f7ac5a816d7a430b88408542468232ec/raw-preservation-receipt.json'
$rawPin=Pin $rawPath;if($rawPin.Sha256 -cne '7901e8be3adfac1ed40b0e059c2abbfe22563467453995463bcdd1a33bf20725'){throw 'Exact raw receipt required'}
$r=Get-Content -LiteralPath $rawPath -Raw|ConvertFrom-Json
if($r.Root -cne $root -or $r.Contract -cne 'F3.FirstPrefix96ReadOnlyPreservation.v1' -or -not $r.NoProcessesStopped -or -not $r.NoNewBusinessPermission -or $r.InMemoryBrokerStateObserved -or $r.FinancialReconciledClaimed -or $r.QualificationGranted){throw 'Exact unresolved nonadmitted state required'}
foreach($p in @($r.Source,$r.Failure,$r.CleanupFailure,$r.Envelope,$r.NonzeroRows,$r.DatabaseArchive,$r.ArchiveList,$r.BrokerOriginalState,$r.NatsPreservation)){Verify $p}
if($r.NonzeroRows.Sha256 -cne '71dee66d43cc8742752ccab25fe4c7a190599135e2da38dfccbf1081f3ef59ce'){throw 'Exact original startup rows required'}
$rows=Get-Content -LiteralPath $r.NonzeroRows.Path -Raw|ConvertFrom-Json
$counts=[ordered]@{'portfolio.schema_version'=1;'portfolio_financial.schema_version'=1;'reference_configuration.lookup_definition'=12;'reference_configuration.parameter_area'=5;'reference_configuration.parameter_component'=12;'reference_configuration.parameter_revision_fence'=1;'reference_configuration.parameter_schema_version'=16;'public.command_log'=3;'public.event_log'=5;'public.event_name_id'=4;'public.event_projector_state'=4;'public.event_projector_stream_checkpoint'=1;'public.event_stream_id'=3;'reference.instrument_definition'=1;'reference.instrument_definition_product'=1;'reference.instrument_definition_selection'=1;'reference.instrument_definition_selection_status'=1;'reference.instrument_definition_snapshot'=1;'reference.trade_strategy_symbol'=1;'securities.futures_contract'=1;'securities.futures_contract_by_symbol'=1;'securities.securities_reference_identity'=2;'securities.securities_reference_version'=1;'trade.broker_account_read_model'=1}
foreach($db in @($r.DatabaseBefore,$r.DatabaseAfter)){if($db.ActiveOtherClientSessions -ne 0){throw 'Actual active writer remains'};foreach($t in $db.Tables){$key=$t.schemaname+'.'+$t.tablename;$want=if($counts.Contains($key)){$counts[$key]}else{0};if($t.rows -ne $want){throw ('Unexpected durable records: '+$key)}}}
if(($r.DatabaseBefore.Tables|ConvertTo-Json -Compress) -cne ($r.DatabaseAfter.Tables|ConvertTo-Json -Compress)){throw 'Actual table counts changed during raw preservation'}
$combinedPin=Pin (Join-Path $repo '.artifacts/financial96-offline-source-account-proof-v1/receipt.json')
if($combinedPin.Sha256 -cne '36b1ba837d1bdce11443e8c8315cacc59d324c0d3978799f0dbbb95b907cc647'){throw 'Exact original three-event/account codec proof required'}
$decoded=Get-Content $combinedPin.Path -Raw|ConvertFrom-Json
if(@($decoded.Snapshots).Count -ne 2 -or (($decoded.Snapshots.LastOrdinal) -join ',') -cne '0,1' -or @($decoded.Snapshots|Where-Object{-not $_.CaptureOnly -or $_.Decisions -ne 0 -or $_.NewDecisionIds -ne 0 -or $_.CapacityDecisionId}).Count -ne 0 -or @($decoded.ObservedFrames.Frames).Count -ne 1 -or $decoded.ObservedFrames.PreviousOrdinal -ne 0 -or $decoded.ObservedFrames.Frames[0].Ordinal -ne 1){throw 'Exact initial and committed first-source progress must remain explicit'}
if($decoded.InputSha256 -cne $r.NonzeroRows.Sha256 -or $decoded.ActualEventCount -ne 5 -or -not $decoded.Source.CaptureOnly -or $decoded.Source.LastOrdinal -ne 1 -or $decoded.Source.Decisions -ne 0 -or $decoded.Source.NewDecisionIds -ne 0 -or $decoded.Source.CapacityDecisionId -or $decoded.Source.NativeCursor.EntryAllowed -or $decoded.Source.NativeCursor.LastOrdinal -ne 1 -or -not $decoded.Account.ActualSourceAndReadModelAgree -or $decoded.Account.ReadModelRevision -ne 1 -or @($decoded.Account.Snapshot.Positions).Count -ne 0 -or -not $decoded.NoAckStateInferred -or -not $decoded.NoFinancialAuthorityInferred){throw 'Actual capture-only source and committed initial account observation required'}
$broker=Get-Content $r.BrokerOriginalState.Path -Raw|ConvertFrom-Json
if($broker.LedgerCheckpointPresent -or $broker.InMemoryBrokerStateObserved){throw 'Different broker state requires separate review'}
$retainedPath=Join-Path $root 'pretrade-owner-execution.json.retained.json';$retained=Get-Content $retainedPath -Raw|ConvertFrom-Json
if($retained.State.Current.Phase -ne 'Terminal' -or -not $retained.NoNewBusinessPermission){throw 'Original admission must remain terminal/denied'}
$review=Get-Content (Join-Path $repo '.artifacts/financial-current-workflow-v11/root-packet/root-launch-reviewed.json') -Raw|ConvertFrom-Json;Verify $review.OwnerAdmission;$gate=Get-Content $review.OwnerAdmission.Path -Raw|ConvertFrom-Json
foreach($p in @($gate.ChildPackage,$gate.OwnerPackage)){Verify $p}
Verify $gate.Infrastructure.PostgresRestore
$decodePath=Join-Path (Split-Path -Parent $rawPath) 'whole-private-database-offline-readback.sql'
if(Test-Path -LiteralPath $decodePath){throw 'Refuse overwrite of decoded original database'}
$start=[Diagnostics.ProcessStartInfo]::new($gate.Infrastructure.PostgresRestore.Path);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardError=$true
foreach($arg in @('--file',$decodePath,$r.DatabaseArchive.Path)){$start.ArgumentList.Add($arg)}
$decode=[Diagnostics.Process]::Start($start);$errorRead=$decode.StandardError.ReadToEndAsync()
try{if(-not $decode.WaitForExit(60000)){throw 'Offline archive decoder did not join; retain originals'};if($decode.ExitCode -ne 0){throw ('Offline whole archive decode failed: '+$errorRead.GetAwaiter().GetResult())}}finally{$decode.Dispose()}
$decodePin=Pin $decodePath;if($decodePin.Bytes -le 0){throw 'Actual complete database decode required'}
if($review.DevelopmentAllowed -or $review.StrategyEvaluationAllowed -or $review.OrderSubmissionAllowed -or $review.LifecycleAllowed){throw 'Original nonadmitted startup intent required'}
$launch=@(Get-ChildItem -LiteralPath (Join-Path $root 'runtime') -Recurse -File -Filter actual-launch.json);if($launch.Count -ne 1){throw 'One original actual launch required'}
$proof=[ordered]@{Contract='F3.FirstPrefix96OperatorReview.v1';Root=$root;Source=(Pin $PSCommandPath);RawPreservation=$rawPin;Failure=$r.Failure;CleanupFailure=$r.CleanupFailure;Envelope=$r.Envelope;Launch=(Pin $launch[0].FullName);RetainedControl=(Pin $retainedPath);OriginalController=$r.OriginalController;ActualChild=$r.ActualChild;ActualNative=$r.ActualNative;ActualPreservedDatabase=$r.DatabaseBefore;AfterDatabase=$r.DatabaseAfter;MetadataRows=$rows;MetadataCounts=$counts;MetadataSourcePins=@();ClassifiedStartupRows=$r.NonzeroRows;CombinedSourceAccountCodecProof=$combinedPin;DatabaseArchive=$r.DatabaseArchive;ArchiveList=$r.ArchiveList;BrokerOriginalState=$r.BrokerOriginalState;NatsDiskCopy=$r.NatsFiles;NatsConfig=$null;ParentPackage=$gate.OwnerPackage;ChildPackage=$gate.ChildPackage;NoNewBusinessPermission=$true;LedgerFileAbsent=$true;EvidenceComplete=$true;ProcessesStopped=$false;InMemoryBrokerStateObserved=$false;PendingCausalWorkUnresolved=$true;FinancialReconciledClaimed=$false;QualificationGranted=$false;OperatorDisposition='Review only: explicit owner may abort this failed never-admitted sandbox with committed initial account observation and all NATS originals retained; this does not settle/acknowledge causal work or establish broker flatness/readiness'}
$prepared=@(Get-ChildItem -LiteralPath (Join-Path $root 'claims') -Recurse -File -Filter backend-prepared.receipt.json);if($prepared.Count -ne 1){throw 'One original backend receipt required'};$backend=Get-Content $prepared[0].FullName -Raw|ConvertFrom-Json;$proof.NatsConfig=Pin $backend.NatsProcessIdentity.ConfigPath
$actualFrameRoot=Join-Path $root 'runtime/runs/7faebc7b23252dff4fedebd181233274'
$proof.ActualObservedFrameEvidence=@(Pin (Join-Path $actualFrameRoot 'aggregate-setup-frame-1-BeforeJoin.json'))
$proof.FailedPrefixFramePendingSnapshotUnavailable=$true
$proof.ActualObservedFrameMeaning='Startup frame1 snapshot is historical; native first source frame and CaptureOnly state ordinal1 are durably recorded, then ACK failed after the strong frame lease was released. Drained and failed source receipts are preserved. Native acknowledgment and causal work remain unresolved; no ACK state inferred.'
foreach($diagnostic in $r.ActualFailureDiagnostics){Verify $diagnostic.Original;Verify $diagnostic.Copy}
$proof.ActualFailureDiagnostics=$r.ActualFailureDiagnostics
foreach($drained in $r.ActualDrainedSourceFrames){Verify $drained.Original;Verify $drained.Copy}
$proof.ActualDrainedSourceFrames=$r.ActualDrainedSourceFrames
$proof.ActualCommittedSourceLastOrdinal=1;$proof.NativeAcknowledgmentQualified=$false
$proof.WholeDatabaseOfflineDecode=$decodePin
$path=Join-Path (Split-Path -Parent $rawPath) 'operator-reviewed-96.json';if(Test-Path -LiteralPath $path){throw 'Refuse overwrite'};[IO.File]::WriteAllText($path,($proof|ConvertTo-Json -Depth 60));Write-Output $path
