namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Prepared external evidence boundary. Pure command transitions never perform these reads.</summary>
public interface IEsDailySessionAdmission
{
    ValueTask<string?> ActivationRejectionAsync(ActivateEsDailySessionCommand command, CancellationToken token);
    ValueTask<string?> SourceRejectionAsync(ObserveEsDailyFramesCommand command, CancellationToken token);
    ValueTask<bool> SourceAlreadyCommittedAsync(ObserveEsDailyFramesCommand command, CancellationToken token) => ValueTask.FromResult(false);
}
