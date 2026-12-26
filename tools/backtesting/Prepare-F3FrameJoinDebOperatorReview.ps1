$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$root=Join-Path $repo '.artifacts/w04/private/components/f3-financial-pretrade-deb4297b4ade4658a95e1f968edac926'
function Pin([string]$path){$i=Get-Item -LiteralPath $path;[ordered]@{Path=$i.FullName;Bytes=$i.Length;Sha256=(Get-FileHash -LiteralPath $i.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
function Verify($p){$v=Pin $p.Path;if($v.Bytes -ne $p.Bytes -or $v.Sha256 -cne $p.Sha256){throw 'Original evidence changed'}}
$rawPath=Join-Path $root 'operator-quiescence-d9dd758d5f6440d6bafaa4e5f6606668/raw-preservation-receipt.json'
$rawPin=Pin $rawPath;if($rawPin.Sha256 -cne 'a806166cc539c1abbb568993fba60b4586b55b59caa58d700a975320e8d8b646'){throw 'Exact raw receipt required'}
$r=Get-Content -LiteralPath $rawPath -Raw|ConvertFrom-Json
if($r.Root -cne $root -or $r.Contract -cne 'F3.FrameJoinDebReadOnlyPreservation.v1' -or -not $r.NoProcessesStopped -or -not $r.NoNewBusinessPermission -or $r.InMemoryBrokerStateObserved -or $r.FinancialReconciledClaimed -or $r.QualificationGranted){throw 'Exact unresolved nonadmitted state required'}
foreach($p in @($r.Source,$r.Failure,$r.CleanupFailure,$r.Envelope,$r.NonzeroRows,$r.DatabaseArchive,$r.ArchiveList,$r.BrokerOriginalState,$r.NatsPreservation)){Verify $p}
if($r.NonzeroRows.Sha256 -cne '332c3d581852b2fe9dd95f1e524861a6d5b62cb09b3a28fe7aff150110579346'){throw 'Exact original startup rows required'}
$rows=Get-Content -LiteralPath $r.NonzeroRows.Path -Raw|ConvertFrom-Json
$counts=[ordered]@{'portfolio.schema_version'=1;'portfolio_financial.schema_version'=1;'reference_configuration.lookup_definition'=12;'reference_configuration.parameter_area'=5;'reference_configuration.parameter_component'=12;'reference_configuration.parameter_revision_fence'=1;'reference_configuration.parameter_schema_version'=16;'public.command_log'=1;'public.event_log'=2;'public.event_name_id'=2;'public.event_projector_state'=1;'public.event_projector_stream_checkpoint'=1;'public.event_stream_id'=2;'reference.instrument_definition'=1;'reference.instrument_definition_product'=1;'reference.instrument_definition_selection'=1;'reference.instrument_definition_selection_status'=1;'reference.instrument_definition_snapshot'=1;'reference.trade_strategy_symbol'=1;'securities.futures_contract'=1;'securities.futures_contract_by_symbol'=1;'securities.securities_reference_identity'=2;'securities.securities_reference_version'=1}
foreach($db in @($r.DatabaseBefore,$r.DatabaseAfter)){if($db.ActiveOtherClientSessions -ne 0){throw 'Actual active writer remains'};foreach($t in $db.Tables){$key=$t.schemaname+'.'+$t.tablename;$want=if($counts.Contains($key)){$counts[$key]}else{0};if($t.rows -ne $want){throw ('Unexpected durable records: '+$key)}}}
if(($r.DatabaseBefore.Tables|ConvertTo-Json -Compress) -cne ($r.DatabaseAfter.Tables|ConvertTo-Json -Compress)){throw 'Actual table counts changed during raw preservation'}
$sourcePin=Pin (Join-Path $repo '.artifacts/financialdeb-offline-source-proof-v1/receipt.json');if($sourcePin.Sha256 -cne '7e5181ce40870a16a00af92e8fc94081eac102dd8ddb5813a565cdff644b52f6'){throw 'Exact original source codec proof required'}
$source=Get-Content $sourcePin.Path -Raw|ConvertFrom-Json
if($source.InputSha256 -cne $r.NonzeroRows.Sha256 -or -not $source.CaptureOnly -or $source.LastOrdinal -ne 0 -or $source.Decisions -ne 0 -or $source.NewDecisionIds -ne 0 -or $source.CapacityDecisionId -or $source.NativeCursor -or $source.FinancialAuthorityInferred){throw 'Original capture-only source required'}
$accountPin=Pin (Join-Path $repo '.artifacts/financialdeb-account-offline-decode-v1/outputs/receipt.json');if($accountPin.Sha256 -cne '421a0ebf3d567ef388bef118be758d6d37131830afbbfac305135108a58770bb'){throw 'Exact pending account codec proof required'}
$account=Get-Content $accountPin.Path -Raw|ConvertFrom-Json
if(-not $account.NormalTypedDecodePassed -or -not $account.NoAckOrNak -or -not $account.NoEventIngested -or @($account.Snapshot.Positions).Count -ne 0 -or $account.Snapshot.Generation -ne 1 -or $account.Snapshot.SourceSequence -ne 0){throw 'Actual pending source account fact required'}
$blocks=@($r.NatsFiles|Where-Object{$_.Copy.Path -ceq $account.OriginalBlock})
if($blocks.Count -ne 1 -or $blocks[0].Original.Sha256 -cne $account.BlockSha256){throw 'Pending actual account block not in original preserved NATS evidence'}
foreach($file in $r.NatsFiles){Verify $file.Copy}
$broker=Get-Content $r.BrokerOriginalState.Path -Raw|ConvertFrom-Json
if($broker.LedgerCheckpointPresent -or $broker.InMemoryBrokerStateObserved){throw 'Different broker state requires separate review'}
$retainedPath=Join-Path $root 'pretrade-owner-execution.json.retained.json';$retained=Get-Content $retainedPath -Raw|ConvertFrom-Json
if($retained.State.Current.Phase -ne 'Terminal' -or -not $retained.NoNewBusinessPermission){throw 'Original admission must remain terminal/denied'}
$review=Get-Content (Join-Path $repo '.artifacts/financial-current-workflow-v7/root-packet/root-launch-reviewed.json') -Raw|ConvertFrom-Json;Verify $review.OwnerAdmission;$gate=Get-Content $review.OwnerAdmission.Path -Raw|ConvertFrom-Json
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
$proof=[ordered]@{Contract='F3.FrameJoinDebOperatorReview.v1';Root=$root;Source=(Pin $PSCommandPath);RawPreservation=$rawPin;Failure=$r.Failure;CleanupFailure=$r.CleanupFailure;Envelope=$r.Envelope;Launch=(Pin $launch[0].FullName);RetainedControl=(Pin $retainedPath);OriginalController=$r.OriginalController;ActualChild=$r.ActualChild;ActualNative=$r.ActualNative;ActualEmptyDatabase=$r.DatabaseBefore;AfterDatabase=$r.DatabaseAfter;MetadataRows=$rows;MetadataCounts=$counts;MetadataSourcePins=@();ClassifiedStartupRows=$r.NonzeroRows;OfflineOriginalCodecProof=$sourcePin;PendingAccountCodecProof=$accountPin;PendingAccountPreservedBlock=$blocks[0];DatabaseArchive=$r.DatabaseArchive;ArchiveList=$r.ArchiveList;BrokerOriginalState=$r.BrokerOriginalState;NatsDiskCopy=$r.NatsFiles;NatsConfig=$null;ParentPackage=$gate.OwnerPackage;ChildPackage=$gate.ChildPackage;NoNewBusinessPermission=$true;LedgerFileAbsent=$true;EvidenceComplete=$true;ProcessesStopped=$false;InMemoryBrokerStateObserved=$false;PendingCausalWorkUnresolved=$true;FinancialReconciledClaimed=$false;QualificationGranted=$false;OperatorDisposition='Review only: explicit owner may abort this failed never-admitted sandbox with real pending account fact retained; this does not settle/acknowledge causal work or establish broker flatness/readiness'}
$prepared=@(Get-ChildItem -LiteralPath (Join-Path $root 'claims') -Recurse -File -Filter backend-prepared.receipt.json);if($prepared.Count -ne 1){throw 'One original backend receipt required'};$backend=Get-Content $prepared[0].FullName -Raw|ConvertFrom-Json;$proof.NatsConfig=Pin $backend.NatsProcessIdentity.ConfigPath
$actualFrameRoot=Join-Path $root 'runtime/runs/4d62d8d93bdb38f5f8152030245a1b39'
$proof.ActualFailedFrameEvidence=@(Pin (Join-Path $actualFrameRoot 'aggregate-setup-frame-1-BeforeJoin.json');Pin (Join-Path $actualFrameRoot 'aggregate-setup-frame-1-JoinFailure.json'))
$actualFailed=Get-Content -LiteralPath $proof.ActualFailedFrameEvidence[1].Path -Raw|ConvertFrom-Json
if($actualFailed.Pending.OutstandingCausalWork -ne 9 -or $actualFailed.Pending.RegisteredPendingItems -ne 8 -or $actualFailed.Pending.Truncated -or $actualFailed.Phase -cne 'JoinFailure'){throw 'Actual recorded failed-frame evidence changed'}
$proof.ActualFailedFrameMeaning='Nine actual outstanding causal work items/eight visible pending items include account source event, denied account-command publication and error publications. They remain unresolved; operator abort does not acknowledge/settle them.'
$proof.WholeDatabaseOfflineDecode=$decodePin
$path=Join-Path (Split-Path -Parent $rawPath) 'operator-reviewed-deb.json';if(Test-Path -LiteralPath $path){throw 'Refuse overwrite'};[IO.File]::WriteAllText($path,($proof|ConvertTo-Json -Depth 60));Write-Output $path
