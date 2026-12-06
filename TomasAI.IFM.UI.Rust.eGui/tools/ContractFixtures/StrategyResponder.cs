using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using NATS.Client.Core;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Queries;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Queries;
/// <summary>Complete state hydration and typed notify fixture; no live strategy or market feed starts.</summary>
internal sealed class StrategyResponder {
 public string Mode{get;set;}="Normal";
 static readonly IntrinsicTimeFundAssignment[] Assignments =
 [
     Assignment(TimeFrameType.Daily, 10, "Daily Futures Fund", "Future"),
     Assignment(TimeFrameType.Weekly, 11, "Weekly Verticals Fund", "Vertical"),
     Assignment(TimeFrameType.Monthly, 12, "Monthly Condors Fund", "IronCondor")
 ];
 static IntrinsicTimeFundAssignment Assignment(TimeFrameType frame, int id, string name, string family) =>
     new(1, id, name, family, "ES", frame, new(StrategyCatalogKind.Deployment, Guid.NewGuid(), 1), 1, StrategyFixtures.At.AddDays(-1), null);
 IntrinsicTimeStrategyWorkflowView view=StrategyFixtures.View;
 public async Task<byte[]?> Handle(NatsConnection connection,string subject,byte[] bytes,CancellationToken token){
  var options=MessagePackBinarySerializer.Options;var verb=subject.Split('.')[2];byte[] Result<T>(T value)=>MessagePackSerializer.Serialize(new ServiceResult<T>{Success=true,ErrorMessage="",Value=value},options);
  try{
   if(subject=="Query.NativeCompatibility.StrategyEmit.none"){
    var mode=MessagePackSerializer.Deserialize<string>(bytes,options);
    if(mode=="Signal"||mode=="DuplicateSignal"){
     var signal=mode=="Signal"?StrategyFixtures.Signal with{IntrinsicPrice=6510.5,SequenceId=6}:StrategyFixtures.Signal;
     var route=new ActorSubject(ActorType.Notify,FuturesItiSignalUpdatedNotifyEvent.Actor,FuturesItiSignalUpdatedNotifyEvent.Verb,"fixture");
     await connection.PublishAsync(route.ToString(),MessagePackSerializer.Serialize(new FuturesItiSignalUpdatedNotifyEvent{Subject=route,FuturesItiSignal=signal,Id=Guid.NewGuid(),ReceivedOn=StrategyFixtures.At},options),cancellationToken:token);
    }else{
     var sent=mode switch{"Stale"=>view with{WorkflowRevision=view.WorkflowRevision-1},"Conflict"=>view with{StopReasonCode="conflicting fixture"},_=>view with{WorkflowRevision=view.WorkflowRevision+1,Status=WorkflowStrategyMachineStatus.Completed,Outcome=StrategyWorkflowOutcome.Completed,UpdatedAtUtc=StrategyFixtures.At,MarketCondition=new(){ProcessingStatus=StrategyActorProcessingStatus.Completed,ContinuationDecision=StrategyWorkflowContinuationDecision.Proceed}}};if(mode=="Workflow")view=sent;
     var route=new ActorSubject(ActorType.Notify,IntrinsicTimeStrategyWorkflowUpdatedNotifyEvent.Actor,IntrinsicTimeStrategyWorkflowUpdatedNotifyEvent.Verb,view.EntityId.Format());
     await connection.PublishAsync(route.ToString(),MessagePackSerializer.Serialize(new IntrinsicTimeStrategyWorkflowUpdatedNotifyEvent{Subject=route,State=sent,WorkflowId=sent.WorkflowId,WorkflowRevision=sent.WorkflowRevision,EntityId=sent.EntityId},options),cancellationToken:token);
    }return Result(true);
   }
   if(verb=="GetFuturesItiSignalHistory") {var q=MessagePackSerializer.Deserialize<GetFuturesItiSignalHistoryQuery>(bytes,options);if(q.Subject.ToString()!=subject||q.Symbol!="ES"||q.ValueDate!=new DateOnly(2026,10,26)||q.EntityId.Format()!=$"ES.2026-10-26.{q.TimePeriod}")throw new InvalidDataException("Incorrect ITI history scope");return Result(q.TimePeriod==TimeFrameType.Daily||Mode=="WeeklyWorkflowTimeout"?new[]{StrategyFixtures.Signal with{TimePeriod=q.TimePeriod}}:[]);}
   if (verb == "GetStrategyUpdatesGrid")
   {
       var q = MessagePackSerializer.Deserialize<GetIntrinsicTimeStrategyUpdatesGridQuery>(bytes, options);
       if (q.QueueCatalog)
           return Result(new IntrinsicTimeStrategyUpdatesGridPage([], 1, 0, 0)
           {
               Assignments = Mode is "AssignedQueues" or "Pagination" ? Assignments : null,
               Contracts = Mode is "AssignedQueues" or "Pagination" ? ["ESH7"] : null
           });
       if (Mode == "Pagination")
       {
           var assignment = Assignments.Single(item => item.Timeframe == q.TimePeriod);
           if (q.AssignmentKey != assignment.QueueSuffix() || q.ContractId != "ESZ6")
               throw new InvalidDataException("Incorrect pagination scope");
           if (q.PageNumber == 1 && (q.BeforeWorkflowId != Guid.Empty || q.BeforeSignalAtUtc is not null))
               throw new InvalidDataException("First page must not send a cursor");
           if (q.PageNumber == 2 && (q.BeforeWorkflowId != new Guid(1951, 0, 0, new byte[8])
               || q.BeforeSignalSequence != 4951 || q.BeforeSignalAtUtc != StrategyFixtures.At))
               throw new InvalidDataException("Second page changed its exact timestamp/sequence/Guid cursor");
           if (q.PageNumber is not (1 or 2)) throw new InvalidDataException("Unexpected pagination page");
           var template = IntrinsicTimeStrategyUpdatesGridRow.FromView(view);
           var paginationRows = Enumerable.Range(q.PageNumber == 1 ? 0 : 50, q.PageNumber == 1 ? 50 : 2)
               .Select(index => template with { WorkflowId = new(new Guid(2000 - index, 0, 0, new byte[8])),
                   SignalSequence = 5000 - index, HistoryOrderAtUtc = StrategyFixtures.At,
                   Signal = StrategyFixtures.Signal with { ContractId = q.ContractId, TimePeriod = q.TimePeriod } }).ToArray();
           return Result(new IntrinsicTimeStrategyUpdatesGridPage(paginationRows, q.PageNumber, 50, 0) { HasMore = q.PageNumber == 1 });
       }
       if (Mode == "AssignedQueues")
       {
           var assignment = Assignments.Single(item => item.Timeframe == q.TimePeriod);
           if (q.AssignmentKey != assignment.QueueSuffix() || q.ContractId is not ("ESZ6" or "ESH7"))
               throw new InvalidDataException("Incorrect assigned workflow scope");
           var row = IntrinsicTimeStrategyUpdatesGridRow.FromView(view) with
           {
               Signal = StrategyFixtures.Signal with { ContractId = q.ContractId, TimePeriod = q.TimePeriod },
               Outcome = "NoTrade",
               SignalSequence = 5
           };
           return Result(new IntrinsicTimeStrategyUpdatesGridPage([row], q.PageNumber, 50, 0));
       }
       if (q.Subject.ToString() != subject || q.Symbol != "ES" || q.PageSize != 50 || q.PageNumber <= 0
           || q.FromUtc.Kind != DateTimeKind.Utc || !DesktopFixtureMode.Clock(q.ToUtc, StrategyFixtures.At))
           throw new InvalidDataException("Incorrect Strategy Updates scope");
       if (Mode == "WeeklyWorkflowTimeout" && q.TimePeriod == TimeFrameType.Weekly)
           return null;

       IntrinsicTimeStrategyUpdatesGridRow[] items = [];
       if (q.PageNumber == 1 && (q.TimePeriod == TimeFrameType.Daily || Mode == "AllFrames"))
       {
           var row = IntrinsicTimeStrategyUpdatesGridRow.FromView(view);
           var id = q.TimePeriod switch
           {
               TimeFrameType.Weekly => new StrategyWorkflowId(Guid.Parse("5fcae8d2-8fa4-47fb-85b3-3ee4afe4e65d")),
               TimeFrameType.Monthly => new StrategyWorkflowId(Guid.Parse("36e1aa9f-802b-4631-a721-fdf75f825639")),
               _ => row.WorkflowId
           };
           items = [row with { WorkflowId = id }];
       }

       return Result(new IntrinsicTimeStrategyUpdatesGridPage(items, q.PageNumber, 50, items.Length));
   }
   if (verb == "GetById")
   {
       var q = MessagePackSerializer.Deserialize<GetIntrinsicTimeStrategyWorkflowByIdQuery>(bytes, options);
       if (Mode == "AllFrames" || q.WorkflowId != view.WorkflowId || q.Subject.ToString() != subject
           || q.EntityId.Format() != view.WorkflowId.ToString() || q.MinimumWorkflowRevision > view.WorkflowRevision)
           throw new InvalidDataException("Unexpected strategy detail request");
       var payload = Mode == "WrongIdentity" ? view with { WorkflowId = new(Guid.NewGuid()) } : view;
       return Result(new IntrinsicTimeStrategyWorkflowReadModel(view.WorkflowId, view.EntityId.Format(),
           view.EntityId.WorkflowDefinitionId, view.WorkflowDefinitionVersion, "ESZ6", new(2026,10,26),
           TimeFrameType.Daily, view.TriggerEventId, view.CorrelationId, StrategyWorkflowStatus.Running,
           view.Outcome, view.CurrentStage, view.WorkflowRevision, 1, 1,
           MessagePackSerializer.Serialize(payload, MessagePackBinarySerializer.ContentOptions),
           view.StopReasonCode, view.StartedAtUtc, view.TerminalAtUtc, view.UpdatedAtUtc));
   }
   throw new InvalidDataException("Unknown strategy fixture query "+verb);
  }catch(Exception error){return MessagePackSerializer.Serialize(new ServiceResult<GuidResult>{Success=false,ErrorCode=3400,ErrorMessage=error.Message},options);}
 }

}
