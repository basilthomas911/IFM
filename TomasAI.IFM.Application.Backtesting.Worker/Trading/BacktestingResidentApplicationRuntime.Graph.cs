using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

public sealed partial class BacktestingResidentApplicationRuntime
{
    /// <summary>Construct the single application graph. The caller supplies its explicit bootstrap context,
    /// admission and prepared-seed startup callback; no Run invokes this helper.</summary>
    public BacktestingNormalFinancialGraph CreateGraph(string workspace, string mutableDirectory,
        IReadOnlyDictionary<string, string?> configuration, Guid applicationId, NatsConnectionManager sharedNats,
        string natsUrl, BacktestingNormalFinancialSettings settings, EsDailyStopRiskPolicy stopRiskPolicy,
        Action<WebApplicationBuilder, Container, ILogger>? configureAdditional = null)
        => BacktestingNormalFinancialGraph.CreateResident(workspace, mutableDirectory, configuration, Clock,
            StorageWorkloadSelection.AuthenticatedFileReplay, (builder, container, logger) =>
            {
                Install(builder, container, logger, applicationId, sharedNats, natsUrl, settings, stopRiskPolicy);
                configureAdditional?.Invoke(builder, container, logger);
            }, BacktestingPreparedRamNormalGraphCreator.SelectedHostedServices,
            new BacktestingRamFinancialActorRegistry().ImplementationTypes);
}
