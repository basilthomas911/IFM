using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command;

public static class RetireEsDailyStandingGrant
{
    extension(RetireEsDailyStandingGrantCommand command)
    {
        public async ValueTask<ServiceResult<GuidResult>> ExecuteAsync(EsDailyStandingGrantCommandServices services, CancellationToken token)
        {
            var owner = services.Retirement ?? throw new InvalidOperationException("Qualified grant retirement is not configured.");
            var completed = await owner.RetireAsync(command, token).ConfigureAwait(false);
            return await completed.NotifyAsync(services.Projector, services.Logger).ConfigureAwait(false);
        }
    }
}
