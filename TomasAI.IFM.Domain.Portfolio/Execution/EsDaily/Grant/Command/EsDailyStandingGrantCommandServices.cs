using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command;

public sealed record EsDailyStandingGrantCommandServices(EsDailyStandingGrantStore Store,
    PortfolioFinancialStore Database, EsDailyStandingGrantPreparation Preparation,
    IEventProjector<EsDailyStandingGrantCommandActor> Projector, ILogger<EsDailyStandingGrantCommandActor> Logger,
    EsDailyStandingGrantRetirement? Retirement = null);
