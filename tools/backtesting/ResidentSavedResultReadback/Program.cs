using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
if(args.Length!=9)throw new ArgumentException("package-root results-root saved-output.json audit-metadata.json run-id generation expected-groups proof.json expected-source-payload-sha256");
var package=Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(package,n.Name+".dll"));
await Verify.Run(args);
static class Verify
{
 static void Require(bool value,string code){if(!value)throw new InvalidDataException(code);}
 static string Text(JsonElement e,string key)=>e.GetProperty(key).GetString()!;
 static int Number(JsonElement e,string key)=>e.GetProperty(key).GetInt32();
 static string Hash(string path){using var file=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(file));}
 [MethodImpl(MethodImplOptions.NoInlining)]public static async Task Run(string[] args)
 {
  var run=Guid.Parse(args[4]);var generation=long.Parse(args[5]);var expected=int.Parse(args[6]);Require(expected is>0 and<=4096,"Expected group bound invalid");
  Require(args[8].Length==64&&args[8].All(char.IsAsciiHexDigitLower),"Expected original payload hash invalid");
  var json=EsDailySnapshotJson.CreateOptions();var saved=JsonSerializer.Deserialize<BacktestingResidentOutput>(File.ReadAllBytes(args[2]),json)??throw new InvalidDataException("Saved output missing");
  Require(saved.Run.RunId==run&&saved.Run.Generation==generation&&saved.Run.IsTerminal&&saved.SaveState=="Saved"&&saved.SavedArtifact is not null,"Saved result scope/state mismatch");
  Require(saved.ExecutionOutcome=="Completed"&&saved.FinancialStatus is{MaterialStarted:true,ReleaseQualified:true}&&saved.AuditStatus is{Phase:"Complete",Dropped:0,Unconfirmed:0,PendingGroups:0},"Actual financial/audit completion unavailable");
  var epoch=saved.FinancialStatus!.SourceEpoch;Require(saved.FinancialStatus.RunId==run,"Financial run scope mismatch");
  using var auditDoc=JsonDocument.Parse(File.ReadAllBytes(args[3]));var audit=auditDoc.RootElement;
  Require(Text(audit,"schema")=="IFM.NormalResidentAuditMetadata.v1"&&audit.GetProperty("runId").GetGuid()==run&&audit.GetProperty("sourceEpoch").GetGuid()==epoch&&Text(audit,"database")=="ifm_ram_"+run.ToString("N"),"Audit database/run/epoch mismatch");
  var signals=audit.GetProperty("signals").EnumerateArray().ToDictionary(x=>Text(x,"evaluation_id"));
  var decisions=audit.GetProperty("decisions").EnumerateArray().ToDictionary(x=>Text(x,"decision_id"));
  var groups=audit.GetProperty("groups").EnumerateArray().ToDictionary(x=>Text(x,"group_id"));
  Require(signals.Count==expected*4&&decisions.Count>=signals.Count&&decisions.Count<=signals.Count*5&&groups.Count<=expected,"Actual audit group/snapshot/decision count mismatch");
  var capturedGroups=signals.Values.Select(s=>Text(s,"group_id")).ToHashSet(StringComparer.Ordinal);
  Require(capturedGroups.Count==expected&&groups.Keys.All(capturedGroups.Contains),"Actual snapshot/selection group association mismatch");
  var seenSnapshots=new HashSet<string>(StringComparer.Ordinal);var seenDecisions=new HashSet<string>(StringComparer.Ordinal);var seenGroups=new HashSet<string>(StringComparer.Ordinal);
  var risk=new Dictionary<Guid,(string Evaluation,string Snapshot,string Hash)>();var byStrategy=new Dictionary<string,int>();
  var limits=new EsDailyCanonicalLimits(128,1048576,100000);var batches=0;var snapshotCount=0;var decisionCount=0;
  using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
  var header=await BacktestingResidentArchiveReader.ReadAsync(Path.GetFullPath(args[1]),run,generation,saved.SavedArtifact!, (batch,token)=>
  {
   Require(batch.Sequence==++batches&&batch.Snapshots.Length==4&&batch.Decisions.Length is>=4 and<=20,"Archive original batch count/order mismatch");
   Require(batch.Snapshots.Select(s=>s.Identity.StrategyCode).Distinct().Count()==4,"Archive four-strategy roster mismatch");
   foreach(var snapshot in batch.Snapshots)
   {
    var id=snapshot.Identity;Require(seenSnapshots.Add(id.EvaluationId)&&signals.TryGetValue(id.EvaluationId,out _),"Missing/duplicate/foreign archived snapshot");var row=signals[id.EvaluationId];
    Require(id.EvaluationScopeId==run.ToString("D")&&Text(row,"scope_id")==id.EvaluationScopeId&&Text(row,"source_epoch")==epoch.ToString("D")&&Text(row,"recording_state")=="Complete","Snapshot source/run/finalization mismatch");
    Require(Text(row,"snapshot_id")==id.SnapshotId&&Text(row,"group_id")==id.GroupId&&Text(row,"strategy_code")==id.StrategyCode.ToString()&&Text(row,"snapshot_hash")==snapshot.SnapshotHash,"Archive/database snapshot identity/hash mismatch");
    Require(Guid.TryParse(snapshot.ObservationCut.Value?.SourceEpoch.Value,out var actualEpoch)&&actualEpoch==epoch&&EsDailySnapshotWire.Hash(snapshot,limits)==snapshot.SnapshotHash,"Archived snapshot content/source commitment mismatch");
    var actualPrefix=batch.Decisions.Where(d=>d.Identity==id).ToArray();var workflowFailure=batch.WorkflowFailures.GetValueOrDefault(id.SnapshotId);
    Require(EsDailyProcessedDecisionSequence.Valid(actualPrefix,legacyFiveSlots:batch.DecisionSequenceVersion==1,workflowFailure:workflowFailure),"Missing, continued-after-terminal or nonterminal archived decision prefix");
    var storedRefs=row.GetProperty("processed_results").Deserialize<EsDailyResultReference[]>(json)??[];
    Require(storedRefs.Length==actualPrefix.Length&&EsDailyProcessedDecisionSequence.OrderedReferences(System.Collections.Immutable.ImmutableArray.CreateRange(storedRefs),Text(row,"final_schema_major")=="1"),"Finalized actual prefix reference count/order mismatch");
    for(var i=0;i<actualPrefix.Length;i++)Require(storedRefs[i].DecisionId==actualPrefix[i].DecisionId&&storedRefs[i].ContentSha256==Text(decisions[actualPrefix[i].DecisionId],"content_hash"),"Finalized actual decision reference mismatch");
    var storedFailure=row.GetProperty("workflow_failure").ValueKind==JsonValueKind.Null?null:row.GetProperty("workflow_failure").Deserialize<EsDailyWorkflowFailure>(json);
    Require(storedFailure==workflowFailure&&(workflowFailure is null||Text(row,"terminal_state")=="StrategyError"),"Finalized actual workflow boundary failure mismatch");
    byStrategy[id.StrategyCode.ToString()]=byStrategy.GetValueOrDefault(id.StrategyCode.ToString())+1;snapshotCount++;
   }
   foreach(var d in batch.Decisions)
   {
    Require(seenDecisions.Add(d.DecisionId)&&decisions.TryGetValue(d.DecisionId,out _),"Missing/duplicate/foreign archived decision");var row=decisions[d.DecisionId];
    var hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(d,json)),limits);
    Require(Text(row,"evaluation_id")==d.Identity.EvaluationId&&Number(row,"operator_ordinal")== (int)d.Operator&&Text(row,"snapshot_hash")==d.SnapshotHash&&Text(row,"content_hash")==hash,"Archive/database operator identity/content mismatch");
    foreach(var prior in d.PreviousResults)Require(decisions.TryGetValue(prior.DecisionId,out var earlier)&&Number(earlier,"operator_ordinal")== (int)prior.Operator&&Text(earlier,"evaluation_id")==d.Identity.EvaluationId&&Text(earlier,"content_hash")==prior.ContentSha256,"Archived actual decision has a missing/foreign upstream canonical reference");
    if(d.Operator==EsDailyOperator.RiskManagement&&d.BusinessDecision==EsDailyBusinessDecision.RiskApproved&&Guid.TryParse(d.DecisionId,out var riskId))risk.Add(riskId,(d.Identity.EvaluationId,d.Identity.SnapshotId,d.SnapshotHash));
    if(d.GroupEvidence is{} group){Require(groups.TryGetValue(group.GroupId,out var stored)&&Text(stored,"content_hash")==group.ContentHash,"Archive/database selection group hash mismatch");seenGroups.Add(group.GroupId);}
    decisionCount++;
   }
   return ValueTask.CompletedTask;
  },timeout.Token);
  Require(header.Input.SourceManifestSha256==args[8]&&header.Input.StrategyPresetSha256==args[8],"Saved original source/preset payload pin mismatch");
  Require(batches==expected&&snapshotCount==signals.Count&&decisionCount==decisions.Count&&seenGroups.SetEquals(groups.Keys),"Normal archive omitted an audit record/group");
  Require(saved.AuditStatus!.FinalizedSnapshots==snapshotCount,"Saved audit snapshot count mismatch");
  foreach(var row in groups.Values)Require(Text(row,"scope_id")==run.ToString("D"),"Foreign audit selection group scope");
  var events=audit.GetProperty("events").EnumerateArray().ToArray();var sources=audit.GetProperty("sources").EnumerateArray().ToArray();
  Require(events.Length==saved.AuditStatus.CommittedEvents&&sources.Length==expected,"Audit status/committed source count mismatch");
  Require(events.All(e=>Text(e,"projection_state")=="Projected"&&e.GetProperty("diagnostic").ValueKind==JsonValueKind.Null),"Audit projection failure retained");
  var streams=events.Select(e=>Text(e,"stream")).ToHashSet(StringComparer.Ordinal);
  Require(streams.Count==expected&&streams.SetEquals(sources.Select(s=>Text(s,"stream"))),"Audit closed stream-set mismatch");
  var expectedStreams=capturedGroups.Select(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events.EsDailyAuditEventFactory.StreamForGroup);
  Require(streams.SetEquals(expectedStreams),"Audit stream/group association mismatch");
  foreach(var source in sources)
  {
   var revision=source.GetProperty("revision").GetInt64();Require(revision==source.GetProperty("committed_head").GetInt64(),"Audit source did not catch committed head");
   var ordered=events.Where(e=>Text(e,"stream")==Text(source,"stream")).Select(e=>e.GetProperty("revision").GetInt64()).Order().ToArray();
   Require(revision<=100000&&ordered.SequenceEqual(Enumerable.Range(1,checked((int)revision)).Select(i=>(long)i)),"Audit committed revision gap/duplicate");
  }
  var schemas=events.GroupBy(e=>Text(e,"schema_name")).ToDictionary(g=>g.Key,g=>g.Count());
  Require(schemas.GetValueOrDefault("EsDailyStrategySignalDecisionRecorded")==snapshotCount&&schemas.GetValueOrDefault("EsDailyStrategyPipelineDecisionRecorded")==decisionCount&&schemas.GetValueOrDefault("EsDailyStrategyEvaluationFinalized")==snapshotCount,"Audit required event-family counts mismatch");
  Require(header.FinancialStatus is{MaterialStarted:true,ReleaseQualified:true}&&header.FinancialStatus.RunId==run&&header.FinancialStatus.SourceEpoch==epoch,"Saved actual financial owner scope not joined");
  Require(header.FinancialView is{Complete:true,Retired:true}&&header.FinancialView.RunId==run&&header.FinancialView.SourceEpoch==epoch&&header.FinancialView.SignedQuantity==0,"Saved actual financial publication unavailable/not flat");
  var view=header.FinancialView!;
  foreach(var receipt in view.Receipts.Where(r=>r.Effect is "OpeningOrderFilled" or "ClosingOrderFilled"))
  {
   Require(receipt.WorkflowDecisionId is{} workflow&&risk.ContainsKey(workflow),"Filled receipt lacks exact original risk association");var identity=risk[receipt.WorkflowDecisionId!.Value];
   Require(receipt.EvaluationId==identity.Evaluation&&receipt.SnapshotId==identity.Snapshot&&receipt.SnapshotHash==identity.Hash,"Filled receipt original evaluation/snapshot mismatch");
   if(receipt.Effect=="ClosingOrderFilled")Require(!string.IsNullOrWhiteSpace(receipt.ExitReason)&&receipt.ExitObservedNs is>0&&(receipt.ExitSourceOrdinal is null?receipt.ExitOrdinalCoordinate is null:receipt.ExitOrdinalCoordinate=="OwnerMonitorDeliveryOrdinal"),"Actual close reason/time/coordinate not retained");
  }
  var control=typeof(BacktestingResidentArchiveReader).Assembly.Location;
  var report=new{Schema="IFM.NormalSavedResidentArchive.AuditReadback.v1",Passed=true,ReadOnly=true,RunId=run,Generation=generation,SourceEpoch=epoch,ExpectedGroups=expected,Batches=batches,Snapshots=snapshotCount,Decisions=decisionCount,SelectionGroups=seenGroups.Count,Strategies=byStrategy,CommittedAuditEvents=events.Length,AuditSchemas=schemas,ClosedSourceStreams=sources.Length,Archive=saved.SavedArtifact,ResultsRoot=Path.GetFullPath(args[1]),SavedOutputPath=Path.GetFullPath(args[2]),SavedOutputSha256=Hash(args[2]),AuditMetadataPath=Path.GetFullPath(args[3]),AuditMetadataSha256=Hash(args[3]),NormalReaderAssembly=control,NormalReaderSha256=Hash(control),SavedSnapshotRevision=header.Run.Revision,CurrentSavedOutputRevision=saved.Run.Revision,FinancialOwnerActive=header.FinancialStatus!.MaterialStarted,ActualCash=view.CashBalance,ActualPositionState=view.PositionState,ActualSignedQuantity=view.SignedQuantity,FinancialEffects=view.Receipts.GroupBy(r=>r.Effect).ToDictionary(g=>g.Key,g=>g.Count()),ActualCloseReasons=view.Receipts.Where(r=>r.Effect=="ClosingOrderFilled").Select(r=>new{r.DecisionId,r.WorkflowDecisionId,r.OperationId,r.TradeId,r.ExitReason,r.ExitObservedNs,r.ExitSourceOrdinal,r.ExitOrdinalCoordinate}),Replays=0,SaveCalls=0,FinancialActions=0};
  var proof=Path.GetFullPath(args[7]);Require(!File.Exists(proof),"Readback proof already exists; preserve prior evidence");await File.WriteAllTextAsync(proof,JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
  Console.WriteLine(JsonSerializer.Serialize(new{report.Passed,report.RunId,report.Batches,report.Snapshots,report.Decisions,report.CommittedAuditEvents,Proof=proof}));
 }
}
