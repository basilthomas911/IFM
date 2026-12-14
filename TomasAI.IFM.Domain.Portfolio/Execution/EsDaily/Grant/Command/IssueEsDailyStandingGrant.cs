using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command;

/// <summary>Normal durable financial command, outside the cache-only submission boundary.</summary>
public static class IssueEsDailyStandingGrant
{
    extension(IssueEsDailyStandingGrantCommand command)
    {
        public async ValueTask<ServiceResult<GuidResult>> ExecuteAsync(EsDailyStandingGrantCommandServices services, CancellationToken token)
        {
            var replay = await services.Database.ReadOperationAsync<EsDailyStandingGrantIssuedEvent>(command.PortfolioId,
                command.OperationId, command.InputSha256, token).ConfigureAwait(false);
            if (replay is not null) return await replay.NotifyAsync(services.Projector, services.Logger).ConfigureAwait(false);
            var independentlyPrepared = services.Preparation.Require(command);
            var completed = await services.Store.IssueAsync(command, independentlyPrepared, token).ConfigureAwait(false);
            return await completed.NotifyAsync(services.Projector, services.Logger).ConfigureAwait(false);
        }
    }
}
