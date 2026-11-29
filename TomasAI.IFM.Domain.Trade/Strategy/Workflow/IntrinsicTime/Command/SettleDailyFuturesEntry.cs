using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;

public static class SettleDailyFuturesEntry
{
    extension(SettleDailyFuturesEntryCommand command)
    {
        public async ValueTask<ServiceResult<GuidResult>> ExecuteAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context,
            IntrinsicTimeStrategyWorkflowCommandState state)
        {
            var view=state.CurrentView;
            if(view?.DailyFuturesEntry is not { } entry) return new ServiceOk<GuidResult>(new(command.CommandId));
            // Retain the projector receipt until the running decision finishes; never invalidate an in-flight revision.
            if(view.Status==WorkflowStrategyMachineStatus.Started) return command.UpdateFailed("DAILY_ENTRY.SETTLEMENT.WORKFLOW_RUNNING");
            var owner=entry.OpeningWorkflowId==command.OpeningWorkflowId.Value && entry.OpeningDcTriggerId==command.DcTriggerId;
            var sameDc=entry.DcTriggerId==command.DcTriggerId;
            var next=entry;
            if(command.VerifyHistoricalPreOrderFailure)
            {
                if(!sameDc || entry.LifecycleVersion!=0 || !entry.Consumed) return new ServiceOk<GuidResult>(new(command.CommandId));
                var services=context as IIntrinsicTimeStrategyWorkflowCommandContext ?? throw new InvalidOperationException("Workflow settlement context required.");
                // Maintenance/recovery only: this read never runs in an ITI decision pipeline.
                var failed=await services.DbFactory.TradeDb.GetIntrinsicTimeStrategyWorkflowViewAsync(command.OpeningWorkflowId,default).ConfigureAwait(false);
                if(failed is null || failed.EntityId!=view.EntityId || failed.DailyFuturesEntry?.DcTriggerId!=command.DcTriggerId
                    || !DailyFuturesEntryRules.IsDefinitivePreOrderFailure(failed)
                    || failed.CurrentStage!=StrategyWorkflowStage.OrderComposition
                    || failed.TradeSelection.ContinuationDecision!=StrategyWorkflowContinuationDecision.Proceed
                    || failed.TradeSelection.Result?.ReadSelectionResult().Outcome!=Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.SelectionOutcome.Selected)
                    return command.UpdateFailed("DAILY_ENTRY.REPAIR.PRE_ORDER_FAILURE_NOT_PROVEN");
                next=entry with { LifecycleVersion=1,Consumed=false,OpeningWorkflowId=null,OpeningDcTriggerId=null };
            }
            else if(command.HasFills)
            {
                if(!sameDc && !owner) return new ServiceOk<GuidResult>(new(command.CommandId));
                next=entry with { LifecycleVersion=1,Consumed=entry.Consumed||sameDc,
                    OpeningWorkflowId=owner&&command.Terminal?null:entry.OpeningWorkflowId,
                    OpeningDcTriggerId=owner&&command.Terminal?null:entry.OpeningDcTriggerId };
            }
            else if(command.ConfirmedZeroFillCancellation && command.Terminal && !entry.Consumed && owner)
                next=entry with { OpeningWorkflowId=null,OpeningDcTriggerId=null };
            if(next==entry) return new ServiceOk<GuidResult>(new(command.CommandId));
            var now=((IIntrinsicTimeStrategyWorkflowCommandContext)context).TimeProvider.GetUtcNow().UtcDateTime;
            var updated=view with { DailyFuturesEntry=next,WorkflowRevision=checked(view.WorkflowRevision+1),UpdatedAtUtc=now,CausationId=command.SourceEventId };
            var applied=state.Update(new[] { new WorkflowStrategyStateUpdatedEvent { Id=Guid.CreateVersion7(),CommandId=command.CommandId,
                Subject=new(ActorType.Event,WorkflowStrategyStateUpdatedEvent.Actor,WorkflowStrategyStateUpdatedEvent.Verb,view.EntityId.Format()),
                EntityId=view.EntityId,WorkflowId=view.WorkflowId,WorkflowRevision=updated.WorkflowRevision,State=updated,PreviousStatus=view.Status,
                ReceivedOn=now,UpdatedAtUtc=now,CorrelationId=view.CorrelationId,CausationId=command.SourceEventId,SkipPipelineDispatch=true } },command);
            return applied?new ServiceOk<GuidResult>(new(command.CommandId)):command.UpdateFailed("DAILY_ENTRY.SETTLEMENT.APPLY_FAILED");
        }
    }
}
