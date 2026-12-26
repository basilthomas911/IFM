using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotFinancialNormalRoot;
internal static class FinancialSourceActivationGuard
{
 internal static void Require(FinancialOwnedSubject actual,NativeJournalBinding binding,ActivateEsDailySessionCommand command,string actualDefinitionContract)
 {
  var a=command.Activation;
  if(actual.RunId==Guid.Empty||actual.ClockGeneration==Guid.Empty||actual.SourceJournalEpoch==Guid.Empty||actual.ControlGeneration<=0||binding.RunId!=actual.RunId||binding.ControlGeneration!=actual.ControlGeneration||binding.WorkerGeneration!=actual.ClockGeneration||binding.NativeTradeEpoch==Guid.Empty||binding.JournalEpoch!=actual.SourceJournalEpoch||binding.Session.ScopeId!=actual.RunId||binding.Session.CommandStream!=actual.SourceSessionId||binding.Session.Contract!=actual.Contract||binding.Session.SourceLineage!="RawWithInitialBarCalibration.v1"||binding.InitialAcknowledgedSequence!=0||binding.InitialRawOrdinal!=0||binding.MaximumFrames is <1 or >4096||binding.MaximumCommandsPerFrame is <1 or >64||command.CommandId==Guid.Empty||command.EntityId!=binding.Session||command.Subject!=new ActorSubject(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,binding.Session.Format())||a is null||!a.CaptureOnly||a.SourceEpoch!=binding.JournalEpoch||a.RthOpenUtc.Kind!=DateTimeKind.Utc||a.FlattenUtc.Kind!=DateTimeKind.Utc||a.FlattenUtc<=a.RthOpenUtc||a.History.Id!=binding.Session.HistoryId||a.SourceResolution!="RawTrades.v1"||actualDefinitionContract!=binding.Session.Contract)
   throw new InvalidDataException("FINANCIAL.SOURCE.EXACT_FRESH_CAPTURE_ONLY_RECIPE_REQUIRED");
 }
}

