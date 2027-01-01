using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
public static class BacktestingResidentSavedResultCapture
{
 public static BacktestingResidentSavedResult Capture(BacktestingResidentSaveSnapshot s)
 {
  var epoch=s.SourceEpoch??s.RuntimeView?.SourceEpoch??s.View?.SourceEpoch??s.FinancialStatus?.SourceEpoch??s.AuditStatus?.SourceEpoch??Guid.Empty;
  var ns=s.DurableReferences?.AuditNamespace??s.RuntimeView?.Batches.FirstOrDefault()?.Result.Group.Trigger.Namespace??s.View?.Batches.FirstOrDefault()?.Snapshots.FirstOrDefault()?.Identity.Namespace??"";
  var scope=s.RuntimeView?.Batches.FirstOrDefault()?.Result.Group.Trigger.EvaluationScopeId??s.View?.Batches.FirstOrDefault()?.Snapshots.FirstOrDefault()?.Identity.EvaluationScopeId??s.Run.RunId.ToString("D");
  var progress=s.RuntimeView?.SourceProgress;var count=progress?.ConsumedRows??0;
  var references=s.DurableReferences??new(ns,scope,s.FinancialStatus is null?"":"ifm_ram_"+s.Run.RunId.ToString("N"),epoch){PreparedPayloadSha256=s.Input.SourceManifestSha256,ConsumedSourceRows=count,LastConsumedAvailableNs=count>0?progress!.Source.TradeAt(count-1)?.AvailableNs:null,ExpectedRoutingRecords=s.RuntimeView?.Batches.LongCount(b=>b.Result.Group.Routing is{IsSelected:false})??s.View?.Batches.LongCount(b=>b.Routing?.IsVisibleException==true)??0,ExpectedSnapshots=s.RuntimeView?.Batches.Sum(b=>(long)b.Result.SnapshotCount)??s.View?.Batches.Sum(b=>(long)b.Snapshots.Length)??0,ExpectedDecisions=s.RuntimeView?.Batches.Sum(b=>(long)b.Result.DecisionCount)??s.View?.Batches.Sum(b=>(long)b.Decisions.Length)??0,ExpectedFinalized=s.AuditStatus?.FinalizedSnapshots??0,AuditEncodingVersion=s.AuditStatus?.AuditEncodingVersion??"LegacyJson.v1"};
  if(s.AuditStatus is{} audit&&references.AuditEncodingVersion!=audit.AuditEncodingVersion)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_AUDIT_ENCODING_CONFLICT");
  if(references.AuditEncodingVersion is not("LegacyJson.v1" or "EsDaily.BinaryAudit.MessagePack.v1"))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_AUDIT_ENCODING_UNSUPPORTED");
  if(!s.Run.IsTerminal||s.Run.RunId==Guid.Empty||s.Run.Generation<1||epoch==Guid.Empty||s.PreparedSessionId==Guid.Empty||s.ConfigurationRevision<1||s.Strategies.IsDefaultOrEmpty)throw new InvalidDataException("BACKTEST.RESIDENT.SAVE_SCOPE_INVALID");
  if(references.SourceEpoch!=epoch||references.EvaluationScopeId!=s.Run.RunId.ToString("D")&&references.EvaluationScopeId!="Resident/"+s.Run.RunId.ToString("N")||references.FinancialDatabase!=""&&references.FinancialDatabase!="ifm_ram_"+s.Run.RunId.ToString("N"))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_REFERENCE_SCOPE_INVALID");
  return new(s.Run,s.PreparedSessionId,s.ConfigurationRevision,s.Strategies,s.ExecutionOutcome,s.Result,s.Measurements,s.Input,s.StatusRows.IsDefault?[]:s.StatusRows,epoch,s.PreparedProfileId,references,s.FinancialStatus,s.AuditStatus,s.FinancialView,s.FinancialViewError){SourceSignals=BacktestingResidentSignalCapture.Capture(s.RuntimeView)};
 }
}