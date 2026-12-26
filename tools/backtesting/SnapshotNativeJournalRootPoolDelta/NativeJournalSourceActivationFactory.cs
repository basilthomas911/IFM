using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotNativeJournalRoot;
public static class NativeJournalSourceActivationFactory
{
 public static ActivateEsDailySessionCommand Create(NativeJournalSourceScope scope,IMarketSessionCalendar calendar)
 {
  if(scope.RunId==Guid.Empty||scope.Generation<=0||scope.NativeEpoch==Guid.Empty||scope.JournalEpoch==Guid.Empty||
   scope.Session.ScopeId!=scope.RunId||!scope.Session.HistoryId.IsValid||scope.Session.SourceLineage!="RawWithInitialBarCalibration.v1"||!calendar.IsTradingDate(scope.Session.Date))
   throw new InvalidDataException("NATIVE.JOURNAL.SOURCE_ACTIVATION_SCOPE");
  var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");var date=scope.Session.Date;
  var open=TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9,30)),eastern);var close=TimeZoneInfo.ConvertTime(calendar.GetSession(date).EndUtc,eastern).TimeOfDay;
  var flatten=TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(close<new TimeSpan(16,0,0)?new TimeOnly(12,45):new TimeOnly(15,55)),eastern);
  return new(){CommandId=Guid.NewGuid(),EntityId=scope.Session,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,scope.Session.Format()),Activation=new(){SourceEpoch=scope.JournalEpoch,CaptureOnly=true,History=new(scope.Session.HistoryId,0,[],[]),RthOpenUtc=open,FlattenUtc=flatten,CalendarVersion="ES.Daily.ExchangeCalendar.v1",SourceResolution="RawTrades.v1"}};
 }
}


