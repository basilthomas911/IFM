using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Original execution-owner and broker facts, not synthetic legacy order approvals.</summary>
public sealed record EsDailySingleActorEvidence(EsDailyExecutionGrant Grant, EsDailySessionEntityId Session,
    ParameterVersionRef Publication, EsDailyTradeExecutionChangedEvent[] Sources, BrokerSubmissionRecovery Broker,
    EsDailyExitSourceFrame[] ExitFrames, string? ExitReason, bool Retired)
{
 public EsDailyRamSourceIdentity? RamSource {get;init;}
 public EsDailyPositionMonitoring? RamProtection {get;init;}
}
