param([Parameter(Mandatory)][string]$HostConfigurationPath,[Parameter(Mandatory)][string]$SavedOutputPath,[Parameter(Mandatory)][Guid]$RunId,[Parameter(Mandatory)][long]$Generation,[Parameter(Mandatory)][string]$OutputPath,[ValidateRange(1,4096)][int]$ExpectedGroups=303)
$ErrorActionPreference='Stop'
# Metadata only. Fixed SELECT allowlist inside a repeatable-read READ ONLY transaction.
if(Test-Path -LiteralPath $OutputPath){throw 'Prior audit metadata preserved; choose a fresh output path.'}
$saved=Get-Content -Raw -LiteralPath $SavedOutputPath|ConvertFrom-Json
if($saved.run.runId-ne$RunId.ToString('D')-or$saved.run.generation-ne$Generation-or$saved.saveState-ne'Saved'-or-not$saved.financialStatus.releaseQualified-or$saved.auditStatus.phase-ne'Complete'){throw 'Saved/joined/audit scope not ready.'}
$epoch=[guid]$saved.financialStatus.sourceEpoch
$config=Get-Content -Raw -LiteralPath $HostConfigurationPath|ConvertFrom-Json
$resources=Get-Content -Raw -LiteralPath $config.FinancialResourcesPath|ConvertFrom-Json
$admin=Get-Content -Raw -LiteralPath $resources.AdministratorCredentialsPath|ConvertFrom-Json
$signalLimit=$ExpectedGroups*4+1;$decisionLimit=$ExpectedGroups*20+1;$groupLimit=$ExpectedGroups+1;$eventLimit=$ExpectedGroups*32+1
$sql=@"
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout='30s';
SELECT jsonb_build_object('schema','IFM.NormalResidentAuditMetadata.v1','runId','$($RunId.ToString('D'))','sourceEpoch','$($epoch.ToString('D'))','database',current_database(),
 'signals',(SELECT coalesce(jsonb_agg(to_jsonb(s)),'[]') FROM (SELECT evaluation_id,snapshot_id,snapshot_hash,namespace,scope_id,source_epoch,strategy_code,group_id,recording_state,finalized_data#>>'{schema,major}' AS final_schema_major,finalized_data#>>'{aggregate,strategyState}' AS terminal_state,finalized_data->'workflowFailure' AS workflow_failure,finalized_data->'terminalResults' AS processed_results FROM trade.es_daily_strategy_signal_state ORDER BY evaluation_id LIMIT $signalLimit) s),
 'decisions',(SELECT coalesce(jsonb_agg(to_jsonb(d)),'[]') FROM (SELECT evaluation_id,operator_ordinal,decision_id,content_hash,snapshot_hash,execution_status,business_decision,reason_code FROM trade.es_daily_strategy_operator_decision ORDER BY evaluation_id,operator_ordinal LIMIT $decisionLimit) d),
 'groups',(SELECT coalesce(jsonb_agg(to_jsonb(g)),'[]') FROM (SELECT group_id,scope_id,content_hash FROM trade.es_daily_strategy_selection_group ORDER BY group_id LIMIT $groupLimit) g),
 'events',(SELECT coalesce(jsonb_agg(to_jsonb(e)),'[]') FROM (SELECT stream,revision,event_identity,payload_hash,schema_name,projection_state,diagnostic FROM trade.es_daily_strategy_projection_event ORDER BY stream,revision LIMIT $eventLimit) e),
 'sources',(SELECT coalesce(jsonb_agg(to_jsonb(p)),'[]') FROM (SELECT p.stream,p.revision,coalesce(e.currentversion,-1) AS committed_head FROM trade.es_daily_strategy_projection_source p LEFT JOIN public.event_stream_id e ON p.stream=e.eventstream ORDER BY p.stream LIMIT $groupLimit) p));
COMMIT;
"@
$start=[Diagnostics.ProcessStartInfo]::new($resources.DockerExecutablePath);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true;$start.Environment['PGPASSWORD']=[string]$admin.password
foreach($arg in @('exec','-i','--env','PGPASSWORD',[string]$resources.PostgresContainerName,'psql','-X','-qAt','-v','ON_ERROR_STOP=1','-U',[string]$admin.username,'-d',('ifm_ram_'+$RunId.ToString('N')))){$start.ArgumentList.Add($arg)}
$process=[Diagnostics.Process]::new();$process.StartInfo=$start
try{
 [void]$process.Start();$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync();$process.StandardInput.Write($sql);$process.StandardInput.Close()
 if(-not$process.WaitForExit(45000)){$process.Kill($true);throw 'Read-only audit metadata query timed out.'}
 $raw=$stdout.GetAwaiter().GetResult();$privateError=$stderr.GetAwaiter().GetResult();if($process.ExitCode-ne0){throw 'Read-only audit metadata query failed; private stderr suppressed.'}
 if([Text.Encoding]::UTF8.GetByteCount($raw)-gt33554432){throw 'Narrow metadata exceeds finite32MiB bound.'}
 $parsed=$raw|ConvertFrom-Json;if($parsed.runId-ne$RunId.ToString('D')-or$parsed.sourceEpoch-ne$epoch.ToString('D')){throw 'Audit metadata scope mismatch.'}
 [IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath),$raw.Trim());[pscustomobject]@{ReadOnly=$true;RunId=$RunId;Generation=$Generation;SourceEpoch=$epoch;Snapshots=@($parsed.signals).Count;Decisions=@($parsed.decisions).Count;Groups=@($parsed.groups).Count;AuditEvents=@($parsed.events).Count;OutputPath=[IO.Path]::GetFullPath($OutputPath)}
}finally{$process.Dispose()}
