$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$root=Join-Path $repo '.artifacts/w04/private/components/f3-financial-pretrade-8889e05c24e54f7281eeefecb4aa96b0'
function Pin([string]$path){$i=Get-Item -LiteralPath $path;[ordered]@{Path=$i.FullName;Bytes=$i.Length;Sha256=(Get-FileHash -LiteralPath $i.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Verify($p){$v=Pin $p.Path;if($v.Bytes -ne $p.Bytes -or $v.Sha256 -cne $p.Sha256){throw 'Original evidence changed'}}
$rawPath=Join-Path $root 'operator-quiescence-d9b1353430c4478a93f2e96d5194ee36/raw-preservation-receipt.json'
$rawPin=Pin $rawPath;if($rawPin.Sha256 -cne 'dba63c3b1681c9ddf8c9956a8733ead4c256af172267e8e8294ddd609c68ab45'){throw 'Exact raw receipt required'}
$r=Get-Content -LiteralPath $rawPath -Raw|ConvertFrom-Json
if($r.Root -cne $root -or $r.Contract -cne 'F3.FirstPrefix8889ReadOnlyPreservation.v1' -or -not $r.NoProcessesStopped -or -not $r.NoNewBusinessPermission -or $r.InMemoryBrokerStateObserved -or $r.FinancialReconciledClaimed -or $r.QualificationGranted){throw 'Exact unresolved nonadmitted state required'}
foreach($p in @($r.Source,$r.Failure,$r.CleanupFailure,$r.Envelope,$r.NonzeroRows,$r.DatabaseArchive,$r.ArchiveList,$r.BrokerOriginalState,$r.NatsPreservation)){Verify $p}
if($r.NonzeroRows.Sha256 -cne 'f51bda90cb60296f16fbe9c3ebf81174cccdd68fa76df46b0e8e1379b0119d67'){throw 'Exact original startup rows required'}
$rows=Get-Content -LiteralPath $r.NonzeroRows.Path -Raw|ConvertFrom-Json
$counts=[ordered]@{'portfolio.schema_version'=1;'portfolio_financial.schema_version'=1;'reference_configuration.lookup_definition'=12;'reference_configuration.parameter_area'=5;'reference_configuration.parameter_component'=12;'reference_configuration.parameter_revision_fence'=1;'reference_configuration.parameter_schema_version'=16;'public.command_log'=2;'public.event_log'=3;'public.event_name_id'=3;'public.event_projector_state'=2;'public.event_projector_stream_checkpoint'=1;'public.event_stream_id'=3;'reference.instrument_definition'=1;'reference.instrument_definition_product'=1;'reference.instrument_definition_selection'=1;'reference.instrument_definition_selection_status'=1;'reference.instrument_definition_snapshot'=1;'reference.trade_strategy_symbol'=1;'securities.futures_contract'=1;'securities.futures_contract_by_symbol'=1;'securities.securities_reference_identity'=2;'securities.securities_reference_version'=1;'trade.broker_account_read_model'=1}
foreach($db in @($r.DatabaseBefore,$r.DatabaseAfter)){if($db.ActiveOtherClientSessions -ne 0){throw 'Actual active writer remains'};foreach($t in $db.Tables){$key=$t.schemaname+'.'+$t.tablename;$want=if($counts.Contains($key)){$counts[$key]}else{0};if($t.rows -ne $want){throw ('Unexpected durable records: '+$key)}}}
if(($r.DatabaseBefore.Tables|ConvertTo-Json -Compress) -cne ($r.DatabaseAfter.Tables|ConvertTo-Json -Compress)){throw 'Actual table counts changed during raw preservation'}
$combinedPin=Pin (Join-Path $repo '.artifacts/financial8889-offline-source-account-proof-v1/receipt.json')
if($combinedPin.Sha256 -cne '4551e1994158065afcbcadbe7ac812e29b832dc8b0e788dc3fbc88059220e6ba'){throw 'Exact original three-event/account codec proof required'}
$decoded=Get-Content $combinedPin.Path -Raw|ConvertFrom-Json
if($decoded.InputSha256 -cne $r.NonzeroRows.Sha256 -or $decoded.ActualEventCount -ne 3 -or -not $decoded.Source.CaptureOnly -or $decoded.Source.LastOrdinal -ne 0 -or $decoded.Source.Decisions -ne 0 -or $decoded.Source.NewDecisionIds -ne 0 -or $decoded.Source.CapacityDecisionId -or $decoded.Source.NativeCursor -or -not $decoded.Account.ActualSourceAndReadModelAgree -or $decoded.Account.ReadModelRevision -ne 1 -or @($decoded.Account.Snapshot.Positions).Count -ne 0 -or -not $decoded.NoAckStateInferred -or -not $decoded.NoFinancialAuthorityInferred){throw 'Actual capture-only source and committed initial account observation required'}
$broker=Get-Content $r.BrokerOriginalState.Path -Raw|ConvertFrom-Json
if($broker.LedgerCheckpointPresent -or $broker.InMemoryBrokerStateObserved){throw 'Different broker state requires separate review'}
$retainedPath=Join-Path $root 'pretrade-owner-execution.json.retained.json';$retained=Get-Content $retainedPath -Raw|ConvertFrom-Json
if($retained.State.Current.Phase -ne 'Terminal' -or -not $retained.NoNewBusinessPermission){throw 'Original admission must remain terminal/denied'}
$review=Get-Content (Join-Path $repo '.artifacts/financial-current-workflow-v9/root-packet/root-launch-reviewed.json') -Raw|ConvertFrom-Json;Verify $review.OwnerAdmission;$gate=Get-Content $review.OwnerAdmission.Path -Raw|ConvertFrom-Json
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
$proof=[ordered]@{Contract='F3.FirstPrefix8889OperatorReview.v1';Root=$root;Source=(Pin $PSCommandPath);RawPreservation=$rawPin;Failure=$r.Failure;CleanupFailure=$r.CleanupFailure;Envelope=$r.Envelope;Launch=(Pin $launch[0].FullName);RetainedControl=(Pin $retainedPath);OriginalController=$r.OriginalController;ActualChild=$r.ActualChild;ActualNative=$r.ActualNative;ActualPreservedDatabase=$r.DatabaseBefore;AfterDatabase=$r.DatabaseAfter;MetadataRows=$rows;MetadataCounts=$counts;MetadataSourcePins=@();ClassifiedStartupRows=$r.NonzeroRows;CombinedSourceAccountCodecProof=$combinedPin;DatabaseArchive=$r.DatabaseArchive;ArchiveList=$r.ArchiveList;BrokerOriginalState=$r.BrokerOriginalState;NatsDiskCopy=$r.NatsFiles;NatsConfig=$null;ParentPackage=$gate.OwnerPackage;ChildPackage=$gate.ChildPackage;NoNewBusinessPermission=$true;LedgerFileAbsent=$true;EvidenceComplete=$true;ProcessesStopped=$false;InMemoryBrokerStateObserved=$false;PendingCausalWorkUnresolved=$true;FinancialReconciledClaimed=$false;QualificationGranted=$false;OperatorDisposition='Review only: explicit owner may abort this failed never-admitted sandbox with committed initial account observation and all NATS originals retained; this does not settle/acknowledge causal work or establish broker flatness/readiness'}
$prepared=@(Get-ChildItem -LiteralPath (Join-Path $root 'claims') -Recurse -File -Filter backend-prepared.receipt.json);if($prepared.Count -ne 1){throw 'One original backend receipt required'};$backend=Get-Content $prepared[0].FullName -Raw|ConvertFrom-Json;$proof.NatsConfig=Pin $backend.NatsProcessIdentity.ConfigPath
$actualFrameRoot=Join-Path $root 'runtime/runs/7c698efe628e069dd12d0af3f9821200'
$proof.ActualObservedFrameEvidence=@(Pin (Join-Path $actualFrameRoot 'aggregate-setup-frame-1-BeforeJoin.json'))
$proof.FailedPrefixFramePendingSnapshotUnavailable=$true
$proof.ActualObservedFrameMeaning='Frame1BeforeJoin snapshot is historical; frame1 completed and account observation is durably recorded. Prefix failure has unresolved actual causal work; current exact pending snapshot unavailable. No ACK state inferred.'
foreach($diagnostic in $r.ActualFailureDiagnostics){Verify $diagnostic.Original;Verify $diagnostic.Copy}
$proof.ActualFailureDiagnostics=$r.ActualFailureDiagnostics
$proof.WholeDatabaseOfflineDecode=$decodePin
$path=Join-Path (Split-Path -Parent $rawPath) 'operator-reviewed-8889.json';if(Test-Path -LiteralPath $path){throw 'Refuse overwrite'};[IO.File]::WriteAllText($path,($proof|ConvertTo-Json -Depth 60));Write-Output $path
