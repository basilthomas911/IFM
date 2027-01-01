namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
/// <summary>Overlay only supplied fields; partial event contract/date envelopes never erase retained calendar or contract facts.</summary>
public static class EsDailyInstrumentSessionMerge
{
 public static EsDailyField<EsDailyInstrumentSession> Apply(EsDailyField<EsDailyInstrumentSession> current,EsDailyField<EsDailyInstrumentSession>? overlay)
 {
  if(overlay is null)return current;
  if(overlay is not{Status:EsDailyFieldStatus.Present,Value:{} value}||current.Value is not {} old)return overlay;
  return overlay with{SourceReceipt=overlay.SourceReceipt??current.SourceReceipt,Value=old with{
   Contract=Choose(old.Contract,value.Contract),RolloverReceipt=Choose(old.RolloverReceipt,value.RolloverReceipt),RolloverEffectiveNs=Choose(old.RolloverEffectiveNs,value.RolloverEffectiveNs),
   ValueDate=Choose(old.ValueDate,value.ValueDate),CalendarId=Choose(old.CalendarId,value.CalendarId),CalendarVersion=Choose(old.CalendarVersion,value.CalendarVersion),ExchangeTimezone=Choose(old.ExchangeTimezone,value.ExchangeTimezone),
   RthStartNs=Choose(old.RthStartNs,value.RthStartNs),RthEndNs=Choose(old.RthEndNs,value.RthEndNs),IsTradingSession=Choose(old.IsTradingSession,value.IsTradingSession),IsHoliday=Choose(old.IsHoliday,value.IsHoliday),IsShortened=Choose(old.IsShortened,value.IsShortened),Windows=Choose(old.Windows,value.Windows),FlattenNs=Choose(old.FlattenNs,value.FlattenNs),TickSize=Choose(old.TickSize,value.TickSize),Multiplier=Choose(old.Multiplier,value.Multiplier),Currency=Choose(old.Currency,value.Currency)}};
 }
 static EsDailyField<T> Choose<T>(EsDailyField<T> retained,EsDailyField<T> supplied)where T:class=>supplied is{Status:EsDailyFieldStatus.NotCaptured,Value:null}?retained:supplied;
}
