using MessagePack;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Portfolio.Shared.Queries;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Common;
/// <summary>Read-only trade workspace authority for isolated tests. No order,
/// financial command, live subscription or real database is constructed.</summary>
internal sealed partial class TradeWorkspaceResponder {
 string mode="Disabled";
 bool hideBaseContracts;
 public string Mode{get=>mode;set{if(value=="HideBaseContracts"){hideBaseContracts=true;return;}hideBaseContracts=false;if(value is "ResetCommands" or "ResetEmptyCommands"){ResetCommands();if(value=="ResetEmptyCommands")tradeRows.Clear();mode="Commands";}else if(value=="CommitPending"){deferred?.Invoke();deferred=null;mode="Commands";}else mode=value;}}
 public bool Handles(string subject)=>Mode!="Disabled"&&(subject.StartsWith("Query.PortfolioQuery.GetPortfolios.",StringComparison.Ordinal)||subject.StartsWith("Query.PortfolioFundQuery.GetFundBaseContracts.",StringComparison.Ordinal)||subject.StartsWith("Query.PortfolioFundQuery.GetFunds.",StringComparison.Ordinal)||subject.StartsWith("Query.PortfolioFundQuery.GetFundOrderTradeActions.",StringComparison.Ordinal)||subject.StartsWith("Query.PortfolioFundQuery.GetFundOrdersPage.",StringComparison.Ordinal)||subject.StartsWith("Query.PortfolioFundQuery.GetFundOrderTradesPage.",StringComparison.Ordinal)||subject.StartsWith("Query.PortfolioFundQuery.GetFundOrderByOrderId.",StringComparison.Ordinal)||subject.StartsWith("Function.SeedAllocationFunction.AllocateSeedId.",StringComparison.Ordinal)||subject.StartsWith("Command.PortfolioFundCommand.",StringComparison.Ordinal)
     || ManualMode && subject is ("Query.PortfolioQuery.GetPortfolio.1" or "Query.PortfolioQuery.GetPortfolioRevision.1"));
 public static readonly FundOrderProjectionReadModel Order=new(){PortfolioId=1,FundId=2,OrderId=123,Status="Draft",CreatedOnUtc=StrategyFixtures.At,CreatedBy="Fixture",AggregateVersion=7,Origin=CompositionOrigin.ManualUi,OperatorReference="Native workspace fixture"};
 public static readonly FundOrderTradeProjectionReadModel Trade=new(){PortfolioId=1,FundId=2,OrderId=123,TradeId=456,TradeFamily="ShortIronCondor",TradeType="ShortIronCondor",TradeState="NewTrade",TradeAction="Sell",PrimaryTrade=true,BaseContractSymbol="ES",BaseContractId="ESZ6",UnderlyingRoot="ES",RequestedTradeDate=new(2026,10,26),CreatedOnUtc=StrategyFixtures.At,CreatedBy="Fixture",AggregateVersion=8};
 public byte[] Handle(string subject,byte[] bytes){
  var options=MessagePackBinarySerializer.Options;
  byte[] Result<T>(T value)=>MessagePackSerializer.Serialize(new ServiceResult<T>{Success=true,ErrorMessage="",Value=value},options);
  void Check(object query){
   var type=query.GetType();
   if(type.GetProperty("Subject")!.GetValue(query)!.ToString()!=subject||type.GetProperty("RequestedOnUtc")!.GetValue(query) is not DateTime at||!DesktopFixtureMode.Clock(at,StrategyFixtures.At)||type.GetProperty("CorrelationId")!.GetValue(query) is not Guid correlation||correlation==Guid.Empty||type.GetProperty("Access")!.GetValue(query) is not PortfolioAccessContext access||!(access.Roles is ["PortfolioReader"] || query is GetFundOrderTradeActionsQuery && access.Roles is ["PortfolioAdministrator"]))throw new InvalidDataException("Incorrect native trade query metadata");
  }
  try{
   if(subject.StartsWith("Command.",StringComparison.Ordinal))return Command(subject,bytes);
   if(subject.StartsWith("Function.SeedAllocationFunction.AllocateSeedId.",StringComparison.Ordinal)){
    var q=MessagePackSerializer.Deserialize<TomasAI.IFM.Domain.Reference.Shared.SeedAllocation.AllocateSeedIdCommand>(bytes,options);
    if(q.Subject.ToString()!=subject||q.SeedType!="TradeId"||q.EntityId.Format()!=q.CommandId.ToString("N"))throw new InvalidDataException("Incorrect trade identity allocation");
    return Result(FunctionResult<TomasAI.IFM.Domain.Reference.Shared.SeedAllocation.SeedAllocationCompletedEvent,
        TomasAI.IFM.Domain.Reference.Shared.SeedAllocation.SeedAllocationFailedEvent>.Complete(new()
        {
            CommandId = q.CommandId, Id = q.CommandId, EntityId = q.EntityId,
            Subject = q.Subject, SeedType = q.SeedType, Value = ++nextTrade
        }));
   }
   if(subject.StartsWith("Query.PortfolioQuery.GetPortfolios.",StringComparison.Ordinal)){
    var q=MessagePackSerializer.Deserialize<GetPortfoliosQuery>(bytes,options);Check(q);
    if(q.PageSize!=200||q.State!=(int)PortfolioOperatingState.Active)throw new InvalidDataException("Incorrect active Portfolio query");
    return Result(new PortfolioPage<PortfolioReadModel>{Items=[PortfolioFixtures.Portfolio],PageSize=200});
   }
   if(subject=="Query.PortfolioQuery.GetPortfolio.1"){
    var query=MessagePackSerializer.Deserialize<GetPortfolioQuery>(bytes,options);Check(query);
    if(query.PortfolioId!=1)throw new InvalidDataException("Incorrect prepared parent Portfolio");
    return Result(PortfolioFixtures.Portfolio);
   }
   if(subject=="Query.PortfolioQuery.GetPortfolioRevision.1"){
    var query=MessagePackSerializer.Deserialize<GetPortfolioRevisionQuery>(bytes,options);Check(query);
    if(query.PortfolioId!=1)throw new InvalidDataException("Incorrect prepared parent revision");
    return Result(new PortfolioAggregateRevision{PortfolioId=1,Revision=3,SourceEventId=30});
   }
   if(subject.StartsWith("Query.PortfolioFundQuery.GetFundBaseContracts.",StringComparison.Ordinal)){
    var q=MessagePackSerializer.Deserialize<GetFundBaseContractsQuery>(bytes,options);Check(q);
    if(q.PortfolioId!=1||q.FundId!=2)throw new InvalidDataException("Incorrect Fund contract scope");
    var contracts=PortfolioResponder.BaseContracts(PortfolioFixtures.Fund);
    return Result(hideBaseContracts?contracts with{Contracts=[]}:contracts);
   }
   if(subject.StartsWith("Query.PortfolioFundQuery.GetFunds.",StringComparison.Ordinal)){
    var q=MessagePackSerializer.Deserialize<GetFundsQuery>(bytes,options);Check(q);
    if(q.PortfolioId!=1||q.PageSize!=200||q.State is not null)throw new InvalidDataException("Incorrect Fund query");
    return Result(new PortfolioPage<FundMandateReadModel>{Items=Mode=="LatestInactive"?[PortfolioFixtures.Fund,PortfolioFixtures.Fund with{FundMandateVersion=2,OperatingState=FundOperatingState.Paused}]:[PortfolioFixtures.Fund],PageSize=200});
   }
   if(subject.StartsWith("Query.PortfolioFundQuery.GetFundOrderTradeActions.",StringComparison.Ordinal)){
    var q=MessagePackSerializer.Deserialize<GetFundOrderTradeActionsQuery>(bytes,options);Check(q);
    if(Mode=="ActionReadUnavailable")throw new InvalidDataException("Fixture action eligibility unavailable");
    var selectedOrder=q.OrderId==0?null:ManualMode?orders.GetValueOrDefault(q.OrderId):Order;
    FundOrderTradeProjectionReadModel[] selectedTrades=[];
    if(q.OrderId!=0){
     var page=new GetFundOrderTradesPageQuery { Subject=new(TomasAI.IFM.Shared.EventModelActor.ActorType.Query,GetFundOrderTradesPageQuery.Actor,GetFundOrderTradesPageQuery.Verb,q.OrderId.ToString()),
      OrderId=q.OrderId,PageSize=200,CorrelationId=q.CorrelationId,RequestedOnUtc=q.RequestedOnUtc,Access=PortfolioAccessContext.Reader(q.Access.Principal)};
     selectedTrades=MessagePackSerializer.Deserialize<ServiceResult<PortfolioPage<FundOrderTradeProjectionReadModel>>>(Handle(page.Subject.ToString(),MessagePackSerializer.Serialize(page,options)),options).Value!.Items;
    }
    var actions=TomasAI.IFM.Domain.Portfolio.Fund.FundOrderActionPolicy.Evaluate(q.PortfolioId,q.FundId,selectedOrder,selectedTrades,q.TradeId,
     Mode=="ActionDenied"?"Fixture mutation policy disabled":null);
    if(Mode=="WrongActionScope")actions=actions with{PortfolioId=999};
    if(Mode=="WrongActionRevision")actions=actions with{OrderVersion=actions.OrderVersion+1};
    return Result(actions);
   }
   if(subject.StartsWith("Query.PortfolioFundQuery.GetFundOrdersPage.",StringComparison.Ordinal)){
    var q=MessagePackSerializer.Deserialize<GetFundOrdersPageQuery>(bytes,options);Check(q);
    if(q.PortfolioId!=1||q.FundId!=2||q.PageSize!=200||q.OrderMonth.Day!=1)throw new InvalidDataException("Incorrect monthly orders query");
    if(Mode=="RejectOrders")throw new InvalidDataException("Fixture order projection unavailable");
    var rows=ManualMode?orders.Values.Where(order=>new DateOnly(order.CreatedOnUtc.Year,order.CreatedOnUtc.Month,1)==q.OrderMonth).ToArray():q.OrderMonth==new DateOnly(2026,10,1)?new[]{Mode=="WrongScope"?Order with{FundId=999}:Order}:[];
    if(Mode=="Duplicate"&&rows.Length>0)rows=[Order,Order];
    return Result(new PortfolioPage<FundOrderProjectionReadModel>{Items=rows,PageSize=200,NextPageToken=Mode=="RepeatCursor"?"fixture-next":null});
   }
   if(subject.StartsWith("Query.PortfolioFundQuery.GetFundOrderByOrderId.",StringComparison.Ordinal)){
    var q=MessagePackSerializer.Deserialize<GetFundOrderByOrderIdQuery>(bytes,options);Check(q);
    if(Mode=="ReadUnavailable")return MessagePackSerializer.Serialize(new ServiceResult<FundOrderProjectionReadModel>{Success=false,ErrorCode=34014,ErrorMessage="Fixture projection unavailable"},options);
    return orders.TryGetValue(q.OrderId,out var found)?Result(found):MessagePackSerializer.Serialize(new ServiceResult<FundOrderProjectionReadModel>{Success=false,ErrorCode=34004,ErrorMessage="FundOrder was not found."},options);
   }
   var trades=MessagePackSerializer.Deserialize<GetFundOrderTradesPageQuery>(bytes,options);Check(trades);
   if((!ManualMode&&trades.OrderId!=123)||trades.PageSize!=200)throw new InvalidDataException("Incorrect order trades query");
   return Result(new PortfolioPage<FundOrderTradeProjectionReadModel>{Items=ManualMode?tradeRows.Values.Where(row=>row.OrderId==trades.OrderId).ToArray():Mode=="ComposeCloseOptions"?[Trade with{TradeId=455,TradeState="Open",MaturityDate=new(2026,10,28),RequestedMaturityDate=new(2026,10,30),ExecutionOrderId=700,ExecutionTradeId=455},Trade with{TradeType="LongIronCondor",TradeAction="Buy",PrimaryTrade=false,RequestedMaturityDate=new(2026,10,30)}]:Mode=="ComposeCloseFutures"?[Trade with{TradeId=455,TradeType="FuturesOutright",TradeAction="Buy",TradeState="Open",ExecutionOrderId=700,ExecutionTradeId=455},Trade with{TradeType="FuturesOutright",TradeAction="Sell",PrimaryTrade=false}]:[Mode=="CancelledNoFills"?Trade with{TradeState="OrderCancelled",TradeStatus="Order cancelled with no fills."}:Mode=="WrongTradeScope"?Trade with{PortfolioId=999}:Mode=="ComposeFutures"?Trade with{TradeType="FuturesOutright",TradeAction="Buy"}:Mode=="ComposeOptions"?Trade with{RequestedMaturityDate=new(2026,10,30),TradeType=OptionChainResponder.LongOffline?"LongIronCondor":"ShortIronCondor",TradeFamily=OptionChainResponder.LongOffline?"LongIronCondor":"ShortIronCondor"}:Mode=="Monitor"?Trade with{TradeState="Open",ExecutionOrderId=701,ExecutionTradeId=456,RequestedMaturityDate=new(2026,10,30)}:Trade],PageSize=200});
  }catch(Exception error){return MessagePackSerializer.Serialize(new ServiceResult<GuidResult>{Success=false,ErrorCode=34100,ErrorMessage=error.Message},options);}
 }
}
