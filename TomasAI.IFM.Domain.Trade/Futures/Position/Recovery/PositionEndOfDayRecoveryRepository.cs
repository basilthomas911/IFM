using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Application.Storage;
using System.Security.Cryptography;
using TomasAI.IFM.Application.MarketData.Recovery;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Recovery;
/// <summary>Owns EOD source selection, instrument qualification and retry policy; database ports persist supplied facts.</summary>
public sealed class PositionEndOfDayRecoveryRepository(ITradeDbContext database) : IPositionEndOfDayRecoveryStore, IOpenPositionEndOfDayStore
{
    public Task ScheduleAsync(StrategyPositionId id, DateOnly date, DateTime boundaryUtc, CancellationToken token) => database.ScheduleEodRecoveryAsync(id, date, boundaryUtc, token);
    public Task<int> CountOutstandingAsync(DateTimeOffset now, CancellationToken token) => database.CountEodRecoveryAsync(now, token);
    public Task<PositionEndOfDayJob?> ClaimAsync(DateTimeOffset now, TimeSpan leaseDuration, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(leaseDuration, TimeSpan.Zero);
        return database.ClaimEodRecoveryAsync(now, now + leaseDuration, Guid.NewGuid(), token);
    }

    public Task FinishAsync(PositionEndOfDayJob job, DateTimeOffset now, string? error, CancellationToken token)
    {
        var delay = TimeSpan.FromSeconds(Math.Min(900, 5 * Math.Pow(2, Math.Min(job.Attempts, 8))));
        return database.FinishEodRecoveryAsync(job, now, now + delay, error is null ? "Complete" : "Pending", error is null ? string.Empty : error[..Math.Min(error.Length, 1500)], token);
    }

    public Task<StrategyPositionSnapshot?> ReadPreviousSealAsync(StrategyPositionId id, DateOnly date, CancellationToken token) => database.ReadEodPreviousSealAsync(id, FuturesTradingValueDate.GetSessionEndUtc(date.AddDays(-1)).UtcDateTime, token);
    public Task SaveQuoteAsync(AcquiredPositionClosingQuote acquired, CancellationToken token)
    {
        var quote = acquired.Quote;
        var expected = Convert.ToHexString(SHA256.HashData(MessagePackBinarySerializer.Shared.Serialize(quote with { EvidenceId = string.Empty })));
        if (acquired.OriginalRecord.Length is 0 or > ClosingBookArchive.MaximumBytes || expected != quote.EvidenceId || Convert.ToHexString(SHA256.HashData(acquired.OriginalRecord)) != quote.SourceArchiveSha256)
            throw new InvalidDataException("EOD.RECOVERY.INVALID_ORIGINAL_RECORD");
        try
        {
            if (acquired.Quote.Book is not null)
                ClosingBookArchive.Verify(acquired.Quote, acquired.OriginalRecord, true);
            if (acquired.Quote.ExpiryFixing is not null)
                VerifiedExpiryFixing.Verify(acquired.Quote, acquired.OriginalRecord);
        }
        catch (Exception error)when (error is FormatException or OverflowException or System.Text.Json.JsonException)
        {
            throw new InvalidDataException("EOD.RECOVERY.INVALID_ORIGINAL_RECORD", error);
        }

        return database.SaveEodQuoteAsync(acquired, token);
    }

    public async Task<PositionEndOfDaySource?> ReadSourceAsync(StrategyPositionId id, DateOnly date, CancellationToken token)
    {
        var boundary = FuturesTradingValueDate.GetSessionEndUtc(date).UtcDateTime;
        var snapshots = await database.ReadEodPositionHistoryAsync(id, boundary.AddDays(-2), boundary, token).ConfigureAwait(false);
        var mark = snapshots.FirstOrDefault(s => s.ValueDate == date && s.Phase is StrategyPositionPhase.EndOfDay or StrategyPositionPhase.MarkToMarket);
        mark ??= await database.GetStrategyPositionAsync(id, token).ConfigureAwait(false);
        if (mark is null || mark.ValueDate != date)
            return null;
        var actor = mark.StrategyKind switch
        {
            TradeStrategyKind.IronCondor => "FuturesIronCondorTradePositionCommand",
            TradeStrategyKind.VerticalSpread => "FuturesVerticalSpreadTradePositionCommand",
            TradeStrategyKind.FuturesOutright => "FuturesTradePositionCommand",
            _ => throw new InvalidOperationException("Unsupported position strategy")};
        var rows = await database.ReadEodSourceEventsAsync($"Command.{actor}.{id.Format()}", mark.PositionSequence, mark.PositionSequence + 64, token).ConfigureAwait(false);
        foreach (var row in rows)
            if (row.ToDomainEvent()is PositionChangedEvent fact && fact.EntityId == id && fact.PositionSnapshot.PositionSequence == mark.PositionSequence && fact.PositionSnapshot.ValueDate == date)
                return new(row.EventVersion, fact.PositionSnapshot);
        return null;
    }

