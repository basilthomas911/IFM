using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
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
    sealed record DevelopmentAccountRepairPlan(Guid OperationId,string LedgerHash,string SourceEvidenceHash,
        AmendOptionTradeEvidenceCommand Amendment,PostFundTransactionsCommand LedgerCommand,
        EstablishedTradeDefinition CorrectedTrade,EstablishedTradeDefinition RestoredTrade,
        StrategyPositionSnapshot CorrectedPosition,StrategyPositionSnapshot RestoredOpeningPosition,StrategyPositionSnapshot RestoredPosition,
        long TradeVersion,long PositionVersion,EmulatorRecoveredOpening[] Openings);
    static Guid RepairId(Guid operation,string role)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(operation.ToString("N")+":"+role))[..16]);

    static async Task<(T Fact,long Version)> ReadAccountRepairSourceAsync<T>(IEnlistedPostgresTransaction db,string pattern,CancellationToken token) where T:class,IEvent
    {
        var rows=await db.QueryAsync("""
            SELECT e.EventVersion,n.EventTypeName,e.StreamVersion,e.EventPayload FROM event_stream_id s
            JOIN event_log e ON e.EventStreamId=s.EventStreamId AND e.StreamVersion=s.CurrentVersion
            JOIN event_name_id n ON n.EventNameId=e.EventNameId WHERE s.EventStream LIKE $1;
            """,[pattern],r=>new EventStreamReadModel {EventVersion=r.GetInt64(0),EventTypeName=r.GetString(1),StreamVersion=r.GetInt64(2),EventData=r.GetFieldValue<byte[]>(3)},token);
        var row=rows.Single();
        return (row.ToDomainEvent() as T ?? throw new InvalidDataException("Unexpected original source fact."),row.StreamVersion);
    }

    static async Task RepairDevelopmentTradeAccountAsync(WebApplication app,string[] args)
    {
        if(!app.Environment.IsDevelopment())throw new InvalidOperationException("Development account repair requires Development.");
        var directory=Path.GetFullPath(args.Single(x=>x.StartsWith("--repair-development-trade-account=",StringComparison.OrdinalIgnoreCase)).Split('=',2)[1]);
        Directory.CreateDirectory(directory);var path=Path.Combine(directory,"repair-plan.json");
        var transactions=app.Services.GetRequiredService<IPostgresEventTransaction>();
        var container=app.Services.GetRequiredService<SimpleInjector.Container>();
        var store=container.GetInstance<IEmulatorLedgerStore>();var scenario=container.GetInstance<EmulatorScenario>();
        if(scenario.AccountAlias!="IFM-EMULATOR-PAPER" || scenario.IsolationScope!="development-trading" || !scenario.RequirePublishedMarketQuotes)
            throw new InvalidDataException("Only the identified verified-quote development emulator is supported.");
        var checkpoint=store.Load()??throw new InvalidDataException("Emulator checkpoint missing.");
        DevelopmentAccountRepairPlan plan;
        if(File.Exists(path))plan=JsonConvert.DeserializeObject<DevelopmentAccountRepairPlan>(await File.ReadAllTextAsync(path))??throw new InvalidDataException("Invalid repair plan.");
        else
        {
            var inputs=await transactions.ExecuteOnceAsync(async(db,ct)=> {
                var environment=await db.ScalarAsync("SELECT environment FROM portfolio_financial.ledger_book WHERE book_id=1 AND portfolio_id=101;",[],ct);
                if(environment is not string value || value!="Emulator")throw new InvalidDataException("Expected emulator book.");
                var trade=await ReadAccountRepairSourceAsync<OptionTradeChangedEvent>(db,"Command.FuturesOptionTradeCommand.101.701.1601.1001",ct);
                var position=await ReadAccountRepairSourceAsync<IronCondorPositionChangedEvent>(db,"Command.FuturesIronCondorTradePositionCommand.101.701.1601.1001.%",ct);
                var execution=await ReadAccountRepairSourceAsync<OrderExecutionChangedEvent>(db,"Command.OrderExecutionCommand.101.701.1701.%",ct);
                var missing=await db.ScalarAsync("SELECT count(*) FROM trade.established_trade WHERE portfolioid=101 AND tradeid=1101;",[],ct);
                var missingSource=await db.ScalarAsync("SELECT count(*) FROM event_stream_id WHERE eventstream LIKE 'Command.FuturesOptionTradeCommand.101.701.1701.1101' OR eventstream LIKE 'Command.FuturesIronCondorTradePositionCommand.101.701.1701.1101.%';",[],ct);
                if(Convert.ToInt64(missing)!=0 || Convert.ToInt64(missingSource)!=0)throw new InvalidDataException("Trade 1101 restoration requires absent current and source streams.");
                var originals=await db.QueryAsync("""
                    SELECT j.journal_id,t.payload::text FROM portfolio_financial.ledger_transaction t
                    JOIN portfolio_financial.ledger_journal j USING(transaction_id)
                    WHERE t.book_id=1 AND t.fund_id=701 AND t.kind=6 AND t.source_system='IBKR-Emulator' AND t.payload#>>'{Source,TradeId}'='1001'
                    ORDER BY j.journal_id;
                    """,[],r=>(Journal:r.GetInt64(0),Posting:JsonConvert.DeserializeObject<LedgerPostingRequest>(r.GetString(1))!),ct);
                var rule=await db.ScalarAsync("SELECT payload::text FROM portfolio_financial.ledger_posting_rule WHERE book_id=1 AND kind=6 AND status='Active';",[],ct);
                var revision=Convert.ToInt64(await db.ScalarAsync("SELECT financial_revision FROM portfolio_financial.financial_authority WHERE portfolio_id=101;",[],ct));
                return (trade,position,execution,originals,Rule:JsonConvert.DeserializeObject<LedgerPostingRule>((string)rule!)!,revision);
            });
            var original=inputs.trade.Fact.EstablishedTradeDefinition;var current=inputs.position.Fact.PositionSnapshot;
            if(original.Id!=new TradeEntityId(101,701,1601,1001) || original.Legs.Any(l=>l.CashMultiplier!=1) || current.ContractCashMultiplier!=1 ||
                current.EndOfDayClosingQuotes is not {Length:4} proofs || proofs.Any(q=>q.ExpiryFixing?.Covers(q,current.AsOfUtc)!=true || q.ExpiryFixing.Convention.Multiplier!=50))
                throw new InvalidDataException("Exact original multiplier error and qualified contract proof are required.");
            var operation=Guid.NewGuid();var at=DateTime.UtcNow;
            var amended=original.Legs.Select(l=>proofs.Any(q=>q.ContractId==l.ContractId)?l with{CashMultiplier=50}:throw new InvalidDataException("Missing contract proof.")).ToArray();
            var amendment=new AmendOptionTradeEvidenceCommand{CommandId=RepairId(operation,"amend"),AmendmentId=operation,EntityId=original.Id,
                Subject=new(ActorType.Command,"FuturesOptionTradeCommand",AmendOptionTradeEvidenceCommand.Verb,original.Id.Format()),
                ExpectedEvidenceRevision=original.EvidenceRevision,CorrectedLegs=amended,ReconciliationReason="Verified ES option cash multiplier 1 -> 50; original executions preserved",ReconciliationEvidence=FinancialCanonicalHash.Compute(proofs)};
            var state=new FuturesOptionTradeCommandState();
            new CreateOptionTradeCommand{CommandId=Guid.NewGuid(),EntityId=original.Id,Trade=original,
                Subject=new(ActorType.Command,"FuturesOptionTradeCommand",CreateOptionTradeCommand.Verb,original.Id.Format())}.Execute(state);
            state.AcceptChanges();if(!amendment.Execute(state).Success)throw new InvalidDataException("Trade multiplier amendment rejected.");
            var corrected=state.Current!;var restored=HistoricalOptionAccountRecovery.RestoreTrade(inputs.execution.Fact,1101);
            var fixedPosition=HistoricalOptionAccountRecovery.CorrectPositionMultiplier(current,corrected,at);
            var restoredOpening=HistoricalOptionAccountRecovery.RestorePosition(restored);
            var quoteStore=app.Services.GetRequiredService<IPositionEndOfDayRecoveryStore>();
            var underlying=proofs[0].ExpiryFixing!;var quoteTemplate=proofs[0];
            var raw=await transactions.ExecuteOnceAsync((db,ct)=>db.ScalarAsync("SELECT original_record FROM market_data.position_eod_quote_original WHERE sha256=$1;",[quoteTemplate.SourceArchiveSha256],ct));
            var originalRecord=raw as byte[]??throw new InvalidDataException("Original expiry statistic missing.");
            var quotes=new List<StoredPositionClosingQuote>();
            foreach(var leg in restored.Legs) {
                var reference=await quoteStore.ResolveInstrumentAsync(leg.ContractId,current.ValueDate,CancellationToken.None)??throw new InvalidDataException("Restored contract reference missing.");
                if(reference.ExpiryConvention is not {} convention || reference.UnderlyingInstrumentId!=underlying.UnderlyingInstrumentId ||
                    reference.UnderlyingPublisherId!=underlying.UnderlyingPublisherId || convention.ExpirationUtc!=underlying.Convention.ExpirationUtc)
                    throw new InvalidDataException("The original fixing must cover the exact restored contract and expiry.");
                var proof=underlying with{Convention=convention,ReferencePayloadSha256=reference.ReferencePayloadSha256};
                var quote=quoteTemplate with{ContractId=leg.ContractId,InstrumentId=reference.InstrumentId,ExpiryFixing=proof,EvidenceId=string.Empty};
                VerifiedExpiryFixing.Verify(quote,originalRecord);
                quote=quote with{EvidenceId=Convert.ToHexString(SHA256.HashData(MessagePackBinarySerializer.Shared.Serialize(quote)))};
                quotes.Add(quote);
            }
            var restoredPosition=HistoricalOptionAccountRecovery.RestoreExpiredPosition(restored,current.ValueDate,quotes);
            var posted=original.OriginalFills.ToDictionary(f=>f.ExecutionFillId,f=>{
                var journal=inputs.originals.Single(x=>x.Posting.Source.FillId==f.ExternalExecutionId);
                return new PostedOpeningSettlement(journal.Journal,journal.Posting.Amount); });
            var body=OpeningMultiplierReconciliation.Create(original,amended,new(1,701,new(),[inputs.Rule],true,DateOnly.FromDateTime(at)),posted,operation,at);
            if(-body.Items.Sum(x=>x.Amount)!=377.30m)throw new InvalidDataException("Authorized cash correction must equal 377.30 USD.");
            var ledger=new PostFundTransactionsCommand{CommandId=RepairId(operation,"ledger"),OperationId=RepairId(operation,"ledger"),PortfolioId=101,EntityId=new(101),
                Subject=new(ActorType.Command,PostFundTransactionsCommand.Actor,PostFundTransactionsCommand.Verb,"101"),Body=body,ExpectedFinancialRevision=inputs.revision,
                RequestedAtUtc=at,ExpiresAtUtc=at.AddDays(1),Access=new("DevelopmentAccountRepair",["PortfolioAdministrator"])};
            ledger=ledger with{InputSha256=FinancialCanonicalHash.Request(ledger)};
            var openings=new[]{(Trade:original,Old:1m),(Trade:restored,Old:50m)}.Select(item=> {
                var prefix=checkpoint.HistoricalCashReconciliations!.SelectMany(r=>r.Evidence).Single(e=>e.SourceReference==item.Trade.OriginalFills[0].ExternalExecutionId).BrokerOrderId;
                return new EmulatorRecoveredOpening(item.Trade.Id.Format(),prefix,item.Trade.OriginalFills.Select(f=>new EmulatorRecoveredOpeningLeg(f.ContractId,f.ExternalExecutionId,f.SignedQuantity,f.Price,f.Commission,item.Old,50)).ToArray());
            }).ToArray();
            plan=new(operation,EmulatorCheckpointScope.Hash(checkpoint),FinancialCanonicalHash.Compute(new{inputs.trade,inputs.position,inputs.execution,inputs.originals}),amendment,ledger,
                corrected,restored,fixedPosition,restoredOpening,restoredPosition,inputs.trade.Version,inputs.position.Version,openings);
            var file=((IEmulatorLedgerFileEvidence)store).CaptureEvidence(checkpoint);File.Copy(file.EffectivePath,Path.Combine(directory,"emulator-ledger.before.json"),false);
            await File.WriteAllTextAsync(path,JsonConvert.SerializeObject(plan,Formatting.Indented));
            await File.WriteAllTextAsync(Path.Combine(directory,"repair-plan.sha256"),FinancialCanonicalHash.Compute(plan));
        }
        var planHash=FinancialCanonicalHash.Compute(plan);
        if(await File.ReadAllTextAsync(Path.Combine(directory,"repair-plan.sha256"))!=planHash)
            throw new InvalidDataException("Frozen account recovery plan changed.");
        if(plan.LedgerCommand.InputSha256!=FinancialCanonicalHash.Request(plan.LedgerCommand))throw new InvalidDataException("Frozen financial command changed.");
        var memory=new InMemoryEmulatorLedgerStore();memory.Save(checkpoint);
        var preview=new EmulatorLedger(scenario,new SystemEmulatorClock(),memory).RecoverHistoricalOpeningPositions(plan.OperationId,plan.LedgerHash,plan.SourceEvidenceHash,plan.Openings);
        if(preview.CashAdjustment!=377.30m)throw new InvalidDataException("Emulator correction differs from the financial delta.");
        if(!args.Contains("--apply-development-trade-account-repair",StringComparer.OrdinalIgnoreCase)) {
            Console.WriteLine($"Prepared account repair {plan.OperationId}: four linked journals, cash +377.30 USD; restore trade 1101 and missing opening exposure. Plan: {path}");return;
        }
        var completed=await new PortfolioFinancialStore(transactions).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(101,plan.LedgerCommand.OperationId,plan.LedgerCommand.InputSha256);
        if(completed is null) {
            FinancialRequestValidation.Demand(plan.LedgerCommand,"LedgerPost",DateTime.UtcNow);
            var ids=app.Services.GetRequiredService<FinancialIdentityAllocator>();var prepared=new List<PreparedLedgerPosting>();
            foreach(var item in plan.LedgerCommand.Body.Items){FinancialRequestValidation.DemandPosting(plan.LedgerCommand,item,DateTime.UtcNow);prepared.Add(new(await ids.TransactionAsync(),await ids.JournalAsync(),item));}
            completed=await app.Services.GetRequiredService<IGeneralLedgerStore>().PostAsync(plan.LedgerCommand,prepared,
                (body,rule,prior,lines,remaining)=>LedgerPostingModel.Calculate(body,rule,prior,lines,remaining),info=>plan.LedgerCommand.Complete(info));
        }
        var writer=app.Services.GetRequiredService<IDbContextFactory>().TradeDb as IEnlistedTradeDbWriter??throw new InvalidOperationException("Enlisted projection writer required.");
        var stableQuotes=plan.RestoredPosition.EndOfDayClosingQuotes!.Select(HistoricalOptionAccountRecovery.IdentifyRecoveredQuote).ToArray();
        foreach(var quote in stableQuotes) {
            var record=await transactions.ExecuteOnceAsync((db,ct)=>db.ScalarAsync("SELECT original_record FROM market_data.position_eod_quote_original WHERE sha256=$1;",[quote.SourceArchiveSha256],ct));
            await app.Services.GetRequiredService<IPositionEndOfDayRecoveryStore>().SaveQuoteAsync(new(quote,(byte[])record!),CancellationToken.None);
        }
        var restoredFinal=HistoricalOptionAccountRecovery.RestoreExpiredPosition(plan.RestoredTrade,plan.RestoredPosition.ValueDate,stableQuotes);
        await transactions.ExecuteOnceAsync(async(db,ct)=> {
            await db.ExecuteAsync("CREATE TABLE IF NOT EXISTS trade.development_account_reconciliation(operation_id uuid PRIMARY KEY,input_hash text NOT NULL,created_at_utc timestamptz NOT NULL DEFAULT now());",[],ct);
            var prior=await db.ScalarAsync("SELECT input_hash FROM trade.development_account_reconciliation WHERE operation_id=$1;",[plan.OperationId],ct);
            if(prior is not null){if((string)prior!=planHash)throw new InvalidDataException("Committed recovery plan conflicts.");return true;}
            var current=await ReadAccountRepairSourceAsync<OptionTradeChangedEvent>(db,"Command.FuturesOptionTradeCommand.101.701.1601.1001",ct);
            var position=await ReadAccountRepairSourceAsync<IronCondorPositionChangedEvent>(db,"Command.FuturesIronCondorTradePositionCommand.101.701.1601.1001.%",ct);
            if(current.Version!=plan.TradeVersion || position.Version!=plan.PositionVersion)throw new InvalidDataException("Source owners changed after repair preparation.");
            var correctedPosition=HistoricalOptionAccountRecovery.CorrectPositionMultiplier(position.Fact.PositionSnapshot,plan.CorrectedTrade,plan.CorrectedPosition.HistoryAsOfUtc);
            await db.ReserveCommandAsync(plan.Amendment,ct);
            var amended=new OptionTradeChangedEvent{Id=plan.Amendment.CommandId,CommandId=plan.Amendment.CommandId,EntityId=plan.CorrectedTrade.Id,
                Subject=new(ActorType.Event,"FuturesOptionTradeEvent",OptionTradeChangedEvent.Verb,plan.CorrectedTrade.Id.Format()),EstablishedTradeDefinition=plan.CorrectedTrade,EventSource="DevelopmentAccountRepair"};
            await db.AppendAsync(new EnlistedEventAppend(plan.Amendment.StreamId,plan.Amendment.CommandId,amended,plan.TradeVersion),ct);
            await writer.ProjectTradeAsync(db,plan.CorrectedTrade,ct);
            var create=new CreateOptionTradeCommand{CommandId=RepairId(plan.OperationId,"restore-trade"),EntityId=plan.RestoredTrade.Id,Trade=plan.RestoredTrade,
                Subject=new(ActorType.Command,"FuturesOptionTradeCommand",CreateOptionTradeCommand.Verb,plan.RestoredTrade.Id.Format())};
            await db.ReserveCommandAsync(create,ct);
            var restored=new OptionTradeChangedEvent{Id=create.CommandId,CommandId=create.CommandId,EntityId=create.EntityId,
                Subject=new(ActorType.Event,"FuturesOptionTradeEvent",OptionTradeChangedEvent.Verb,create.EntityId.Format()),EstablishedTradeDefinition=plan.RestoredTrade,
                IsInitialEstablishment=false,EventSource="DevelopmentAccountRepair: retained execution; financial postings already committed"};
            await db.AppendAsync(new EnlistedEventAppend(create.StreamId,create.CommandId,restored,0),ct);await writer.ProjectTradeAsync(db,plan.RestoredTrade,ct);
            foreach(var item in new[]{(Position:correctedPosition,Version:plan.PositionVersion),(Position:plan.RestoredOpeningPosition,Version:0L),(Position:restoredFinal,Version:1L)}) {
                var command=new ReconcileHistoricalOptionPositionCommand{CommandId=RepairId(plan.OperationId,"position-"+item.Position.Id.Trade.TradeId+"-"+item.Version),EntityId=item.Position.Id,
                    Subject=new(ActorType.Command,"FuturesIronCondorTradePositionCommand",ReconcileHistoricalOptionPositionCommand.Verb,item.Position.Id.Format()),
                    ExpectedStreamVersion=item.Version,EvidenceHash=plan.SourceEvidenceHash};
                await db.ReserveCommandAsync(command,ct);
                var fact=new IronCondorPositionChangedEvent{Id=command.CommandId,CommandId=command.CommandId,EntityId=command.EntityId,
                    Subject=new(ActorType.Event,"FuturesIronCondorTradePositionEvent",IronCondorPositionChangedEvent.Verb,command.EntityId.Format()),
                    PositionSnapshot=item.Position,EventSource="DevelopmentAccountRepair: original fills retained"};
                await db.AppendAsync(new EnlistedEventAppend(command.StreamId,command.CommandId,fact,item.Version),ct);await writer.ProjectPositionAsync(db,item.Position,ct);
            }
            await db.ExecuteAsync("INSERT INTO trade.development_account_reconciliation(operation_id,input_hash) VALUES($1,$2);",[plan.OperationId,planHash],ct);return true;
        });
        var emulator=new EmulatorLedger(scenario,new SystemEmulatorClock(),store).RecoverHistoricalOpeningPositions(plan.OperationId,plan.LedgerHash,plan.SourceEvidenceHash,plan.Openings);
        var cash=await transactions.ExecuteOnceAsync(async(db,ct)=>Convert.ToDecimal(await db.ScalarAsync("SELECT sum(balance) FROM portfolio_financial.ledger_account_balance WHERE book_id=1 AND account_id=1;",[],ct)));
        if(store.Load()!.Cash!=cash || cash!=1004677.20m)throw new InvalidDataException("Post-repair emulator and financial cash do not agree.");
        await File.WriteAllTextAsync(Path.Combine(directory,"repair-receipt.json"),JsonConvert.SerializeObject(new{plan.OperationId,PlanHash=planHash,Financial=completed,Emulator=emulator,Cash=cash,
            RestoredProofIds=stableQuotes.Select(q=>q.EvidenceId).ToArray()},Formatting.Indented));
        Console.WriteLine($"Completed account repair {plan.OperationId}; financial/emulator cash {cash}; original journals and execution observations retained. Cancel stale order 2402 through its normal broker actor after restart.");
    }
}
