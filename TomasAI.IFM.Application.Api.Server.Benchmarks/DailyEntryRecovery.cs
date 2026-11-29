using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.Model;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Api.Server.Benchmarks;

/// <summary>Explicit maintenance request. The live owner independently verifies the original PostgreSQL failure.</summary>
public static class DailyEntryRecovery
{
    public static async Task RunAsync(string path,bool inspectOnly)
    {
        var source=MessagePackBinarySerializer.Shared.Deserialize<IntrinsicTimeStrategyWorkflowView>(await File.ReadAllBytesAsync(path))
            ?? throw new InvalidDataException("Original workflow evidence is absent.");
        if(source.DailyFuturesEntry is not { Consumed:true,LifecycleVersion:0 } entry
            || source.CurrentStage!=StrategyWorkflowStage.OrderComposition || !DailyFuturesEntryRules.IsDefinitivePreOrderFailure(source)
            || source.TradeSelection.ContinuationDecision!=StrategyWorkflowContinuationDecision.Proceed)
            throw new InvalidDataException("A historical selected attempt with a definitive pre-order failure is required.");
        _=source.TradeSelection.Result!.ReadSelectionResult();
        var id=new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("repair-daily-entry-pre-order|"+source.WorkflowId+"|"+entry.DcTriggerId)).AsSpan(0,16));
        var command=new SettleDailyFuturesEntryCommand {CommandId=id,SourceEventId=id,EntityId=source.EntityId,OpeningWorkflowId=source.WorkflowId,
            DcTriggerId=entry.DcTriggerId,VerifyHistoricalPreOrderFailure=true,
            Subject=new(ActorType.Command,SettleDailyFuturesEntryCommand.Actor,SettleDailyFuturesEntryCommand.Verb,source.EntityId.Format())};
        if(inspectOnly)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {state="VerifiedHistoricalPreOrderEvidence_NoMutation",workflow=source.WorkflowId.Value,entity=source.EntityId.Format(),dc=entry.DcTriggerId}));return;
        }
        await using var producer=new NatsActorProducer(new NatsProducerOptions(),NullLogger.Instance);
        await producer.StartAsync(new(ActorType.Realtime,"DailyEntryRecovery"));
        var result=await producer.RequestAsync<SettleDailyFuturesEntryCommand,IntrinsicTimeStrategyWorkflowEntityId,GuidResult>(command.Subject,command,command.EntityId);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {result.Success,result.ErrorMessage,workflow=source.WorkflowId.Value,dc=entry.DcTriggerId,commandId=id}));
        if(!result.Success)throw new InvalidOperationException(result.ErrorMessage);
    }
}
