using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public static partial class EsDailySnapshotRiskInputCodec
{
 static void ValidateProtection(EsDailySnapshotRiskInputEnvelope input)
 {
  var p=input.Protection!;
  if(p.Schema=="EsDailySnapshotProtectionProof.Ram.v2"){ValidateRamProtection(input,p);return;}
  var cut=input.Snapshot.ObservationCut.Value;var instrument=input.Snapshot.InstrumentSession.Value;var source=p.Signal;
  var f=source?.Frame??throw new InvalidDataException("Legacy committed source frame required.");
  if(source is null||p.RamSignal is not null)throw new InvalidDataException("Legacy protection requires a real committed source frame.");
  if(p.JournalReadLimits is null)throw new InvalidDataException("Explicit bounded financial source-read recipe required.");p.JournalReadLimits.Validate();
  long? Number(EsDailyField<EsDailyNumber>? value)=>value is{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,ExactText:{} text}}&&long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var n)?n:null;
  if(p.Schema!="EsDailySnapshotProtectionProof.v1"||p.EvaluationId!=input.EvaluationId||p.SnapshotHash!=input.Snapshot.SnapshotHash||p.GrantId==Guid.Empty||p.FinancialOwnerGeneration==Guid.Empty||string.IsNullOrWhiteSpace(p.ClockDomain)||p.MaximumTimerRegistrations<=0||p.MaximumCallbacksPerAdvance<=0||
   source.JournalEpoch==Guid.Empty||source.FramesObservedId==Guid.Empty||source.FramesObservedRevision<=0||f.Ordinal<=0||f.SourceUnqualified||f.OriginalNativeObservationId is null||f.OriginalNativeObservationId==Guid.Empty||f.OriginalNativeEpoch is null||f.OriginalNativeEpoch==Guid.Empty||
   cut?.SourceEpoch is not{Status:EsDailyFieldStatus.Present,Value:{} epochText}||!Guid.TryParse(epochText,out var epoch)||epoch!=f.OriginalNativeEpoch||Number(cut.SourceOrdinal)!=f.OriginalNativeOrdinal||Number(cut.ExchangeEventNs)!=f.EventNs||
   instrument?.Contract.Value!=source.Session.Contract||!DateOnly.TryParseExact(instrument.ValueDate.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)||date!=source.Session.Date)
   throw new InvalidDataException("Snapshot protection source/clock/financial-owner proof conflicts with original input.");
 }
 static void ValidateRamProtection(EsDailySnapshotRiskInputEnvelope input,EsDailySnapshotProtectionProof p)
 {
  var s=p.RamSignal??throw new InvalidDataException("RAM protection signal required.");
  var identity=s.Identity;identity.Validate();var f=s.Frame;var cut=input.Snapshot.ObservationCut.Value;
  long? Number(EsDailyField<EsDailyNumber>? value)=>value is{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,ExactText:{} text}}&&long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var n)?n:null;
  if(p.Signal is not null||p.JournalReadLimits is not null||p.EvaluationId!=input.EvaluationId||p.SnapshotHash!=input.Snapshot.SnapshotHash||
    p.GrantId==Guid.Empty||p.FinancialOwnerGeneration==Guid.Empty||string.IsNullOrWhiteSpace(p.ClockDomain)||p.MaximumTimerRegistrations<=0||p.MaximumCallbacksPerAdvance<=0||
    identity.RunId==Guid.Empty||identity.SourceEpoch==Guid.Empty||identity.Session.ScopeId!=identity.RunId||s.Sequence<=0||s.Sequence!=f.Ordinal||f.SourceEpoch!=identity.SourceEpoch||
    f.Contract!=identity.Session.Contract||f.Date!=identity.Session.Date||f.SourceUnqualified||s.AvailableNs<f.EventNs||
    cut?.SourceEpoch is not{Status:EsDailyFieldStatus.Present,Value:{} epochText}||!Guid.TryParse(epochText,out var epoch)||epoch!=identity.SourceEpoch||Number(cut.SourceOrdinal)!=s.CalculationSourceOrdinal||Number(cut.ExchangeEventNs)!=f.EventNs||
    input.Snapshot.InstrumentSession.Value?.Contract.Value!=identity.Session.Contract||!DateOnly.TryParseExact(input.Snapshot.InstrumentSession.Value?.ValueDate.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)||date!=identity.Session.Date)
   throw new InvalidDataException("RAM source/protection proof conflicts with captured input.");
 }
}
