using MessagePack;
using System.Security.Cryptography;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Shared.EventModelActor;

public sealed partial class NativeFactsTests
{
 static readonly DateTime At=new(2026,11,4,14,33,0,DateTimeKind.Utc);
 static readonly DateOnly Date=new(2026,11,4);
 static readonly Guid Native=Guid.Parse("f21d83f0-558a-4a6f-b7ea-07860eeecbdc");
 static readonly EsDailySessionEntityId Session=new(Guid.Parse("497a9553-ab8d-41d5-8451-4d1c41507704"),Date,"ES20261218","RawWithInitialBarCalibration.v1");
 static readonly Guid Journal=Guid.Parse("863a72de-be47-4d3c-8da7-8b732399edeb");
 static GenerateFuturesItiSignalCommand Source(long ordinal=1347)
 {
  var cursor=new FuturesItiSourceCursor("GLBX.MDP3",1,123,Native,ordinal,987,At,At);
  return new(Session.Contract,Date,TimeFrameType.Daily,At,6000.25,0){InputsFrozen=true,SourceCursor=cursor,
   CommandId=EsDailyNativeCommandFactory.SourceIdentity(Session.Contract,Date,cursor),MorningObservation=new(){SourceId=Guid.NewGuid(),TradeUsable=true,ContractVerified=true,Size=7,EventTimestampNanoseconds=(At.Ticks-DateTime.UnixEpoch.Ticks)*100+17}};
 }
 static EsDailySessionCommandState State(bool captureOnly=true)
 {
  var state=new EsDailySessionCommandState();
  var activation=new ActivateEsDailySessionCommand{CommandId=Guid.NewGuid(),EntityId=Session,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,Session.Format()),Activation=new(){SourceEpoch=Journal,CaptureOnly=captureOnly,SourceResolution="RawTrades.v1",RthOpenUtc=At.AddMinutes(-3),FlattenUtc=At.AddHours(6),CalendarVersion="ControlledFixture",History=new(Session.HistoryId,0,[],[]),AccountAlias="ControlledFixture",FundId=101,PortfolioId=7,
   Portfolio=new(Guid.NewGuid(),1,TomasAI.IFM.Domain.Reference.Shared.ParameterSets.ParameterSchemaRegistry.EsDailyPortfolioComponent,new('b',64)),Guard=new(){ForecastMonth=new(2026,11,1),CalculationEventId=Guid.NewGuid()}}};
  Assert.True(activation.Execute(state).Success);return state;
 }
 static ObserveEsDailyFramesCommand Facts()=>EsDailyNativeCommandFactory.CreateFactsOnly(Session,Journal,[Source()],[new(){Atr14=20}],new('a',64));
}
