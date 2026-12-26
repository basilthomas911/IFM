using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public static partial class EsDailySnapshotRiskInputCodec
{
 static void ValidateProtection(EsDailySnapshotRiskInputEnvelope input)
 {
  var p=input.Protection!;var cut=input.Snapshot.ObservationCut.Value;var instrument=input.Snapshot.InstrumentSession.Value;var source=p.Signal;var f=source.Frame;
  if(p.JournalReadLimits is null)throw new InvalidDataException("Explicit bounded financial source-read recipe required.");p.JournalReadLimits.Validate();
  long? Number(EsDailyField<EsDailyNumber>? value)=>value is{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,ExactText:{} text}}&&long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var n)?n:null;
  if(p.Schema!="EsDailySnapshotProtectionProof.v1"||p.EvaluationId!=input.EvaluationId||p.SnapshotHash!=input.Snapshot.SnapshotHash||p.GrantId==Guid.Empty||p.FinancialOwnerGeneration==Guid.Empty||string.IsNullOrWhiteSpace(p.ClockDomain)||p.MaximumTimerRegistrations<=0||p.MaximumCallbacksPerAdvance<=0||
   source.JournalEpoch==Guid.Empty||source.FramesObservedId==Guid.Empty||source.FramesObservedRevision<=0||f.Ordinal<=0||f.SourceUnqualified||f.OriginalNativeObservationId is null||f.OriginalNativeObservationId==Guid.Empty||f.OriginalNativeEpoch is null||f.OriginalNativeEpoch==Guid.Empty||
   cut?.SourceEpoch is not{Status:EsDailyFieldStatus.Present,Value:{} epochText}||!Guid.TryParse(epochText,out var epoch)||epoch!=f.OriginalNativeEpoch||Number(cut.SourceOrdinal)!=f.OriginalNativeOrdinal||Number(cut.ExchangeEventNs)!=f.EventNs||
   instrument?.Contract.Value!=source.Session.Contract||!DateOnly.TryParseExact(instrument.ValueDate.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)||date!=source.Session.Date)
   throw new InvalidDataException("Snapshot protection source/clock/financial-owner proof conflicts with original input.");
 }
}
