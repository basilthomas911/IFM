using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Rebuild a one-contract paper trade from retained broker facts. SQL is off the dispatch path.</summary>
public sealed class EsDailyFillAccounting(IPostgresEventTransaction transactions, FinancialIdentityAllocator ids, TimeProvider? businessClock = null,
    FuturesCashAccountingPolicy? futuresCash = null,IPortfolioFinancialApi? financialApi = null)
{
    public async Task<int> ReconcileAsync(EsDailyExecutionGrant grant, BrokerSubmissionRecovery coverage, CancellationToken token)
    {
        if (coverage.AccountAlias != grant.AccountAlias || !coverage.Account.Complete)
            throw new InvalidOperationException("Incomplete ES account history.");
        if(businessClock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity && financialApi is null)
            throw new InvalidOperationException("BACKTEST.FINANCIAL.COMMITTED_POSTING_API_REQUIRED");
        var cashPolicy=futuresCash ?? new(FuturesCashAccountingPolicy.LegacyPrincipal);
        if(cashPolicy.Version is not (FuturesCashAccountingPolicy.LegacyPrincipal or FuturesCashAccountingPolicy.IntradayEsVariationMargin))
            throw new InvalidOperationException("Unknown futures cash accounting policy.");
        var count = 0;
        var basis = new Dictionary<int,decimal>();
        var intents = new BrokerAccountingIntentStore(transactions);
        foreach (var order in coverage.Orders.Where(x => x.Identity?.GrantId == grant.GrantId && x.FilledUnits != 0)
                     .OrderBy(x => x.Request.IsClosing))
        {
            var id = order.Identity!;
            var request = order.Request;
            var facts = coverage.Observations.Where(x => x.BrokerOrderId == request.BrokerOrderId).ToArray();
            var fill = facts.Single(x => x.Kind == BrokerObservationKind.Execution);
            var fee = facts.Single(x => x.Kind == BrokerObservationKind.Commission);
            if (!order.Filled || order.FilledUnits != 1 || id.Lane != grant.Lane || id.PortfolioId != grant.PortfolioId ||
                id.FundId != grant.FundId || id.OperationId != request.OperationId || request.AccountAlias != grant.AccountAlias ||
                request.Environment != TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator ||
                request.BrokerOrderId != $"ESD/{id.PortfolioId}/{id.FundId}/{id.OrderId}/{id.TradeId}" ||
                fill.ContractId != grant.ExactContract || Math.Abs(fill.SignedQuantity) != 1 ||
                fill.ComponentId != request.ComponentId || fee.ExternalExecutionId != fill.ExternalExecutionId ||
                fill.AccountAlias != grant.AccountAlias || fee.AccountAlias != grant.AccountAlias)
                throw new InvalidOperationException("ES fill identity mismatch.");
            decimal opening = 0;
            if (!request.IsClosing) basis.Add(id.TradeId, fill.Price * fill.SignedQuantity * 50m);
            else if (!basis.Remove(id.TradeId,out opening) || Math.Sign(opening) == Math.Sign(fill.SignedQuantity))
                throw new InvalidOperationException("Missing matching ES opening basis.");
            var evidence = FinancialCanonicalHash.Compute(new { id, request, fill, fee, opening });
            if(cashPolicy.Version!=FuturesCashAccountingPolicy.LegacyPrincipal)
                evidence=FinancialCanonicalHash.Compute(new { OriginalEvidence=evidence,FuturesCashPolicy=cashPolicy.Version });
            var command = await intents.ReadAsync(id.PortfolioId,id.OperationId,evidence,token);
            if (command is null)
            {
                var date = DateOnly.FromDateTime(fill.OccurredAtUtc);
                var scope = new FinancialReadScope { PortfolioId = id.PortfolioId, FundId = id.FundId,
                    Access = new("EsDailyPaper",["PortfolioAdministrator","LedgerPost"]) };
                var selected = await new FinancialQueryStore(transactions,timeProvider: businessClock).ReadAsync(scope,new GetFinancialPostingConfigurationRequest(date),token);
                var definition = new TradeOrderDefinition { Id = new(id.PortfolioId,id.FundId,id.OrderId),
                    BrokerEnvironment = TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator,
                    PositionType = request.IsClosing ? TradeOrderPositionType.Closing : TradeOrderPositionType.Opening,
                    BrokerAccountAlias = grant.AccountAlias, RequiredCapital = request.RequiredCapital,
                    PortfolioApprovalId = grant.GrantId, ValueDate = date,
                    Components = [new() { ComponentId = fill.ComponentId, ReservedTradeId = id.TradeId,StrategyKind=TradeStrategyKind.FuturesOutright,
                        Legs = [new() { TradeLegId = fill.LegId, ContractId = fill.ContractId, CashMultiplier = 50,
                            SignedQuantity = fill.SignedQuantity,AssetFamily=TradeAssetFamily.Futures }] }] };
                var execution = new ExecutionFillEvidence { ExecutionFillId = fill.ObservationId,
                    ExecutionAttemptId = id.OperationId, ComponentId = fill.ComponentId, TradeLegId = fill.LegId,
                    ContractId = fill.ContractId, SignedQuantity = fill.SignedQuantity, Price = fill.Price,
                    FilledAtUtc = fill.OccurredAtUtc, Commission = fee.Commission, ExternalExecutionId = fill.ExternalExecutionId };
                var batch = BrokerExecutionAccountingModel.Create(new(selected.Value,definition,[execution],
                    request.BrokerOrderId,fill.OccurredAtUtc,request.IsClosing ? new Dictionary<Guid,decimal>{{fill.LegId,opening}} : null,
                    cashPolicy.UsesVariation(definition)));
                var now = (businessClock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
                command = new PostFundTransactionsCommand { CommandId = id.OperationId, OperationId = id.OperationId,
                    CorrelationId=id.OperationId,CausationId=fill.ObservationId,
                    PortfolioId = id.PortfolioId, EntityId = new(id.PortfolioId), Access = scope.Access,
                    Subject = new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,id.PortfolioId.ToString()),
                    ExpectedFinancialRevision = selected.FinancialRevision, RequestedAtUtc = now, ExpiresAtUtc = now.AddDays(1), Body = batch };
                command = await intents.ClaimAsync(command with { InputSha256 = FinancialCanonicalHash.Request(command) },evidence,token);
            }
            if (await new PortfolioFinancialStore(transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(
                id.PortfolioId,id.OperationId,command.InputSha256) is not null) continue;
            FinancialRequestValidation.Demand(command,"LedgerPost",(businessClock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
            if(financialApi is not null)
            {
                MessageOrigins.ForPublication(command,businessClock ?? TimeProvider.System);
                var posted=await financialApi.PostBatchAsync(command,token).ConfigureAwait(false);
                if(!posted.Success)throw new InvalidOperationException("ES_DAILY.ACCOUNTING_POST_REJECTED:"+posted.ErrorMessage);
                if(await new PortfolioFinancialStore(transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(
                    id.PortfolioId,id.OperationId,command.InputSha256,token) is null)
                    throw new InvalidOperationException("ES_DAILY.ACCOUNTING_COMMIT_NOT_OBSERVED");
                count++;continue;
            }
            var prepared = new List<PreparedLedgerPosting>();
            foreach (var item in command.Body.Items)
            {
                FinancialRequestValidation.DemandPosting(command,item,(businessClock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
                prepared.Add(new(await ids.TransactionAsync(token),await ids.JournalAsync(token),item));
            }
            await new GeneralLedgerStore(transactions,timeProvider:businessClock).PostAsync(command,prepared,
                (body,rule,prior,lines,remaining) => LedgerPostingModel.Calculate(body,rule,prior,lines,remaining), info => command.Complete(info));
            count++;
        }
        return count;
    }
}
