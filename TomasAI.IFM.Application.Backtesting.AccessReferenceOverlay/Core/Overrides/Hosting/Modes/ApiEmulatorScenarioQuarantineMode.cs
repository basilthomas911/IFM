using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using System.Security.Cryptography;
using System.Text.Json;
using Newtonsoft.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.TradeDb.Schema;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;

public static partial class ApiServerModes
{
    sealed record EmulatorQuarantinePlan(PostFundTransactionsCommand Command, string OriginalEvidenceHash,
        string LedgerHash, string[] BrokerOrderIds, decimal EmulatorCashReversal);

    // Deliberately limited to the four identified, user-authorized development test scenarios.
    static readonly (int Trade, int Open, int Close)[] QuarantineTargets =
        [(3003,3102,3201),(3202,3302,3401),(3402,3502,3601),(3602,3702,3801)];

    static async Task QuarantineEmulatorScenariosAsync(WebApplication app, string[] args)
    {
        if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Emulator quarantine requires Development.");
        var directory = Path.GetFullPath(args.Single(x => x.StartsWith("--quarantine-emulator-test-scenarios=", StringComparison.OrdinalIgnoreCase)).Split('=',2)[1]);
        Directory.CreateDirectory(directory);
        var planPath = Path.Combine(directory,"quarantine-plan.json");
        var transactions = app.Services.GetRequiredService<IPostgresEventTransaction>();
        var container = app.Services.GetRequiredService<SimpleInjector.Container>();
        var store = container.GetInstance<IEmulatorLedgerStore>();
        var scenario = container.GetInstance<EmulatorScenario>();
        if (scenario.AccountAlias != "IFM-EMULATOR-PAPER" || scenario.IsolationScope != "development-trading" || !scenario.RequirePublishedMarketQuotes)
            throw new InvalidOperationException("The identified development emulator account and verified quote policy are required.");
        var checkpoint = store.Load() ?? throw new InvalidDataException("Original emulator checkpoint is missing.");
        var originals = await transactions.ExecuteOnceAsync(async (db, token) =>
        {
            var orders = await db.ScalarAsync("SELECT count(*) FROM portfolio.accepted_trade_order WHERE portfolio_id=101 AND fund_id=701 AND order_id=ANY($1) AND definition->>'BrokerEnvironment'='1';",
                [QuarantineTargets.SelectMany(x => new[]{x.Open,x.Close}).ToArray()],token);
            if (Convert.ToInt64(orders) != 8) throw new InvalidDataException("All eight source orders must belong to the development emulator.");
            var open = await db.ScalarAsync("SELECT count(*) FROM trade.strategy_position_current WHERE portfolioid=101 AND fundid=701 AND tradeid=ANY($1) AND isopen;",
                [QuarantineTargets.Select(x => x.Trade).ToArray()],token);
            if (Convert.ToInt64(open) != 0) throw new InvalidDataException("Quarantine cannot reopen or remove open exposure.");
            return await db.QueryAsync("""
                SELECT j.journal_id,j.journal_hash,(SELECT sum(e.debit) FROM portfolio_financial.ledger_entry e WHERE e.journal_id=j.journal_id),t.payload::text
                FROM portfolio_financial.ledger_transaction t JOIN portfolio_financial.ledger_journal j USING(transaction_id)
                WHERE t.portfolio_id=101 AND t.fund_id=701 AND t.kind IN(6,7,8,9)
                  AND t.payload#>>'{Source,TradeId}'=ANY($1) ORDER BY j.journal_id;
                """,[QuarantineTargets.Select(x => x.Trade.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()],
                row => new EmulatorScenarioReversal.OriginalJournal(row.GetInt64(0),row.GetString(1),row.GetDecimal(2),
                    JsonConvert.DeserializeObject<LedgerPostingRequest>(row.GetString(3)) ?? throw new InvalidDataException("Invalid original posting.")),token);
        });
        if (originals.Count != 30 || originals.Select(x => x.Posting.Source.TradeId).Distinct().Count() != 4)
            throw new InvalidDataException("The complete identified thirty original journals are required.");
        var evidenceHash = FinancialCanonicalHash.Compute(originals.ToArray());
        EmulatorQuarantinePlan plan;
        if (File.Exists(planPath))
            plan = JsonConvert.DeserializeObject<EmulatorQuarantinePlan>(await File.ReadAllTextAsync(planPath)) ?? throw new InvalidDataException("Invalid quarantine plan.");
        else
        {
            var at = DateTime.UtcNow;
            var authority = await transactions.ExecuteOnceAsync(async (db, token) =>
            {
                var revision = Convert.ToInt64(await db.ScalarAsync("SELECT financial_revision FROM portfolio_financial.financial_authority WHERE portfolio_id=101;",[],token));
                var rule = (string)(await db.ScalarAsync("SELECT payload::text FROM portfolio_financial.ledger_posting_rule WHERE book_id=1 AND kind=10 ORDER BY version DESC LIMIT 1;",[],token)
                    ?? throw new InvalidDataException("Reversal rule missing."));
                return (revision,Rule:JsonConvert.DeserializeObject<LedgerPostingRule>(rule)!);
            });
            var operation = Guid.NewGuid();
            var body = EmulatorScenarioReversal.Create(originals,authority.Rule,operation,at);
            var command = new PostFundTransactionsCommand { CommandId=operation,OperationId=operation,PortfolioId=101,EntityId=new(101),
                Subject=new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,"101"),
                RequestedAtUtc=at,ExpiresAtUtc=at.AddDays(1),ExpectedFinancialRevision=authority.revision,Body=body,
                Access=new("DevelopmentEmulatorScenarioQuarantine",["PortfolioAdministrator"]) };
            command=command with { InputSha256=FinancialCanonicalHash.Request(command) };
            var ids=checkpoint.Orders.Select(x=>x.Request.BrokerOrderId).Where(id=>QuarantineTargets.Any(t=>id.StartsWith($"101.701.{t.Open}.",StringComparison.Ordinal)||id.StartsWith($"101.701.{t.Close}.",StringComparison.Ordinal))).Order(StringComparer.Ordinal).ToArray();
            if(ids.Length!=8)throw new InvalidDataException("All eight original emulator orders are required.");
            var memory=new InMemoryEmulatorLedgerStore();
            memory.Save(checkpoint.IsolationScope is null ? EmulatorCheckpointScope.BindLegacy(checkpoint,scenario,CheckpointHash(checkpoint)) : checkpoint);
            var preview=new EmulatorLedger(scenario,new SystemEmulatorClock(),memory).QuarantineClosedScenarios(operation,evidenceHash,ids);
            plan=new(command,evidenceHash,CheckpointHash(checkpoint),ids,preview.CashReversal);
            await File.WriteAllTextAsync(planPath,JsonConvert.SerializeObject(plan,Formatting.Indented));
        }
        if(plan.OriginalEvidenceHash!=evidenceHash || plan.Command.InputSha256!=FinancialCanonicalHash.Request(plan.Command))
            throw new InvalidDataException("Original evidence or financial plan changed.");
        var existing=checkpoint.Quarantines?.SingleOrDefault(x=>x.OperationId==plan.Command.OperationId);
        if(existing is null && CheckpointHash(checkpoint)!=plan.LedgerHash &&
            CheckpointHash(checkpoint with {IsolationScope=null,AccountAlias=null})!=plan.LedgerHash)
            throw new InvalidDataException("Emulator ledger changed after quarantine preparation.");
        if(!args.Contains("--apply-emulator-quarantine",StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"Prepared quarantine of four closed test scenarios; 30 linked journal reversals; emulator cash reversal {plan.EmulatorCashReversal}. Plan: {planPath}");
            return;
        }
        await transactions.ExecuteOnceAsync(async (db,token)=>
        {
            await db.ExecuteAsync(TradeSchemaSql.EmulatorScenarioQuarantineCreate,[],token);
            foreach(var target in QuarantineTargets)
            {
                await db.ExecuteAsync("""
                    INSERT INTO trade.emulator_scenario_quarantine(portfolioid,fundid,tradeid,opening_order_id,closing_order_id,operation_id,evidence_hash,reason,state,created_at_utc)
                    VALUES(101,701,$1,$2,$3,$4,$5,'Synthetic fault-injection test scenario; exit limit never executable against actual quotes','Pending',$6)
                    ON CONFLICT(portfolioid,fundid,tradeid) DO NOTHING;
                    """,[target.Trade,target.Open,target.Close,plan.Command.OperationId,evidenceHash,plan.Command.RequestedAtUtc],token);
                var operation=await db.ScalarAsync("SELECT operation_id FROM trade.emulator_scenario_quarantine WHERE portfolioid=101 AND fundid=701 AND tradeid=$1;",[target.Trade],token);
                if(operation is not Guid id || id!=plan.Command.OperationId)throw new InvalidDataException("Conflicting quarantine operation.");
            }
            return true;
        });
        // A committed financial receipt remains authoritative after its admission deadline.
        // This lets an interrupted file/receipt phase roll forward without reposting money.
        var completed=await new PortfolioFinancialStore(transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(
            plan.Command.PortfolioId,plan.Command.OperationId,plan.Command.InputSha256);
        if(completed is null)
        {
            var idsAllocator=container.GetInstance<FinancialIdentityAllocator>();
            FinancialRequestValidation.Demand(plan.Command,"LedgerReverse",DateTime.UtcNow);
            var prepared=new List<PreparedLedgerPosting>();
            foreach(var item in plan.Command.Body.Items)
            {
                FinancialRequestValidation.DemandPosting(plan.Command,item,DateTime.UtcNow);
                prepared.Add(new(await idsAllocator.TransactionAsync(),await idsAllocator.JournalAsync(),item));
            }
            completed=await container.GetInstance<IGeneralLedgerStore>().PostAsync(plan.Command,prepared,
                (body,rule,previous,lines,remaining)=>LedgerPostingModel.Calculate(body,rule,previous,lines,remaining), info=>plan.Command.Complete(info));
        }
        if(existing is null)
        {
            store.Save(checkpoint.IsolationScope is null ? EmulatorCheckpointScope.BindLegacy(checkpoint,scenario,CheckpointHash(checkpoint)) : checkpoint);
            existing=new EmulatorLedger(scenario,new SystemEmulatorClock(),store).QuarantineClosedScenarios(plan.Command.OperationId,evidenceHash,plan.BrokerOrderIds);
        }
        if(existing.CashReversal!=plan.EmulatorCashReversal || existing.EvidenceHash!=evidenceHash)
            throw new InvalidDataException("Emulator quarantine receipt differs from prepared correction.");
        var receipt=JsonConvert.SerializeObject(new {Financial=completed,Emulator=existing},Formatting.Indented);
        await File.WriteAllTextAsync(Path.Combine(directory,"quarantine-receipt.json"),receipt);
        await transactions.ExecuteOnceAsync(async(db,token)=>
        {
            await db.ExecuteAsync("UPDATE trade.emulator_scenario_quarantine SET state='Complete',receipt=$2::jsonb WHERE operation_id=$1;",[plan.Command.OperationId,receipt],token);
            return true;
        });
        Console.WriteLine($"Completed quarantine {plan.Command.OperationId}: originals preserved; 30 linked financial reversals; emulator cash reversal {existing.CashReversal}; retry is idempotent.");
    }

    static string CheckpointHash(EmulatorLedgerCheckpoint checkpoint)=>Convert.ToHexString(SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(checkpoint)));
}
