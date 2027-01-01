using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace Ifm.SnapshotFinancialRamRecoveryHost;

/// <summary>Explicit historical continuation only. Proves an already committed principal opening;
/// it cannot select principal accounting for a fresh scope or change the broker's original policy.</summary>
public sealed record RamRetainedPrincipalAccountingProof(WorkerPinnedFile OriginalOpeningCoverage,
    string OpeningEvidenceHash,string OpeningCommandTransportSha256)
{
    public async Task<FuturesCashAccountingPolicy> ReadPolicyAsync(RamRetainedFinancialRecoveryBinding binding,
        BacktestingNormalFinancialSettings settings,IPostgresEventTransaction transactions,CancellationToken token)
    {
        await ReadOriginalCommittedAsync(binding,settings,transactions,token).ConfigureAwait(false);
        var selected=await new FinancialQueryStore(transactions,timeProvider:new FixedClock(binding.RecoveryBusinessUtc)).ReadAsync(
            new FinancialReadScope{PortfolioId=binding.PortfolioId,FundId=binding.FundId,Access=new("RetainedPrincipalProof",["PortfolioAdministrator","LedgerPost"])},
            new GetFinancialPostingConfigurationRequest(DateOnly.FromDateTime(binding.RecoveryBusinessUtc)),token).ConfigureAwait(false);
        RequireClosingRules(binding,selected.Value);
        return new(FuturesCashAccountingPolicy.LegacyPrincipal);
    }

    public async Task<OpeningFacts> ReadOriginalCommittedAsync(RamRetainedFinancialRecoveryBinding binding,
        BacktestingNormalFinancialSettings settings,IPostgresEventTransaction transactions,CancellationToken token)
    {
        if(settings.Account!=binding.Account||settings.FuturesCashPolicy!=FuturesCashAccountingPolicy.IntradayEsVariationMargin||
            settings.CapitalPolicyVersion is not null)Fail();
        RamRecoveryFiles.Verify(binding.OriginalGrant);
        if(RamRecoveryFiles.ReadJson<EsDailyExecutionGrant>(binding.OriginalGrant.Path,1048576).CapitalPolicy is not null)Fail();
        RamRecoveryFiles.Verify(OriginalOpeningCoverage);
        var coverage=RamRecoveryFiles.ReadJson<BrokerSubmissionRecovery>(OriginalOpeningCoverage.Path,1048576);
        var facts=RequireOpening(binding,coverage);
        if(facts.EvidenceHash!=OpeningEvidenceHash||OpeningCommandTransportSha256.Length!=64)Fail();
        var command=await new BrokerAccountingIntentStore(transactions).ReadAsync(binding.PortfolioId,
            binding.OpeningOperationId,facts.EvidenceHash,token).ConfigureAwait(false);
        RequireCommand(binding,facts,command);
        if(!new CommandAuditMessagePackCodec().Matches(command!,Convert.FromHexString(OpeningCommandTransportSha256))||
            await new PortfolioFinancialStore(transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(
                binding.PortfolioId,binding.OpeningOperationId,command!.InputSha256,token).ConfigureAwait(false) is null)Fail();
        return facts;
    }

    public sealed record OpeningFacts(string EvidenceHash,decimal Principal,decimal Commission,Guid FillId,string ExternalExecutionId);

    public static OpeningFacts RequireOpening(RamRetainedFinancialRecoveryBinding binding,BrokerSubmissionRecovery coverage)
    {
        var orders=coverage.Orders.Where(o=>!o.Request.IsClosing).ToArray();
        if(coverage.AccountAlias!=binding.Account||coverage.Account.AccountAlias!=binding.Account||!coverage.Account.Complete||
            coverage.Account.Currency!="USD"||orders.Length!=1)Fail();
        var order=orders[0];var id=order.Identity;var request=order.Request;
        if(id is null||id.OperationId!=binding.OpeningOperationId||id.PortfolioId!=binding.PortfolioId||id.FundId!=binding.FundId||
            id.GrantId!=binding.GrantId||id.OrderId!=binding.OpeningOrderId||id.TradeId!=binding.TradeId||id.Lane!=binding.Lane||
            !order.Filled||order.Cancelled||order.FilledUnits!=1||request.OperationId!=id.OperationId||request.AccountAlias!=binding.Account||
            request.Environment!=BrokerEnvironment.Emulator||request.Legs.Length!=1||Math.Abs(request.Legs[0].SignedQuantity)!=1||
            request.Legs[0].ContractId!=binding.Contract)Fail();
        var observations=coverage.Observations.Where(o=>o.BrokerOrderId==request.BrokerOrderId).ToArray();
        var fills=observations.Where(o=>o.Kind==BrokerObservationKind.Execution).ToArray();
        var fees=observations.Where(o=>o.Kind==BrokerObservationKind.Commission).ToArray();
        if(fills.Length!=1||fees.Length!=1)Fail();var fill=fills[0];var fee=fees[0];
        if(fill.OperationId!=binding.OpeningOperationId||fee.OperationId!=fill.OperationId||fill.AccountAlias!=binding.Account||
            fee.AccountAlias!=binding.Account||fill.SignedQuantity!=request.Legs[0].SignedQuantity||fill.ContractId!=binding.Contract||
            fill.ComponentId!=request.ComponentId||fee.ExternalExecutionId!=fill.ExternalExecutionId||fill.Price<=0||fee.Commission<=0)Fail();
        decimal opening=0;
        return new(FinancialCanonicalHash.Compute(new{id,request,fill,fee,opening}),fill.Price*fill.SignedQuantity*50m,
            fee.Commission,fill.ObservationId,fill.ExternalExecutionId);
    }

    public static void RequireCommand(RamRetainedFinancialRecoveryBinding binding,OpeningFacts facts,PostFundTransactionsCommand? command)
    {
        if(command is null||command.PortfolioId!=binding.PortfolioId||command.OperationId!=binding.OpeningOperationId||
            command.CommandId!=binding.OpeningOperationId||command.InputSha256!=FinancialCanonicalHash.Request(command)||
            command.Body.BookId!=binding.BookId||command.Body.Items.Length!=2)Fail();
        var items=command.Body.Items;
        var settlement=items.SingleOrDefault(i=>i.TransactionKind==LedgerTransactionKind.TradeSettlement);
        var fee=items.SingleOrDefault(i=>i.TransactionKind==LedgerTransactionKind.Commission);
        if(settlement is null||fee is null||settlement.Amount!=facts.Principal||fee.Amount!=facts.Commission||
            items.Any(i=>i.BookId!=binding.BookId||i.FundId!=binding.FundId||i.Currency!="USD"||i.ExecutionGrantId is not null||
                i.Source.System!="IBKR-Emulator"||i.Source.OrderId!=binding.OpeningOrderId||i.Source.TradeId!=binding.TradeId||
                i.Source.SourceEventId!=facts.FillId)||settlement.Source.FillId!=facts.ExternalExecutionId||
            fee.Source.FillId!=facts.ExternalExecutionId+":commission")Fail();
    }

    public static void RequireClosingRules(RamRetainedFinancialRecoveryBinding binding,FinancialPostingConfiguration? configuration)
    {
        var settlement=configuration?.Rules.SingleOrDefault(r=>r.Kind==LedgerTransactionKind.TradeSettlement);
        var realized=configuration?.Rules.SingleOrDefault(r=>r.Kind==LedgerTransactionKind.RealizedPnl);
        if(configuration is null||configuration.BookId!=binding.BookId||configuration.FundId!=binding.FundId||!configuration.PeriodOpen||
            settlement is null||realized is null||realized.Debit!=settlement.Debit)
            throw new InvalidDataException("RECOVERY.ORIGINAL_PRINCIPAL_CLOSING_RULES_INCOMPATIBLE");
    }

    sealed class FixedClock(DateTime utc):TimeProvider{public override DateTimeOffset GetUtcNow()=>new(utc);}

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    static void Fail()=>throw new InvalidDataException("RECOVERY.ORIGINAL_COMMITTED_PRINCIPAL_ACCOUNTING_REQUIRED");
}