    public async Task<PositionClosingInstrument?> ResolveInstrumentAsync(string contractId, DateOnly date, CancellationToken token)
    {
        var rows = await database.ReadEodReferenceVersionsAsync(contractId, token).ConfigureAwait(false);
        var boundary = FuturesTradingValueDate.GetSessionEndUtc(date);
        var candidates = rows.Select(r => r.Option is { } option ? (id: option.ContractId, instrument: option.InstrumentId, dataset: option.Dataset, asOf: option.DefinitionTimestampUtc, isOption: true, raw: option.RawSymbol, publisher: option.PublisherId) : (id: r.Future?.ContractId, instrument: r.Future?.InstrumentId, dataset: r.Future?.Dataset, asOf: r.Future?.DefinitionTimestampUtc, isOption: false, raw: r.Future?.RawSymbol, publisher: r.Future?.PublisherId)).Where(r => r.id == contractId && r.instrument is> 0 && !string.IsNullOrWhiteSpace(r.dataset) && r.asOf is not null && r.asOf <= boundary).OrderByDescending(r => r.asOf).ToArray();
        if (candidates.Length == 0)
            return null;
        var latest = candidates[0];
        if (candidates.Where(c => c.asOf == latest.asOf).Any(c => c.instrument != latest.instrument || c.dataset != latest.dataset))
            throw new InvalidDataException("EOD.RECOVERY.AMBIGUOUS_INSTRUMENT");
        var selected = rows.First(r => (r.Option?.InstrumentId ?? r.Future?.InstrumentId) == latest.instrument && (r.Option?.DefinitionTimestampUtc ?? r.Future?.DefinitionTimestampUtc) == latest.asOf);
        return new(contractId, latest.instrument!.Value, latest.dataset!, latest.isOption, string.IsNullOrWhiteSpace(latest.raw) ? null : latest.raw, latest.publisher ?? 0)
        {
            ExpiryConvention = selected.Convention,
            ReferencePayloadSha256 = Convert.ToHexString(SHA256.HashData(MessagePackBinarySerializer.Shared.Serialize(selected))),
            UnderlyingInstrumentId = selected.Option?.UnderlyingInstrumentId ?? 0,
            UnderlyingPublisherId = selected.Option?.UnderlyingPublisherId ?? 0
        };
    }

    public async Task<StoredPositionClosingQuote?> ReadQuoteAsync(string contractId, uint instrumentId, DateOnly date, CancellationToken token)
    {
        var rows = await database.ReadEodQuoteEvidenceAsync(contractId, date, token).ConfigureAwait(false);
        return rows.Where(q => q.InstrumentId == instrumentId).OrderByDescending(q => q.ExpiryFixing is not null).ThenByDescending(q => q.Book?.VerifiedThroughUtc ?? q.ObservedAtUtc).FirstOrDefault();
    }

    public Task<StrategyPositionSnapshot[]> ReadOpenAsync(StrategyPositionId? after, int pageSize, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 256);
        if (after is { IsValid: false })
            throw new ArgumentException("Invalid open-position cursor.", nameof(after));
        return database.GetOpenPositionsForEndOfDayAsync(after, pageSize, token);
    }

    public Task<StrategyPositionSnapshot?> LoadPositionAsync(StrategyPositionId id, CancellationToken token) => database.GetStrategyPositionAsync(id, token);
    public Task<EstablishedTradeDefinition?> LoadTradeAsync(TradeEntityId id, CancellationToken token) => database.GetEstablishedTradeAsync(id, token);
    public async Task<StrategyPositionSnapshot?> ReadSealAsync(StrategyPositionId id, DateOnly valueDate, DateTime fromUtc, DateTime toUtc, CancellationToken token)
    {
        byte[]? cursor = null;
        do
        {
            var page = await database.GetStrategyPositionHistoryAsync(id.PositionId, fromUtc, toUtc, 64, cursor, token).ConfigureAwait(false);
            var matches = page.Items.Where(row => row.ValueDate == valueDate && row.Phase == StrategyPositionPhase.EndOfDay).ToArray();
            if (matches.Length > 1)
                throw new InvalidDataException("Multiple EOD position rows for one session.");
            if (matches.Length == 1)
                return matches[0];
            cursor = page.PagingState;
        }
        while (cursor is not null);
        return null;
    }
}
