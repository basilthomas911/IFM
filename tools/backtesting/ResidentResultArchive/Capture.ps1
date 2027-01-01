param([Parameter(Mandatory)][string]$ProfilePath,[Parameter(Mandatory)][Guid]$RunId,[Parameter(Mandatory)][long]$Generation,[Parameter(Mandatory)][string]$EvidenceDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
# GET/read-only SQL only. No POST, discard, resolution, or replay.
if(Test-Path -LiteralPath $OutputDirectory){throw 'Fresh archive directory required.'}
$profile=Get-Content -Raw -LiteralPath $ProfilePath|ConvertFrom-Json
$resources=Get-Content -Raw -LiteralPath $profile.FinancialResourcesPath|ConvertFrom-Json
$admin=Get-Content -Raw -LiteralPath $resources.AdministratorCredentialsPath|ConvertFrom-Json
$headers=@{Authorization='Bearer '+[IO.File]::ReadAllText($profile.ControlTokenPath).Trim();'X-IFM-Backtesting-Run'=$RunId.ToString('D');'X-IFM-Backtesting-Generation'=[string]$Generation}
$base='http://127.0.0.1:'+$profile.Port+'/api/backtesting'
$status=Invoke-RestMethod "$base/status" -Headers $headers
if($status.currentRun.runId-ne$RunId.ToString('D')-or$status.currentRun.generation-ne$Generation-or-not$status.currentRun.isTerminal){throw 'Terminal run/generation mismatch.'}
if(-not$status.financialStatus.releaseQualified-or-not$status.financialStatus.flat-or-not$status.financialStatus.drained-or-not$status.financialStatus.joined-or$status.auditStatus.phase-ne'Complete'-or$status.auditStatus.dropped-ne0-or$status.auditStatus.unconfirmed-ne0){throw 'Joined financial and complete lossless audit required.'}
[void][IO.Directory]::CreateDirectory($OutputDirectory)
function Write-Json($name,$value){[IO.File]::WriteAllText((Join-Path $OutputDirectory $name),($value|ConvertTo-Json -Depth 100))}
Write-Json 'status-before.json' $status
foreach($projection in @('output','charts','display?limit=128')){
 $name=if($projection.StartsWith('display')){'display'}else{$projection}
 Write-Json ($name+'.json') (Invoke-RestMethod "$base/runs/$RunId/$projection" -Headers $headers)
}
$evidence=Join-Path $OutputDirectory 'existing-evidence';[void][IO.Directory]::CreateDirectory($evidence)
$safeNames=@('accepted.json','before.json','charts.json','display-repeat.json','display.json','independent-financial-readback.json','independent-plan-readback-raw.json','independent-plan-readback.json','results.json','saved-results.json','selection.json','start-request.json','status-after-save.json','status-financial-complete.json','status-latest.json','terminal.json','ui-fences.json')
Get-ChildItem -LiteralPath $EvidenceDirectory -File|Where-Object {$_.Name-in$safeNames-or$_.Name-match'^detail-[0-9a-fA-F-]{36}\.json$'}|ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $evidence $_.Name)}
$financial=Split-Path -Parent $status.financialStatus.evidencePath
foreach($name in @('source-join.json','resident-runtime-identity.json','emulator-ledger.json')){
 $path=Join-Path $financial $name
 if(-not(Test-Path -LiteralPath $path)){throw "Required financial evidence missing: $name"}
 Copy-Item -LiteralPath $path -Destination (Join-Path $OutputDirectory $name)
}
function Query-ReadOnly([string]$sql){
 $start=[Diagnostics.ProcessStartInfo]::new($resources.DockerExecutablePath)
 $start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 $start.Environment['PGPASSWORD']=[string]$admin.password
 foreach($arg in @('exec','-i','--env','PGPASSWORD',[string]$resources.PostgresContainerName,'psql','-X','-qAt','-v','ON_ERROR_STOP=1','-U',[string]$admin.username,'-d',('ifm_ram_'+$RunId.ToString('N')))){$start.ArgumentList.Add($arg)}
 $process=[Diagnostics.Process]::new();$process.StartInfo=$start
 try{
  [void]$process.Start();$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync();$process.StandardInput.Write($sql);$process.StandardInput.Close()
  if(-not$process.WaitForExit(60000)){$process.Kill($true);throw 'Read-only query timeout.'}
  $raw=$stdout.GetAwaiter().GetResult();$ignored=$stderr.GetAwaiter().GetResult()
  if($process.ExitCode-ne0){throw 'Read-only query failed; private stderr suppressed.'}
  if([Text.Encoding]::UTF8.GetByteCount($raw)-gt536870912){throw 'Source capture exceeds512MiB.'}
  return $raw.Trim()
 }finally{$process.Dispose()}
}
$sql=@'
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout='40s';
SELECT jsonb_build_object(
 'database',current_database(),
 'signals',(SELECT coalesce(jsonb_agg(to_jsonb(s) ORDER BY evaluation_id),'[]') FROM trade.es_daily_strategy_signal_state s),
 'decisions',(SELECT coalesce(jsonb_agg(to_jsonb(d) ORDER BY evaluation_id,operator_ordinal),'[]') FROM trade.es_daily_strategy_operator_decision d),
 'groups',(SELECT coalesce(jsonb_agg(to_jsonb(g) ORDER BY group_id),'[]') FROM trade.es_daily_strategy_selection_group g),
 'projectionEvents',(SELECT coalesce(jsonb_agg(to_jsonb(p) ORDER BY stream,revision),'[]') FROM trade.es_daily_strategy_projection_event p),
 'projectionSources',(SELECT coalesce(jsonb_agg(to_jsonb(p) ORDER BY stream),'[]') FROM trade.es_daily_strategy_projection_source p),
 'committedEvents',(SELECT coalesce(jsonb_agg(jsonb_build_object('stream',s.eventstream,'streamversion',e.streamversion,'eventversion',e.eventversion,'eventTypeName',n.eventtypename,'eventpayload',encode(e.eventpayload,'hex')) ORDER BY s.eventstream,e.streamversion),'[]') FROM event_log e JOIN event_stream_id s USING(eventstreamid) JOIN event_name_id n USING(eventnameid) JOIN trade.es_daily_strategy_projection_event p ON p.stream=s.eventstream AND p.revision=e.streamversion));
COMMIT;
'@
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'source-owned-audit.json'),(Query-ReadOnly $sql))
$after=Invoke-RestMethod "$base/status" -Headers $headers
if($after.currentRun.runId-ne$status.currentRun.runId-or$after.currentRun.generation-ne$Generation-or$after.currentRun.revision-ne$status.currentRun.revision){throw 'Run changed during capture; no verified archive produced.'}
Write-Json 'status-after.json' $after
& python (Join-Path $PSScriptRoot 'verify.py') --create $OutputDirectory
if($LASTEXITCODE-ne0){throw 'Archive verification failed; captured evidence retained.'}
