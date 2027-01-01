using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed partial class LivePreparedSession
{
 public static void ValidateFacts(LiveSessionPreparationManifest m,ImmutableArray<EsDailyStrategySnapshot> templates,EsDailySnapshotAuxiliaryPublication auxiliary,ImmutableArray<FuturesEmaSourceObservation> publications,EsDailyFrozenInputs frozen,DateTimeOffset now)
 {
  var date=m.SessionDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
  if(templates.Length!=4||templates.Select(t=>t.Identity.StrategyCode).Distinct().Count()!=4||auxiliary.Namespace!=m.Namespace||auxiliary.EvaluationScopeId!=m.EvaluationScope||auxiliary.Contract!=m.Contract||auxiliary.SessionDate!=date||auxiliary.AvailableNs>m.CapturedAtNs||auxiliary.EffectiveFromNs>m.CapturedAtNs||auxiliary.Targets.Count!=4)throw Missing("Current preparation targets or publication scope conflict.");
  long open=0;foreach(var t in templates){var i=t.InstrumentSession.Value;
   if(i is null||i.Contract.Value!=m.Contract||i.ValueDate.Value!=date||i.IsTradingSession.Value?.Value!=true||string.IsNullOrWhiteSpace(i.CalendarId.Value)||!TryLong(i.RthStartNs,out var start)||!TryLong(i.FlattenNs,out var end)||end<=start||t.Configuration.Value is null||t.Catalog.Value is null||t.WaveFinancialInput is not null||t.FinancialObservation.Value is not null)throw Missing("Genuine current session/calendar and nonfinancial configured template required.");
   if(open!=0&&open!=start)throw Missing("Templates disagree on session open.");open=start;
   if(t.Identity.Namespace!=m.Namespace||t.Identity.EvaluationScopeId!=m.EvaluationScope)throw Missing("Template scope differs.");
  }
  if(!frozen.Atr.IsUsableAt(m.Contract,now.UtcDateTime)||frozen.AtrValueDate!=m.SessionDate||frozen.Observation.EmaObservationId==Guid.Empty||frozen.Observation.EmaBarEndUtc is not{} bar||frozen.Observation.EmaPublishedAtUtc is not{} published||bar.Kind!=DateTimeKind.Utc||published.Kind!=DateTimeKind.Utc||published>now.UtcDateTime||bar>now.UtcDateTime||published<bar||frozen.Observation.Ema20 is null||frozen.Observation.Ema50 is null||frozen.Observation.Ema200 is null)throw Missing("Current completed EMA/ATR cohort missing, stale, future or foreign.");
  var ema=publications.SingleOrDefault(p=>p.Signal.Metadata.ObservationId.Value==frozen.Observation.EmaObservationId);
  if(ema is null||ema.OriginalEventId==Guid.Empty||ema.Signal.Metadata.ContractId!=m.Contract||ema.Signal.Metadata.ValueDate!=m.SessionDate||!ema.Signal.IsWarm||ema.Signal.IsProvisional||!ema.Signal.Metadata.IsValid||ema.Signal.Metadata.SchemaVersion<1||string.IsNullOrWhiteSpace(ema.Signal.Metadata.CalculationVersion)||ema.AvailableAtUtc>now||ema.OriginalReceivedOn.Kind!=DateTimeKind.Utc||ema.Observation.IntervalEndUtc.UtcDateTime!=bar||ema.Signal.Ema20!=frozen.Observation.Ema20||ema.Signal.Ema50!=frozen.Observation.Ema50||ema.Signal.Ema200!=frozen.Observation.Ema200)throw Missing("Frozen cohort has no matching genuine warm EMA receipt.");
  foreach(var p in publications)if(p.OriginalEventId==Guid.Empty||p.Signal.Metadata.ContractId!=m.Contract||p.Signal.Metadata.ValueDate>m.SessionDate||p.AvailableAtUtc>now||p.PublishedAtUtc is not{} at||at>p.AvailableAtUtc||p.Signal.Metadata.CalculatedAtUtc>p.AvailableAtUtc||p.Signal.Metadata.CalculationVersion?.Contains("HistoricalModeled",StringComparison.OrdinalIgnoreCase)==true)throw Missing("Historical-modeled, future or foreign indicator receipt.");
 }
}
