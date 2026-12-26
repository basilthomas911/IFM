using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using Newtonsoft.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;

public static partial class ApiServerModes
{
    public static bool RequiresOfflineFinancialMaintenance(string[] args) => args.Any(argument =>
        argument.StartsWith("--quarantine-emulator-test-scenarios=", StringComparison.OrdinalIgnoreCase) ||
        argument.StartsWith("--reconcile-legacy-realization-cash=", StringComparison.OrdinalIgnoreCase) ||
        argument.StartsWith("--reconcile-emulator-opening-cash=", StringComparison.OrdinalIgnoreCase) ||
        argument.StartsWith("--settle-development-expiry=", StringComparison.OrdinalIgnoreCase) ||
        argument.StartsWith("--repair-development-trade-account=", StringComparison.OrdinalIgnoreCase));

    sealed record LegacyCashTrade(int TradeId, decimal Cash, decimal Asset, decimal Income, decimal Commission);
    sealed record LegacyCashPlan(PostFundTransactionsCommand Command, string EvidenceHash,
        LedgerPostingRule LegacyRule, LedgerPostingRule SettlementRule, LedgerPostingRule CurrentRule,
        LegacyCashTrade[] Before);
    static readonly int[] LegacyCashTrades = [1501,2103,2602,2802];

    static async Task ReconcileLegacyRealizationCashAsync(WebApplication app, string[] args)
    {
        if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Legacy cash reconciliation requires Development.");
        var directory=Path.GetFullPath(args.Single(x=>x.StartsWith("--reconcile-legacy-realization-cash=",StringComparison.OrdinalIgnoreCase)).Split('=',2)[1]);
        Directory.CreateDirectory(directory);
        var planPath=Path.Combine(directory,"reconciliation-plan.json");
        var transactions=app.Services.GetRequiredService<IPostgresEventTransaction>();
        var originals=await transactions.ExecuteOnceAsync(async(db,token)=>
        {
            var environment=await db.ScalarAsync("SELECT environment FROM portfolio_financial.ledger_book WHERE book_id=1 AND portfolio_id=101;",[],token);
            if(environment is not string text || text!="Emulator")throw new InvalidDataException("Only the identified development emulator book can be reconciled.");
            var positions=await db.QueryAsync("SELECT tradeid,isopen FROM trade.strategy_position_current WHERE portfolioid=101 AND fundid=701 AND tradeid=ANY($1);",
                [LegacyCashTrades],row=>(Trade:row.GetInt32(0),Open:row.GetBoolean(1)),token);
            if(positions.Count!=4 || positions.Any(x=>x.Open))throw new InvalidDataException("All four identified positions must remain closed.");
            return await db.QueryAsync("""
                SELECT j.journal_id,j.journal_hash,t.payload::text,
                    COALESCE(sum(e.debit-e.credit) FILTER(WHERE e.account_id=1),0),
                    COALESCE(sum(e.debit-e.credit) FILTER(WHERE e.account_id=4),0),
                    COALESCE(sum(e.credit-e.debit) FILTER(WHERE e.account_id=6),0)
                FROM portfolio_financial.ledger_transaction t JOIN portfolio_financial.ledger_journal j USING(transaction_id)
                JOIN portfolio_financial.ledger_entry e USING(journal_id)
                WHERE t.portfolio_id=101 AND t.fund_id=701 AND t.kind=8
                  AND t.payload#>>'{Source,TradeId}'=ANY($1)
                GROUP BY j.journal_id,t.payload ORDER BY j.journal_id;
                """,[LegacyCashTrades.Select(x=>x.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()],
                row=>new LegacyRealizationCashReclassification.OriginalJournal(row.GetInt64(0),row.GetString(1),
                    JsonConvert.DeserializeObject<LedgerPostingRequest>(row.GetString(2))!,row.GetDecimal(3),row.GetDecimal(4),row.GetDecimal(5)),token);
        });
        if(originals.Count!=5 || !originals.Select(x=>x.JournalId).SequenceEqual(new long[]{417,917,1105,1205,1817}))
            throw new InvalidDataException("Exactly the five identified original realization journals are required.");
        var evidence=FinancialCanonicalHash.Compute(originals.ToArray());
        LegacyCashPlan plan;
        if(File.Exists(planPath))plan=JsonConvert.DeserializeObject<LegacyCashPlan>(await File.ReadAllTextAsync(planPath))??throw new InvalidDataException("Invalid saved reconciliation plan.");
        else
        {
            var rules=await transactions.ExecuteOnceAsync((db,token)=>db.QueryAsync("""
                SELECT payload::text FROM portfolio_financial.ledger_posting_rule
                WHERE book_id=1 AND ((kind=8 AND version=1) OR (kind IN(6,8) AND status='Active')) ORDER BY kind,version;
                """,[],row=>JsonConvert.DeserializeObject<LedgerPostingRule>(row.GetString(0))!,token));
            var legacy=rules.Single(x=>x.Kind==LedgerTransactionKind.RealizedPnl && x.Version==1);
            var settlement=rules.Single(x=>x.Kind==LedgerTransactionKind.TradeSettlement);
            var current=rules.Single(x=>x.Kind==LedgerTransactionKind.RealizedPnl && x.Version!=1);
            if(settlement.Debit.AccountId!=4 || settlement.Credit.AccountId!=1 || current.Credit.AccountId!=6)
                throw new InvalidDataException("The expected Cash/Asset/RealizedPnl account bindings are required.");
            var before=await ReadLegacyCashTradesAsync(transactions);
            DemandLegacyCashState(before,false);
            var at=DateTime.UtcNow;var operation=Guid.NewGuid();
            var body=LegacyRealizationCashReclassification.Create(originals,legacy,settlement,current,operation,at);
            var revision=await transactions.ExecuteOnceAsync(async(db,token)=>Convert.ToInt64(await db.ScalarAsync(
                "SELECT financial_revision FROM portfolio_financial.financial_authority WHERE portfolio_id=101;",[],token)));
            var command=new PostFundTransactionsCommand { CommandId=operation,OperationId=operation,PortfolioId=101,EntityId=new(101),
                Subject=new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,"101"),
                RequestedAtUtc=at,ExpiresAtUtc=at.AddDays(1),ExpectedFinancialRevision=revision,Body=body,
                Access=new("DevelopmentLegacyRealizationCashReconciliation",["PortfolioAdministrator"]) };
            command=command with{InputSha256=FinancialCanonicalHash.Request(command)};
            plan=new(command,evidence,legacy,settlement,current,before);
            await File.WriteAllTextAsync(Path.Combine(directory,"original-realization-journals.json"),JsonConvert.SerializeObject(originals,Formatting.Indented));
            await File.WriteAllTextAsync(planPath,JsonConvert.SerializeObject(plan,Formatting.Indented));
        }
        var expected=LegacyRealizationCashReclassification.Create(originals,plan.LegacyRule,plan.SettlementRule,plan.CurrentRule,
            plan.Command.OperationId,plan.Command.RequestedAtUtc);
        if(plan.EvidenceHash!=evidence || plan.Command.InputSha256!=FinancialCanonicalHash.Request(plan.Command) ||
            FinancialCanonicalHash.Compute(expected)!=FinancialCanonicalHash.Compute(plan.Command.Body))
            throw new InvalidDataException("Original evidence or saved reconciliation content changed.");
        if(!args.Contains("--apply-legacy-realization-cash",StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"Prepared five linked cash/asset reclassifications; net cash increase {-expected.Items.Sum(x=>x.Amount)} USD; realized income and commissions preserved. Plan: {planPath}");
            return;
        }
        var completed=await new PortfolioFinancialStore(transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(101,
            plan.Command.OperationId,plan.Command.InputSha256);
        if(completed is null)
        {
            DemandLegacyCashState(await ReadLegacyCashTradesAsync(transactions),false);
            FinancialRequestValidation.Demand(plan.Command,"LedgerPost",DateTime.UtcNow);
            var allocator=app.Services.GetRequiredService<FinancialIdentityAllocator>();
            var prepared=new List<PreparedLedgerPosting>();
            foreach(var item in plan.Command.Body.Items)
            {
                FinancialRequestValidation.DemandPosting(plan.Command,item,DateTime.UtcNow);
                prepared.Add(new(await allocator.TransactionAsync(),await allocator.JournalAsync(),item));
            }
            completed=await app.Services.GetRequiredService<IGeneralLedgerStore>().PostAsync(plan.Command,prepared,
                (body,rule,previous,lines,remaining)=>LedgerPostingModel.Calculate(body,rule,previous,lines,remaining),info=>plan.Command.Complete(info));
        }
        var after=await ReadLegacyCashTradesAsync(transactions);DemandLegacyCashState(after,true);
        var delta=after.Sum(x=>x.Cash)-plan.Before.Sum(x=>x.Cash);
        if(delta!=275m)throw new InvalidDataException("The committed cash correction differs from the authorized 275 USD.");
        await File.WriteAllTextAsync(Path.Combine(directory,"reconciliation-receipt.json"),
            JsonConvert.SerializeObject(new{Completed=completed,Before=plan.Before,After=after,CashIncrease=delta},Formatting.Indented));
        Console.WriteLine($"Completed legacy cash reconciliation {plan.Command.OperationId}: five linked journals; cash +{delta} USD; original journals, realized P&L and fees preserved; all four closed trade cash balances reconcile.");
    }

    static async Task<LegacyCashTrade[]> ReadLegacyCashTradesAsync(IPostgresEventTransaction transactions)
        => (await transactions.ExecuteOnceAsync((db,token)=>db.QueryAsync("""
            SELECT t.payload#>>'{Source,TradeId}',
                COALESCE(sum(e.debit-e.credit) FILTER(WHERE e.account_id=1),0),
                COALESCE(sum(e.debit-e.credit) FILTER(WHERE e.account_id=4),0),
                COALESCE(sum(e.credit-e.debit) FILTER(WHERE e.account_id=6),0),
                COALESCE(sum(e.debit-e.credit) FILTER(WHERE e.account_id=3),0)
            FROM portfolio_financial.ledger_transaction t JOIN portfolio_financial.ledger_journal j USING(transaction_id)
            JOIN portfolio_financial.ledger_entry e USING(journal_id)
            WHERE t.portfolio_id=101 AND t.fund_id=701 AND t.payload#>>'{Source,TradeId}'=ANY($1)
            GROUP BY 1 ORDER BY 1;
            """,[LegacyCashTrades.Select(x=>x.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()],
            row=>new LegacyCashTrade(int.Parse(row.GetString(0),System.Globalization.CultureInfo.InvariantCulture),
                row.GetDecimal(1),row.GetDecimal(2),row.GetDecimal(3),row.GetDecimal(4)),token))).ToArray();

    static void DemandLegacyCashState(LegacyCashTrade[] states,bool corrected)
    {
        var income=new Dictionary<int,decimal>{{1501,-347.50m},{2103,-17.50m},{2602,77.50m},{2802,12.50m}};
        if(states.Length!=4 || states.Any(x=>!income.ContainsKey(x.TradeId) || x.Income!=income[x.TradeId] || x.Commission!=5.20m ||
            x.Asset!=(corrected?0:-x.Income) || x.Cash!=(corrected?x.Income:2*x.Income)-x.Commission))
            throw new InvalidDataException("Closed trade cash/asset/income/fee evidence is not the identified reconciliation state.");
    }
}
