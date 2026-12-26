using File = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileEffects;
using Directory = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreDirectoryEffects;
using FileStream = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileStream;
using FileInfo = TomasAI.IFM.Application.Api.Server.Core.AccessEffects.CoreFileInfo;
using Newtonsoft.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;

public static partial class ApiServerModes
{
    sealed record OpeningCashJournal(long JournalId, string JournalHash, LedgerPostingRequest Posting, decimal CashMovement);
    sealed record OpeningCashPlan(Guid OperationId, string OriginalLedgerHash, string FinancialEvidenceHash,
        EmulatorHistoricalCashEvidence[] Evidence, decimal FinancialCash);

    static async Task ReconcileEmulatorOpeningCashAsync(WebApplication app, string[] args)
    {
        if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Opening cash reconciliation requires Development.");
        var directory = Path.GetFullPath(args.Single(x => x.StartsWith("--reconcile-emulator-opening-cash=", StringComparison.OrdinalIgnoreCase)).Split('=',2)[1]);
        Directory.CreateDirectory(directory);
        var container = app.Services.GetRequiredService<SimpleInjector.Container>();
        var scenario = container.GetInstance<EmulatorScenario>();
        var store = container.GetInstance<IEmulatorLedgerStore>();
        if (scenario.AccountAlias != "IFM-EMULATOR-PAPER" || scenario.IsolationScope != "development-trading" || !scenario.RequirePublishedMarketQuotes)
            throw new InvalidOperationException("Only the identified development emulator with published market quotes is supported.");
        var checkpoint = store.Load() ?? throw new InvalidDataException("Original emulator checkpoint missing.");
        var transactions = app.Services.GetRequiredService<IPostgresEventTransaction>();
        var financial = await transactions.ExecuteOnceAsync(async (db, token) =>
        {
            var environment = await db.ScalarAsync("SELECT environment FROM portfolio_financial.ledger_book WHERE book_id=1 AND portfolio_id=101;", [], token);
            if (environment is not string text || text != "Emulator") throw new InvalidDataException("Expected emulator financial book.");
            var journals = await db.QueryAsync("""
                SELECT j.journal_id,j.journal_hash,t.payload::text,sum(e.debit-e.credit)
                FROM portfolio_financial.ledger_transaction t JOIN portfolio_financial.ledger_journal j USING(transaction_id)
                JOIN portfolio_financial.ledger_entry e USING(journal_id)
                WHERE t.book_id=1 AND t.portfolio_id=101 AND t.fund_id=701 AND e.account_id=1 AND
                  ((t.kind IN(6,7) AND t.source_system='IBKR-Emulator' AND t.payload#>>'{Source,OrderId}' IN('1601','1701'))
                   OR (t.source_system='IFM-MultiplierReconciliation' AND t.payload#>>'{Source,TradeId}'='1501'))
                GROUP BY j.journal_id,t.payload ORDER BY j.journal_id;
                """, [], row => new OpeningCashJournal(row.GetInt64(0),row.GetString(1),
                    JsonConvert.DeserializeObject<LedgerPostingRequest>(row.GetString(2))!,row.GetDecimal(3)),token);
            var cash = Convert.ToDecimal(await db.ScalarAsync("SELECT sum(balance) FROM portfolio_financial.ledger_account_balance WHERE book_id=1 AND account_id=1 AND currency='USD';",[],token));
            return (Journals:journals,Cash:cash);
        });
        long[] journalIds = [101,102,103,104,105,106,107,108,201,202,203,204,205,206,207,208,1805,1806,1807,1808];
        if (!financial.Journals.Select(x => x.JournalId).SequenceEqual(journalIds)) throw new InvalidDataException("The exact twenty authorized original journals are required.");
        var evidence = financial.Journals.Select(journal =>
        {
            var source = journal.Posting.Source;
            if (journal.CashMovement != -journal.Posting.Amount || journal.Posting.Currency != "USD")
                throw new InvalidDataException("Original cash lines must match posted amounts.");
            var carry = source.OrderId is 1601 or 1701;
            var id = carry ? source.SourceEntityId : checkpoint.Observations.Single(x =>
                x.Kind == TomasAI.IFM.Framework.TradeBroker.Contracts.FrameworkObservationKind.Execution &&
                source.FillId!.EndsWith(":" + x.ExternalExecutionId,StringComparison.Ordinal)).BrokerOrderId;
            return new EmulatorHistoricalCashEvidence(journal.JournalId,journal.JournalHash,id,source.FillId!,journal.CashMovement,
                source.OccurredAtUtc,carry ? EmulatorHistoricalCashReason.OpeningCarryForward : EmulatorHistoricalCashReason.OpeningMultiplierCorrection,
                carry ? 0 : 50);
        }).ToArray();
        if (evidence.Where(x => x.Reason == EmulatorHistoricalCashReason.OpeningCarryForward).Sum(x => x.CashMovement) != 655m ||
            evidence.Where(x => x.Reason == EmulatorHistoricalCashReason.OpeningMultiplierCorrection).Sum(x => x.CashMovement) != 561.05m)
            throw new InvalidDataException("The verified corrections must total 655 + 561.05 USD.");
        var evidenceHash = FinancialCanonicalHash.Compute(financial.Journals.ToArray());
        var planPath = Path.Combine(directory,"reconciliation-plan.json");
        OpeningCashPlan plan;
        if (File.Exists(planPath)) plan = JsonConvert.DeserializeObject<OpeningCashPlan>(await File.ReadAllTextAsync(planPath)) ?? throw new InvalidDataException("Invalid saved plan.");
        else
        {
            var before = Path.Combine(directory,"emulator-ledger.before.json");
            if (File.Exists(before)) throw new InvalidDataException("Existing backup without its plan requires investigation.");
            if (store is not FileEmulatorLedgerStore files) throw new InvalidDataException("An exclusive file-backed emulator is required.");
            var file = files.CaptureEvidence(checkpoint);
            File.Copy(file.EffectivePath,before,false);
            await File.WriteAllTextAsync(Path.Combine(directory,"original-financial-journals.json"),JsonConvert.SerializeObject(financial.Journals,Formatting.Indented));
            plan = new(Guid.NewGuid(),EmulatorCheckpointScope.Hash(checkpoint),evidenceHash,evidence,financial.Cash);
            await File.WriteAllTextAsync(planPath,JsonConvert.SerializeObject(plan,Formatting.Indented));
        }
        if (plan.FinancialEvidenceHash != evidenceHash || FinancialCanonicalHash.Compute(plan.Evidence) != FinancialCanonicalHash.Compute(evidence) ||
            plan.FinancialCash != financial.Cash)
            throw new InvalidDataException("Financial evidence or authorized plan changed.");
        var prior = checkpoint.HistoricalCashReconciliations?.SingleOrDefault(x => x.OperationId == plan.OperationId);
        if (prior is null && (EmulatorCheckpointScope.Hash(checkpoint) != plan.OriginalLedgerHash ||
            checkpoint.Cash + evidence.Sum(x => x.CashMovement) != financial.Cash))
            throw new InvalidDataException("The frozen checkpoint and complete financial cash difference must match.");
        if (!args.Contains("--apply-emulator-opening-cash",StringComparer.OrdinalIgnoreCase))
        {
            var memory = new InMemoryEmulatorLedgerStore(); memory.Save(checkpoint);
            var preview = new EmulatorLedger(scenario,new SystemEmulatorClock(),memory).ReconcileHistoricalCash(plan.OperationId,plan.OriginalLedgerHash,plan.Evidence);
            Console.WriteLine($"Prepared linked historical emulator cash correction {preview.CashAdjustment} USD; cash {preview.CashBefore} -> {preview.CashAfter}; no new fills or financial postings. Plan: {planPath}");
            return;
        }
        var ledger = new EmulatorLedger(scenario,new SystemEmulatorClock(),store);
        var receipt = ledger.ReconcileHistoricalCash(plan.OperationId,plan.OriginalLedgerHash,plan.Evidence);
        var after = store.Load()!;
        if (receipt.CashAdjustment != 1216.05m || after.Cash != financial.Cash ||
            FinancialCanonicalHash.Compute(checkpoint.Orders) != FinancialCanonicalHash.Compute(after.Orders) ||
            FinancialCanonicalHash.Compute(checkpoint.Observations) != FinancialCanonicalHash.Compute(after.Observations) ||
            FinancialCanonicalHash.Compute(checkpoint.Positions) != FinancialCanonicalHash.Compute(after.Positions) ||
            !checkpoint.Journal.SequenceEqual(after.Journal.Take(checkpoint.Journal.Length)))
            throw new InvalidDataException("Post-correction cash or original history failed verification.");
        await File.WriteAllTextAsync(Path.Combine(directory,"reconciliation-receipt.json"),JsonConvert.SerializeObject(receipt,Formatting.Indented));
        Console.WriteLine($"Committed emulator cash correction {receipt.OperationId}: +1216.05 USD; emulator and financial cash both {after.Cash} USD; original history and financial P&L preserved.");
    }
}
