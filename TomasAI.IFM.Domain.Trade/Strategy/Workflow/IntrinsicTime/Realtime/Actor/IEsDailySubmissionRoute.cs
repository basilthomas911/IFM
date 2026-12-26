using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;

public interface IEsDailySubmissionRoute
{
    bool Owns(Guid grant, EsDailyEntryEvidence evidence);
    ValueTask<Guid> SubmitAsync(IntrinsicTimeStrategyWorkflowView view);
    string Verify(IntrinsicTimeStrategyWorkflowView view, Guid receipt);
    /// <summary>Restores an acknowledged receipt from original sources; never submits a broker order.</summary>
    Task RecoverReceiptAsync(IntrinsicTimeStrategyWorkflowView view, Guid receipt, CancellationToken token) => Task.CompletedTask;
}
