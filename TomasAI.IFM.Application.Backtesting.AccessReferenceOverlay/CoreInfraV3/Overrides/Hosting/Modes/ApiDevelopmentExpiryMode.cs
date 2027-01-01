using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using Newtonsoft.Json;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.EventSourcing.Persistence.Command;
using TomasAI.IFM.Application.MarketData.Recovery;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Futures.Option.Command;
using TomasAI.IFM.Domain.Trade.Futures.Option.Command.Model;
using TomasAI.IFM.Domain.Trade.Futures.Option.Command.State;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;

public static partial class ApiServerModes
{
    // One offline, revision-fenced repair for the original 101/701 paper account.
    // Preserve the broker history and never synthesize a fill or charge commissions again.
    sealed record ExpiryItem(string Actor, long Version, StrategyPositionSnapshot Before,
        StrategyPositionSnapshot After, decimal Basis, decimal Movement);
    sealed record ExpiryPlan(string Database, string LedgerHash, DateTime At, string EvidenceHash,
        string LedgerCommand, string[] Positions, string[] Actors, long[] Versions,
        Dictionary<string,int> Quantities);

    static void CheckExpiry(bool valid, string reason)
    {
        if (!valid) throw new InvalidDataException("Expiry settlement refused: " + reason);
    }

    static async Task<ExpiryPlan> PrepareExpiryAsync(IPostgresEventTransaction transactions,
        EmulatorLedgerCheckpoint head, string database, DateTime at)
    {
        var original = EmulatorCheckpointScope.Hash(head);
        CheckExpiry(head.Cash == 1004677.20m && head.Sequence == 230 && head.Journal.Length == 230 &&
            head.Journal.Where((entry,index) => entry.Sequence != index + 1L).Count() == 0 &&
            head.Journal[^1].CashAfter == head.Cash && head.Orders.All(o => o.Filled || o.Cancelled) &&
            head.ExpirySettlement is null && head.SubmissionOwnerEpoch == 0, "unexpected history or working orders");
        var quarantine = head.Quarantines!.Single();
        var cashRepair = head.HistoricalCashReconciliations!.Single();
        var recovery = head.PositionRecoveries!.Single();
        var reversal = 0m;
        var isolated = new Dictionary<string,int>();
        foreach (var id in quarantine.BrokerOrderIds)
        {
            var order = head.Orders.Single(x => x.Request.BrokerOrderId == id && x.Filled);
            var facts = head.Observations.Where(x => x.BrokerOrderId == id).ToArray();
            foreach (var leg in order.Request.Legs)
            {
                var fills = facts.Where(x => x.Kind == FrameworkObservationKind.Execution && x.LegId == leg.LegId).ToArray();
                CheckExpiry(fills.Sum(x => x.SignedQuantity) == leg.SignedQuantity, "quarantine quantity");
                isolated[leg.ContractId] = isolated.GetValueOrDefault(leg.ContractId) + leg.SignedQuantity;
                reversal += fills.Sum(x => x.SignedQuantity * x.Price * leg.CashMultiplier);
            }
            reversal += facts.Where(x => x.Kind == FrameworkObservationKind.Commission).Sum(x => x.Commission);
        }
        CheckExpiry(isolated.Values.All(q => q == 0) && reversal == quarantine.CashReversal &&
            head.Journal[225].CashAfter + reversal == cashRepair.CashBefore &&
            cashRepair.CashBefore + cashRepair.Evidence.Sum(x => x.CashMovement) == cashRepair.CashAfter &&
            recovery.CashAdjustment == recovery.Openings.SelectMany(o => o.Legs)
                .Sum(l => -l.SignedQuantity * l.Price * (l.VerifiedMultiplier - l.OriginalMultiplier)) &&
            cashRepair.CashAfter + recovery.CashAdjustment == head.Cash, "historical repair chain");

        return await transactions.ExecuteOnceAsync(async (db, ct) =>
        {
            async Task<decimal> Number(string sql, params object[] args)
                => Convert.ToDecimal(await db.ScalarAsync(sql, args, ct));
            CheckExpiry(await Number("SELECT count(*) FROM trade.emulator_scenario_quarantine WHERE operation_id=$1 AND evidence_hash=$2 AND state='Complete'", quarantine.OperationId, quarantine.EvidenceHash) == 4 &&
                await Number("SELECT count(*) FROM trade.development_account_reconciliation WHERE operation_id=$1", recovery.OperationId) == 1 &&
                await Number("SELECT count(*) FROM trade.emulator_close_price_reconciliation WHERE applied") == 1,
                "external repair receipts");
            foreach (var fact in cashRepair.Evidence)
                CheckExpiry(await Number("""
                    SELECT count(*) FROM portfolio_financial.ledger_journal j JOIN portfolio_financial.ledger_entry e USING(journal_id)
                    WHERE j.journal_id=$1 AND j.journal_hash=$2 AND j.book_id=1 AND e.account_id=1 AND e.debit-e.credit=$3
                    """, fact.JournalId, fact.JournalHash, fact.CashMovement) == 1, "cash journal " + fact.JournalId);
            CheckExpiry(await Number("SELECT sum(balance) FROM portfolio_financial.ledger_account_balance WHERE book_id=1 AND account_id=1") == head.Cash &&
                await Number("SELECT sum(debit-credit) FROM portfolio_financial.ledger_entry WHERE book_id=1 AND account_id=1") == head.Cash &&
                await Number("SELECT count(*) FROM portfolio_financial.financial_encumbrance WHERE portfolio_id=101 AND status='Pending'") == 0,
                "book cash or outstanding encumbrances");
            var revision = (long)await Number("SELECT financial_revision FROM portfolio_financial.financial_authority WHERE portfolio_id=101 AND book_id=1 AND operating_state='Active'");
            var positions = await db.QueryAsync("SELECT payload FROM trade.strategy_position_current WHERE isopen ORDER BY orderid",
                [], r => MessagePackBinarySerializer.Shared.Deserialize<StrategyPositionSnapshot>(r.GetFieldValue<byte[]>(0))!, ct);
            CheckExpiry(positions.Select(p => p.Id.Trade.OrderId).SequenceEqual(new[]{1601,1701,2202,2302,2406,2502}) &&
                await Number("SELECT count(*) FROM trade.open_position_route") == 22, "open position set");
            var items = new List<ExpiryItem>();
            var net = new Dictionary<string,int>();
            foreach (var position in positions)
            {
                var trade = position.Id.Trade;
                var actor = trade.OrderId == 2502 ? "FuturesVerticalSpreadTradePosition" : "FuturesIronCondorTradePosition";
                var source = await ReadAccountRepairSourceAsync<PositionChangedEvent>(db, $"Command.{actor}Command.{position.Id.Format()}", ct);
                CheckExpiry(trade.PortfolioId == 101 && trade.FundId == 701 && position.IsOpen &&
                    position.Phase == StrategyPositionPhase.EndOfDay && position.AsOfUtc < at &&
                    position.ContractCashMultiplier == 50 && position.RealizedPnl == 0 &&
                    FinancialCanonicalHash.Compute(source.Fact.PositionSnapshot) == FinancialCanonicalHash.Compute(position),
                    "position owner " + trade.OrderId);
                var quotes = position.EndOfDayClosingQuotes!;
                CheckExpiry(quotes.Length == position.Legs.Length && quotes.All(q => q.ExpiryFixing != null), "missing expiry evidence");
                VerifiedExpiryFixing.RequireOffsetDelivery(position, quotes, position.AsOfUtc);
                foreach (var leg in position.Legs)
                {
                    var quote = quotes.Single(x => x.ContractId == leg.ContractId);
                    var raw = await db.ScalarAsync("SELECT original_record FROM market_data.position_eod_quote_original WHERE sha256=$1;", [quote.SourceArchiveSha256], ct);
                    VerifiedExpiryFixing.Verify(quote, (byte[])raw!);
                    CheckExpiry(leg.Expiry == new DateOnly(2026,11,20) && leg.CurrentPrice == quote.MarkPrice &&
                        quote.ExpiryFixing!.Price == quote.MarkPrice && leg.SignedQuantity != 0, "fixing price or expiry");
                    var ordinary = head.Observations.Count(x => x.Kind == FrameworkObservationKind.Execution &&
                        x.LegId == leg.TradeLegId && x.ContractId == leg.ContractId && x.SignedQuantity == leg.SignedQuantity &&
                        x.Price == leg.OpeningPrice && !quarantine.BrokerOrderIds.Contains(x.BrokerOrderId));
                    var restored = recovery.Openings.Where(o => o.TradeIdentity == trade.Format()).SelectMany(o => o.Legs)
                        .Count(x => x.ContractId == leg.ContractId && x.SignedQuantity == leg.SignedQuantity &&
                            x.Price == leg.OpeningPrice && x.ExternalExecutionId.Contains($"-{leg.TradeLegId:N}-", StringComparison.Ordinal));
                    CheckExpiry(ordinary + restored == 1, "opening fill evidence");
                    net[leg.ContractId] = net.GetValueOrDefault(leg.ContractId) + leg.SignedQuantity;
                }
                var basis = position.Legs.Sum(l => l.SignedQuantity * l.OpeningPrice * 50m);
                var movement = position.Legs.Sum(l => l.SignedQuantity * l.CurrentPrice * 50m);
                CheckExpiry(await Number("""
                    SELECT sum(debit-credit) FROM portfolio_financial.ledger_entry WHERE book_id=1 AND account_id=4
                    AND fund_id=701 AND order_id=$1 AND trade_id=$2
                    """, trade.OrderId,trade.TradeId) == basis, "asset basis");
                var machine = new StrategyPositionActorStateMachine();
                machine.Replay(position);
                CheckExpiry(machine.Close(at).Accepted && machine.Current!.RealizedPnl * 50m == movement - basis, "position close");
                items.Add(new(actor,source.Version,position,machine.Current! with { EndOfDayClosingQuotes = quotes },basis,movement));
            }
            var quantities = net.Where(x => x.Value != 0).ToDictionary();
            CheckExpiry(head.Positions.Length == quantities.Count && head.Positions.All(p => quantities.GetValueOrDefault(p.ContractId) == p.SignedQuantity) &&
                items.Sum(x => x.Basis) == -5170m && items.Sum(x => x.Movement) == -8750m, "net broker positions or value");
            var rules = await db.QueryAsync("SELECT payload::text FROM portfolio_financial.ledger_posting_rule WHERE book_id=1 AND kind IN (6,8) AND status='Active'",
                [], r => JsonConvert.DeserializeObject<LedgerPostingRule>(r.GetString(0))!,ct);
            var hash = FinancialCanonicalHash.Compute(new { original, revision, items, rules = rules.OrderBy(r => r.Kind).ToArray() });
            var operation = new Guid(Convert.FromHexString(hash)[..16]);
            var postings = new List<LedgerPostingRequest>();
            foreach (var item in items)
            {
                var id = item.Before.Id.Trade;
                foreach (var (kind,amount) in new[] { (LedgerTransactionKind.TradeSettlement,-item.Movement),
                    (LedgerTransactionKind.RealizedPnl,item.Movement-item.Basis) })
                {
                    if (amount == 0) continue;
                    var rule = rules.Single(x => x.Kind == kind);
                    var reference = $"Expiry:{id.Format()}:20261120:{kind}";
                    var observed = item.Before.EndOfDayClosingQuotes![0].ExpiryFixing!.Convention.ExpirationUtc.UtcDateTime;
                    postings.Add(new() {
                        BookId = 1, FundId = 701, TransactionKind = kind, AccountingDate = DateOnly.FromDateTime(at),
                        ValueDate = new(2026,11,20), Currency = "USD", Amount = amount,
                        Description = "Verified offset option expiry, no broker fill", PostingRule = new()
                            { RuleId = rule.RuleId, Version = rule.Version, ContentHash = rule.ContentHash },
                        Source = new() { System = "IFM-VerifiedOptionExpiry", SourceEntityId = id.Format(),
                            SourceEventId = RepairId(operation,reference), SourceSequence = item.Version + 1,
                            SourceContentHash = hash, OccurredAtUtc = observed, OrderId = id.OrderId, TradeId = id.TradeId, FillId = reference },
                        MovementEvidence = new() { Status = MovementStatus.Confirmed, SourceReference = reference,
                            ObservedAtUtc = observed, ReceivedAtUtc = at, ValidUntilUtc = at.AddDays(1), ContentHash = hash }
                    });
                }
            }
            var command = new PostFundTransactionsCommand {
                CommandId = operation, OperationId = operation, PortfolioId = 101, EntityId = new(101),
                Subject = new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,"101"),
                ExpectedFinancialRevision = revision, RequestedAtUtc = at, ExpiresAtUtc = at.AddDays(1),
                Access = new("DevelopmentExpirySettlement",["PortfolioAdministrator"]),
                Body = new() { BookId = 1, Items = [..postings], BatchSourceReference = $"Expiry:{operation:N}",
                    ManifestHash = FinancialCanonicalHash.Compute(postings.ToArray()) }
            };
            command = command with { InputSha256 = FinancialCanonicalHash.Request(command) };
            return new ExpiryPlan(database,original,at,hash,Convert.ToBase64String(MessagePackBinarySerializer.Shared.Serialize(command)),
                items.Select(x => Convert.ToBase64String(MessagePackBinarySerializer.Shared.Serialize(x.After))).ToArray(),
                items.Select(x => x.Actor).ToArray(),items.Select(x => x.Version).ToArray(),quantities);
        });
    }

    static async Task SettleDevelopmentExpiryAsync(WebApplication app, string[] args)
    {
        if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Development only.");
        var directory = Path.GetFullPath(args.Single(x => x.StartsWith("--settle-development-expiry=",StringComparison.OrdinalIgnoreCase)).Split('=',2)[1]);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory,"expiry-plan.json");
        var transactions = app.Services.GetRequiredService<IPostgresEventTransaction>();
        var database = (string)(await transactions.ExecuteOnceAsync((db,ct) => db.ScalarAsync("SELECT current_database()",[],ct)))!;
        var expected = args.Single(x => x.StartsWith("--expiry-database=",StringComparison.Ordinal)).Split('=',2)[1];
        CheckExpiry(database == expected && database is "ifm_application_development" or "ifm_expiry_rehearsal_20261214", "database");
        var container = app.Services.GetRequiredService<SimpleInjector.Container>();
        var store = container.GetInstance<IEmulatorLedgerStore>();
        var scenario = container.GetInstance<EmulatorScenario>();
        CheckExpiry(scenario.AccountAlias == "IFM-EMULATOR-PAPER" && scenario.IsolationScope == "development-trading" &&
            scenario.RequirePublishedMarketQuotes && store is FileEmulatorLedgerStore file &&
            string.Equals(file.EffectivePath, Path.GetFullPath(args.Single(x => x.StartsWith("--expiry-ledger=",StringComparison.Ordinal)).Split('=',2)[1]),StringComparison.OrdinalIgnoreCase),
            "paper emulator identity or path");
        var head = store.Load() ?? throw new InvalidDataException("No emulator checkpoint.");
        var ledger = new EmulatorLedger(scenario,new SystemEmulatorClock(),store);
        if (!File.Exists(path))
        {
            var created = await PrepareExpiryAsync(transactions,head,database,DateTime.UtcNow);
            await File.WriteAllTextAsync(path,JsonConvert.SerializeObject(created,Formatting.Indented));
            await File.WriteAllTextAsync(path+".sha256", FinancialCanonicalHash.Compute(created));
        }
        var plan = JsonConvert.DeserializeObject<ExpiryPlan>(await File.ReadAllTextAsync(path))!;
        var planHash = FinancialCanonicalHash.Compute(plan);
        CheckExpiry(plan.Database == database && planHash == await File.ReadAllTextAsync(path+".sha256"), "plan identity");
        var command = MessagePackBinarySerializer.Shared.Deserialize<PostFundTransactionsCommand>(Convert.FromBase64String(plan.LedgerCommand))!;
        CheckExpiry(command.InputSha256 == FinancialCanonicalHash.Request(command) &&
            command.Body.Items.Length == 11 && plan.Positions.Length == 6, "command content");
        var completed = await new PortfolioFinancialStore(transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(
            101,command.OperationId,command.InputSha256);
        if (completed is null)
        {
            var verified = await PrepareExpiryAsync(transactions,head,database,plan.At);
            CheckExpiry(FinancialCanonicalHash.Compute(verified) == planHash && ledger.LedgerHash == plan.LedgerHash, "source changed");
            var memory = new InMemoryEmulatorLedgerStore();
            memory.Save(head);
            var trial = new EmulatorLedger(scenario,new SystemEmulatorClock(),memory);
            trial.SettleDevelopmentExpiry(command.OperationId,plan.LedgerHash,plan.EvidenceHash,planHash,plan.Quantities,-8750m);
            VerifySettledRecovery(memory.Load()!, scenario);
            FinancialRequestValidation.Demand(command,"LedgerPost",DateTime.UtcNow);
            foreach (var item in command.Body.Items) FinancialRequestValidation.DemandPosting(command,item,DateTime.UtcNow);
            Console.WriteLine($"EXPIRY PREVIEW {database} {planHash} six strategies, eleven postings; USD 1004677.20 -> 995927.20.");
        }
        if (!args.Contains("--apply-expiry="+planHash,StringComparer.Ordinal)) return;
        if (completed is null)
        {
            var ids = app.Services.GetRequiredService<FinancialIdentityAllocator>();
            var prepared = new List<PreparedLedgerPosting>();
            foreach (var item in command.Body.Items) prepared.Add(new(await ids.TransactionAsync(),await ids.JournalAsync(),item));
            completed = await app.Services.GetRequiredService<IGeneralLedgerStore>().PostAsync(command,prepared,
                (body,rule,prior,lines,remaining) => LedgerPostingModel.Calculate(body,rule,prior,lines,remaining),info => command.Complete(info));
        }
        var writer = app.Services.GetRequiredService<IDbContextFactory>().TradeDb as IEnlistedTradeDbWriter
            ?? throw new InvalidOperationException("Enlisted projection required.");
        await transactions.ExecuteOnceAsync(async (db,ct) =>
        {
            async Task<decimal> Number(string sql, params object[] args) => Convert.ToDecimal(await db.ScalarAsync(sql,args,ct));
            CheckExpiry(await Number("SELECT sum(balance) FROM portfolio_financial.ledger_account_balance WHERE book_id=1 AND account_id=1") == 995927.20m &&
                await Number("SELECT sum(balance) FROM portfolio_financial.ledger_account_balance WHERE book_id=1 AND account_id=4") == 0 &&
                await Number("SELECT count(*) FROM portfolio_financial.ledger_transaction WHERE book_id=1 AND source_system='IFM-VerifiedOptionExpiry'") == 11,
                "accounting results");
            if (await Number("SELECT count(*) FROM trade.development_account_reconciliation WHERE operation_id=$1 AND input_hash=$2", command.OperationId,planHash) == 1)
                return true;
            for (var i = 0; i < plan.Positions.Length; i++)
            {
                var position = MessagePackBinarySerializer.Shared.Deserialize<StrategyPositionSnapshot>(Convert.FromBase64String(plan.Positions[i]))!;
                var actor = plan.Actors[i];
                var control = new ReconcileHistoricalOptionPositionCommand {
                    CommandId = RepairId(command.OperationId,"expiry-"+position.Id.Format()), EntityId = position.Id,
                    Subject = new(ActorType.Command,actor+"Command",ReconcileHistoricalOptionPositionCommand.Verb,position.Id.Format()),
                    ExpectedStreamVersion = plan.Versions[i], EvidenceHash = plan.EvidenceHash
                };
                await db.ReserveCommandAsync(control,ct);
                PositionChangedEvent fact = actor == "FuturesVerticalSpreadTradePosition"
                    ? new VerticalSpreadPositionChangedEvent() : new IronCondorPositionChangedEvent();
                fact = fact with { Id = control.CommandId, CommandId = control.CommandId, EntityId = position.Id,
                    Subject = new(ActorType.Event,actor+"Event",PositionChangedEvent.Verb,position.Id.Format()),
                    PositionSnapshot = position, EventSource = "VerifiedOptionExpiry:"+plan.EvidenceHash, ReceivedOn = plan.At };
                await db.AppendAsync(new EnlistedEventAppend(control.StreamId,control.CommandId,fact,plan.Versions[i]),ct);
                await writer.ProjectPositionAsync(db,position,ct);
            }
            CheckExpiry(await Number("SELECT count(*) FROM trade.strategy_position_current WHERE isopen") == 0 &&
                await Number("SELECT count(*) FROM trade.open_position_route") == 0, "open positions after projection");
            await db.ExecuteAsync("INSERT INTO trade.development_account_reconciliation(operation_id,input_hash) VALUES($1,$2)",[command.OperationId,planHash],ct);
            return true;
        });
        var receipt = ledger.SettleDevelopmentExpiry(command.OperationId,plan.LedgerHash,plan.EvidenceHash,
            FinancialCanonicalHash.Compute(completed),plan.Quantities,-8750m);
        var final = store.Load()!;
        CheckExpiry(final.Cash == 995927.20m && final.Positions.Length == 0 && final.ExpirySettlement == receipt, "durable emulator receipt");
        VerifySettledRecovery(final,scenario);
        await File.WriteAllTextAsync(Path.Combine(directory,"expiry-receipt.json"),JsonConvert.SerializeObject(new {
            database, planHash, receipt, completed, final.Cash, final.CommitRevision },Formatting.Indented));
        Console.WriteLine($"EXPIRY VERIFIED {database} {planHash} {final.CommitRevision}");
    }

    // This test fences and releases only an in-memory copy, never the configured broker.
    static void VerifySettledRecovery(EmulatorLedgerCheckpoint snapshot, EmulatorScenario scenario)
    {
        var memory = new InMemoryEmulatorLedgerStore();
        memory.Save(snapshot);
        var owner = new EmulatorLedger(scenario,new SystemEmulatorClock(),memory);
        var request = new FrameworkSubmissionRecoveryRequest(scenario.AccountAlias,0,snapshot.CommitRevision,100000);
        var recovered = owner.CaptureSubmissionRecovery(request);
        CheckExpiry(recovered.Orders.Length == 26 && recovered.Observations.Length == 226 &&
            recovered.Account.Positions.Length == 0 && recovered.Account.CashBalance == 995927.20m,
            "broker recovery from settled checkpoint");
        var restarted = new EmulatorLedger(scenario,new SystemEmulatorClock(),memory);
        CheckExpiry(restarted.CaptureSubmissionRecovery(request).OwnerEpoch == recovered.OwnerEpoch,
            "repeated recovery changed epoch");
        restarted.ReleaseSubmissionOwnership(recovered.OwnerEpoch);
        CheckExpiry(!restarted.ReadSubmissionOwnership().ExclusiveOwnerActive,"ownership release");
        Console.WriteLine("EXPIRY recovery and release verified in memory.");
    }
}
