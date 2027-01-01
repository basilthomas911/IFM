using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed partial class LivePreparedSession
{
 GenerateFuturesItiSignalCommand CreatePrefixCommand(LivePrefixTrade row)=>CreatePrefixCommand(Contract,SessionDate,PublisherId,InstrumentId,Epoch,row,PrefixCohorts);
 public static GenerateFuturesItiSignalCommand CreatePrefixCommand(string contract,DateOnly date,ushort publisherId,uint instrumentId,Guid epoch,LivePrefixTrade row,IReadOnlyList<LivePrefixCohort> cohorts)
 {
  var cohort=row.CohortIndex>=0&&row.CohortIndex<cohorts.Count?cohorts[row.CohortIndex]:null;
  var at=DateTime.UnixEpoch.AddTicks(row.EventNs/100);var received=DateTime.UnixEpoch.AddTicks(row.ReceiveNs/100);
  var observation=(cohort?.Inputs.Observation??new()) with{SourceId=row.SourceIdentity,EventTimestampNanoseconds=row.EventNs,Size=row.Size,TradeUsable=true,ContractVerified=true};
  return new(contract,date,TimeFrameType.Daily,at,(double)row.Price,0){CommandId=row.SourceIdentity,
   InputsFrozen=true,RequireDailyAtr=true,DailyAtr=cohort?.Inputs.Atr,EsDailyInputs=cohort is null?null:cohort.Inputs with{Observation=observation},MorningObservation=observation,
   InputUnavailableReason=cohort is null?"Original completed indicator cohort was unavailable at this prefix observation.":null,
   VerifiedEpochStart=row.VerifiedEpochStart,SourceCursor=new("GLBX.MDP3",publisherId,instrumentId,epoch,row.Ordinal,row.SourceSequence,at,received)};
 }
 void ValidateCompactPrefix()
 {
  if(PrefixTrades.IsDefaultOrEmpty)throw Missing("Original raw prefix is required.");
  var open=long.Parse(Templates[0].InstrumentSession.Value!.RthStartNs.Value!.ExactText!,System.Globalization.CultureInfo.InvariantCulture);long ordinal=0,prior=0;
  foreach(var row in PrefixTrades){if(row.Ordinal!=ordinal+1||row.EventNs<prior||row.EventNs>Manifest.CapturedAtNs||row.EventNs<=0||row.ReceiveNs<row.EventNs||row.Price<=0||row.Size<=0||row.SourceIdentity==Guid.Empty||row.CohortIndex<0||row.CohortIndex>=PrefixCohorts.Length||row.VerifiedEpochStart!=(ordinal==0)||ordinal==0&&row.EventNs>open)throw Missing("Original prefix raw tuple/epoch start is invalid.");ordinal=row.Ordinal;prior=row.EventNs;
   if(row.CohortIndex>=0){var c=PrefixCohorts[row.CohortIndex];if(c.AvailableNs>row.EventNs||!c.Inputs.Atr.IsUsableAt(Contract,DateTime.UnixEpoch.AddTicks(row.EventNs/100))||c.Inputs.Observation.EmaBarEndUtc is not{} bar||c.Inputs.Observation.EmaPublishedAtUtc is not{} publication||bar>publication||publication>DateTime.UnixEpoch.AddTicks(row.EventNs/100))throw Missing("Prefix cohort was unavailable at its original event cut.");}}
  if(LatestFrozenInputs.Observation.EmaBarEndUtc is not{} end||LatestFrozenInputs.Observation.EmaPublishedAtUtc is not{} at||Ns(new DateTimeOffset(at))>PrefixTail.EventNs||Ns(new DateTimeOffset(end))>PrefixTail.EventNs||Ns(new DateTimeOffset(LatestAtr.CalculatedAtUtc))>PrefixTail.EventNs)throw Missing("The latest cohort is future information at the prefix/live boundary.");
 }
 void ValidateAtrPublications(DateTimeOffset now)
 {
  var matches=AtrPublications.Where(p=>p.Signal.Metadata.SourceSequence==LatestAtr.SourceSequence).ToArray();
  if(matches.Length!=1)throw Missing("An exact original ATR source sequence receipt is required.");var p=matches[0];var s=p.Signal;
  if(p.OriginalEventId==Guid.Empty||s.Metadata is null||s.Metadata.ContractId!=Contract||s.Metadata.ValueDate!=SessionDate||!s.IsWarm||s.PeriodLength!=14||s.TimePeriod!=TimeFrameType.FiveMinutes||!s.Metadata.IsValid||s.Metadata.SchemaVersion<1||s.Metadata.SourceSequence<=0||s.AtrValue!=LatestAtr.Value||s.Metadata.MarketDataAsOfUtc.UtcDateTime!=LatestAtr.ObservedAtUtc||s.Metadata.CalculatedAtUtc.UtcDateTime!=LatestAtr.CalculatedAtUtc||s.Metadata.ObservationId.Value!=LatestFrozenInputs.Observation.EmaObservationId||p.OriginalBarEndUtc?.UtcDateTime!=LatestFrozenInputs.Observation.EmaBarEndUtc||p.AvailableAtUtc>now||p.PublishedAtUtc>p.AvailableAtUtc||s.Metadata.CalculationVersion.Contains("HistoricalModeled",StringComparison.OrdinalIgnoreCase))throw Missing("Original warm completed ATR14 provenance is unavailable or conflicts.");
 }
 /// <summary>A static bounded cohort is admitted only until the next five-minute completion is required.</summary>
 public void RequireObservationWindow(DateTimeOffset now,TimeSpan duration)
 {
  var end=LatestFrozenInputs.Observation.EmaBarEndUtc??throw Missing("Current completed bar end is missing.");
  if(duration<=TimeSpan.Zero||duration>TimeSpan.FromSeconds(120)||now.UtcDateTime<end||now.UtcDateTime+duration>=end.AddMinutes(5)||Ns(now+duration)>Manifest.ValidUntilNs)throw Missing("Refresh current preparation: the full observation must fit before the next required completed cohort.");
 }
}
