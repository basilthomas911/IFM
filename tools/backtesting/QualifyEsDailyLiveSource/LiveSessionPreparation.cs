using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace IFM.Qualification.EsDailyLiveSource;
/// <summary>Cold binary loading only. File pins are not proof of continuity with a future network stream.</summary>
public sealed partial class LivePreparedSession
{
 public static LivePreparedSession Load(string path,TimeProvider clock,string? expectedSha256=null)
 {
  ArgumentNullException.ThrowIfNull(clock);if(expectedSha256 is null)throw Missing("An external manifest pin is required.");
  var m=ReadPinned<LiveSessionPreparationManifest>(path,expectedSha256);ValidateManifest(m,clock.GetUtcNow());
  if(m.ExchangeCalendar is null)throw Missing("An explicit pinned exchange calendar is required for live preparation.");
  var calendar=Read<LiveExchangeCalendarInput>(m.ExchangeCalendar).Create();if(!calendar.IsTradingDate(m.SessionDate))throw Missing("Prepared session is closed by its explicit exchange calendar.");
  var reference=Read<LiveCurrentInstrumentReference>(m.CurrentReference);
  if(reference.Contract!=m.Contract||reference.RawSymbol!=m.RawSymbol||reference.PublisherId!=m.PublisherId||reference.InstrumentId!=m.InstrumentId||reference.SessionDate!=m.SessionDate||reference.CapturedAtNs>m.CapturedAtNs||reference.CapturedAtNs<=0||string.IsNullOrWhiteSpace(reference.OwningSource)||string.IsNullOrWhiteSpace(reference.OriginalIdentity))throw Missing("Current owning instrument reference conflicts.");
  var templates=m.Templates.Select(Read<EsDailyStrategySnapshot>).ToImmutableArray();var aux=Read<EsDailySnapshotAuxiliaryPublication>(m.Auxiliary);
  var trades=m.PrefixCommandChunks.SelectMany(p=>Read<ImmutableArray<LivePrefixTrade>>(p)).ToImmutableArray();var cohorts=Read<ImmutableArray<LivePrefixCohort>>(m.PrefixCohorts);
  var ema=m.EmaPublications.Select(Read<FuturesEmaSourceObservation>).ToImmutableArray();var atr=m.AtrPublications.Select(Read<FuturesAtrSourceObservation>).ToImmutableArray();var frozen=Read<EsDailyFrozenInputs>(m.FrozenInputs);
  ValidateFacts(m,templates,aux,ema,frozen,clock.GetUtcNow());
  // Independently decoded artifacts do not preserve shared object references. Prepare
  // the same effective graph the normal auxiliary capture will supply to evaluation.
  templates=PrepareResidentTemplates(m,templates,aux);
  var prepared=new LivePreparedSession(m,templates,aux,trades,cohorts,ema,atr,frozen){Calendar=calendar};
  if(m.Bootstrap is{} bootstrap)prepared.Bootstrap=Read<LiveOwnerBootstrapProvenance>(bootstrap);
  if(ema.Any(p=>p.Signal.Metadata.CalculationVersion.StartsWith(NativeReplayLiveCurrentFactsCapture.BootstrapModel,StringComparison.Ordinal))&&
     (prepared.Bootstrap is not{} provenance||provenance.Model!=NativeReplayLiveCurrentFactsCapture.BootstrapModel||trades.IsDefaultOrEmpty||provenance.NativeOwnerStartNs!=trades[0].EventNs||provenance.OriginalSdkEpoch==Guid.Empty||provenance.OriginalSdkEpoch==m.Epoch||provenance.ReplayStartNs<=0||provenance.ReplayStartNs>provenance.NativeOwnerStartNs))throw Missing("Historical bootstrap requires its exact isolated-owner provenance and distinct original SDK epoch.");
  prepared.ValidateCompactPrefix();prepared.ValidateAtrPublications(clock.GetUtcNow());return prepared;
 }
 public static ImmutableArray<EsDailyStrategySnapshot> PrepareResidentTemplates(LiveSessionPreparationManifest manifest,
  ImmutableArray<EsDailyStrategySnapshot> templates,EsDailySnapshotAuxiliaryPublication auxiliary)
 {
  EsDailyRuntimeHotPathScope.RequireBoundary("Live.Preparation.ResidentTemplateBinding");
  return templates.Select(template=>EsDailySnapshotAuxiliaryCapture.Apply(template,
   new EsDailySnapshotCaptureTrigger(manifest.Namespace,manifest.EvaluationScope,Guid.Empty,
    EventNs:manifest.CapturedAtNs,KnowledgeCutNs:manifest.CapturedAtNs,InstrumentFacts:template.InstrumentSession),[auxiliary])).ToImmutableArray();
 }
 public EsDailyTypedWorkflowSession CreateResident(TimeProvider clock){var c=new EsDailyRuntimePreparedContext(Templates);return new(c,new EsDailyRuntimePreparedPolicies(c),()=>Ns(clock.GetUtcNow()),"PhysicalUtc.IsolatedLiveNativeProducer.v1");}
 public static void ValidateManifest(LiveSessionPreparationManifest m,DateTimeOffset now)
 {
  var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
  if(m.Version!=Version||m.Contract.Length!=10||!m.Contract.StartsWith("ES",StringComparison.Ordinal)||string.IsNullOrWhiteSpace(m.RawSymbol)||m.PublisherId==0||m.InstrumentId==0||m.Epoch==Guid.Empty||m.Scope==Guid.Empty||string.IsNullOrWhiteSpace(m.Namespace)||string.IsNullOrWhiteSpace(m.EvaluationScope)||m.SessionDate!=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,eastern).DateTime)||m.CapturedAtNs<=0||m.CapturedAtNs>Ns(now)||m.ValidUntilNs<Ns(now)||m.ValidUntilNs<=m.CapturedAtNs||m.Templates.IsDefaultOrEmpty||m.Templates.Length!=4||m.PrefixCommandChunks.IsDefaultOrEmpty||m.EmaPublications.IsDefaultOrEmpty||m.AtrPublications.IsDefaultOrEmpty)throw Missing("Current date/instrument, finite validity and all four templates are required.");
 }
 public static T Read<T>(LivePreparationArtifact file){if(file is null||string.IsNullOrWhiteSpace(file.OwningSource)||string.IsNullOrWhiteSpace(file.CaptureIdentity))throw Missing("Each artifact requires owning source and capture identity.");return ReadPinned<T>(file.Path,file.Sha256);}
 static T ReadPinned<T>(string path,string sha){if(!Path.IsPathFullyQualified(path)||!File.Exists(path)||!HashText(sha))throw Missing("Pinned absolute artifact missing.");var length=new FileInfo(path).Length;if(length<=0||length>EsDailyBinaryAuditCodec.MaximumPayloadBytes)throw Missing("Cold binary payload size exceeded.");var bytes=File.ReadAllBytes(path);if(!Convert.ToHexStringLower(SHA256.HashData(bytes)).Equals(sha,StringComparison.OrdinalIgnoreCase))throw Missing("Pinned preparation bytes changed.");return EsDailyBinaryAuditCodec.Decode<T>(bytes);}
 static bool HashText(string? value)=>value?.Length==64&&value.All(Uri.IsHexDigit);
 static bool TryLong(EsDailyField<EsDailyNumber> f,out long value){value=0;return f.Status==EsDailyFieldStatus.Present&&f.Value?.NumericType==EsDailyNumericType.Int64&&long.TryParse(f.Value.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out value);}
 static long Ns(DateTimeOffset v)=>checked((v.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
 static InvalidDataException Missing(string text)=>new("IN04.LIVE.PREPARATION_UNAVAILABLE: "+text);
}

