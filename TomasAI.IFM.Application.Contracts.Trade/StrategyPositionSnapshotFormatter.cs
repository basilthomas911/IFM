using MessagePack;
using MessagePack.Formatters;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Shared;

/// <summary>Preserves the pre-morning wire bytes and replay hashes when appended evidence is absent.</summary>
public sealed class StrategyPositionSnapshotFormatter : IMessagePackFormatter<StrategyPositionSnapshot?>
{
    public void Serialize(ref MessagePackWriter writer, StrategyPositionSnapshot? value, MessagePackSerializerOptions options)
    {
        if (value is null) { writer.WriteNil(); return; }
        writer.WriteArrayHeader(value.EsDailyMonitoring is not null ? 30 : value.MorningMonitoring is null ? 28 : 29);
        options.Resolver.GetFormatterWithVerify<ushort>().Serialize(ref writer, value.SchemaVersion, options);
        options.Resolver.GetFormatterWithVerify<StrategyPositionId>().Serialize(ref writer, value.Id, options);
        options.Resolver.GetFormatterWithVerify<TradeStrategyKind>().Serialize(ref writer, value.StrategyKind, options);
        options.Resolver.GetFormatterWithVerify<StrategyPositionPhase>().Serialize(ref writer, value.Phase, options);
        options.Resolver.GetFormatterWithVerify<long>().Serialize(ref writer, value.PositionSequence, options);
        options.Resolver.GetFormatterWithVerify<long>().Serialize(ref writer, value.RouteGeneration, options);
        options.Resolver.GetFormatterWithVerify<StrategyPositionLeg[]>().Serialize(ref writer, value.Legs, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.MarketValue, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.UnrealizedPnl, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.RealizedPnl, options);
        options.Resolver.GetFormatterWithVerify<DateTime>().Serialize(ref writer, value.AsOfUtc, options);
        options.Resolver.GetFormatterWithVerify<bool>().Serialize(ref writer, value.IsOpen, options);
        options.Resolver.GetFormatterWithVerify<ExecutionFillEvidence[]>().Serialize(ref writer, value.ClosingFills, options);
        options.Resolver.GetFormatterWithVerify<DateOnly>().Serialize(ref writer, value.ValueDate, options);
        options.Resolver.GetFormatterWithVerify<DateOnly>().Serialize(ref writer, value.LatestSealedValueDate, options);
        options.Resolver.GetFormatterWithVerify<DateTime>().Serialize(ref writer, value.LastMarketObservationUtc, options);
        options.Resolver.GetFormatterWithVerify<DateTime?>().Serialize(ref writer, value.CloseBoundaryUtc, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.DailyOpeningPnl, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.DailyPnlPoints, options);
        options.Resolver.GetFormatterWithVerify<DateTime>().Serialize(ref writer, value.HistoryAsOfUtc, options);
        options.Resolver.GetFormatterWithVerify<long>().Serialize(ref writer, value.HistoryPositionSequence, options);
        options.Resolver.GetFormatterWithVerify<StrategyPositionHistoryValuation?>().Serialize(ref writer, value.HistoryValuation, options);
        options.Resolver.GetFormatterWithVerify<decimal?>().Serialize(ref writer, value.DailyPnl, options);
        options.Resolver.GetFormatterWithVerify<decimal?>().Serialize(ref writer, value.ContractCashMultiplier, options);
        options.Resolver.GetFormatterWithVerify<decimal?>().Serialize(ref writer, value.OpeningCommission, options);
        options.Resolver.GetFormatterWithVerify<DateOnly?>().Serialize(ref writer, value.OpeningValueDate, options);
        options.Resolver.GetFormatterWithVerify<DailyFuturesEntryState?>().Serialize(ref writer, value.DailyFuturesEntry, options);
        options.Resolver.GetFormatterWithVerify<StoredPositionClosingQuote[]?>().Serialize(ref writer, value.EndOfDayClosingQuotes, options);
        if (value.MorningMonitoring is not null || value.EsDailyMonitoring is not null)
            options.Resolver.GetFormatterWithVerify<EsMorningPositionMonitoring?>().Serialize(ref writer, value.MorningMonitoring, options);
        if (value.EsDailyMonitoring is not null)
            options.Resolver.GetFormatterWithVerify<EsDailyPositionMonitoring?>().Serialize(ref writer, value.EsDailyMonitoring, options);
    }

    public StrategyPositionSnapshot? Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        if (reader.TryReadNil()) return null;
        options.Security.DepthStep(ref reader);
        try
        {
            var count = reader.ReadArrayHeader(); var value = new StrategyPositionSnapshot();
            for (var i = 0; i < count; i++) value = i switch
            {
                0 => value with { SchemaVersion = options.Resolver.GetFormatterWithVerify<ushort>().Deserialize(ref reader, options) },
                1 => value with { Id = options.Resolver.GetFormatterWithVerify<StrategyPositionId>().Deserialize(ref reader, options) },
                2 => value with { StrategyKind = options.Resolver.GetFormatterWithVerify<TradeStrategyKind>().Deserialize(ref reader, options) },
                3 => value with { Phase = options.Resolver.GetFormatterWithVerify<StrategyPositionPhase>().Deserialize(ref reader, options) },
                4 => value with { PositionSequence = options.Resolver.GetFormatterWithVerify<long>().Deserialize(ref reader, options) },
                5 => value with { RouteGeneration = options.Resolver.GetFormatterWithVerify<long>().Deserialize(ref reader, options) },
                6 => value with { Legs = options.Resolver.GetFormatterWithVerify<StrategyPositionLeg[]>().Deserialize(ref reader, options) },
                7 => value with { MarketValue = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                8 => value with { UnrealizedPnl = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                9 => value with { RealizedPnl = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                10 => value with { AsOfUtc = options.Resolver.GetFormatterWithVerify<DateTime>().Deserialize(ref reader, options) },
                11 => value with { IsOpen = options.Resolver.GetFormatterWithVerify<bool>().Deserialize(ref reader, options) },
                12 => value with { ClosingFills = options.Resolver.GetFormatterWithVerify<ExecutionFillEvidence[]>().Deserialize(ref reader, options) },
                13 => value with { ValueDate = options.Resolver.GetFormatterWithVerify<DateOnly>().Deserialize(ref reader, options) },
                14 => value with { LatestSealedValueDate = options.Resolver.GetFormatterWithVerify<DateOnly>().Deserialize(ref reader, options) },
                15 => value with { LastMarketObservationUtc = options.Resolver.GetFormatterWithVerify<DateTime>().Deserialize(ref reader, options) },
                16 => value with { CloseBoundaryUtc = options.Resolver.GetFormatterWithVerify<DateTime?>().Deserialize(ref reader, options) },
                17 => value with { DailyOpeningPnl = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                18 => value with { DailyPnlPoints = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                19 => value with { HistoryAsOfUtc = options.Resolver.GetFormatterWithVerify<DateTime>().Deserialize(ref reader, options) },
                20 => value with { HistoryPositionSequence = options.Resolver.GetFormatterWithVerify<long>().Deserialize(ref reader, options) },
                21 => value with { HistoryValuation = options.Resolver.GetFormatterWithVerify<StrategyPositionHistoryValuation?>().Deserialize(ref reader, options) },
                22 => value with { DailyPnl = options.Resolver.GetFormatterWithVerify<decimal?>().Deserialize(ref reader, options) },
                23 => value with { ContractCashMultiplier = options.Resolver.GetFormatterWithVerify<decimal?>().Deserialize(ref reader, options) },
                24 => value with { OpeningCommission = options.Resolver.GetFormatterWithVerify<decimal?>().Deserialize(ref reader, options) },
                25 => value with { OpeningValueDate = options.Resolver.GetFormatterWithVerify<DateOnly?>().Deserialize(ref reader, options) },
                26 => value with { DailyFuturesEntry = options.Resolver.GetFormatterWithVerify<DailyFuturesEntryState?>().Deserialize(ref reader, options) },
                27 => value with { EndOfDayClosingQuotes = options.Resolver.GetFormatterWithVerify<StoredPositionClosingQuote[]?>().Deserialize(ref reader, options) },
                28 => value with { MorningMonitoring = options.Resolver.GetFormatterWithVerify<EsMorningPositionMonitoring?>().Deserialize(ref reader, options) },
                29 => value with { EsDailyMonitoring = options.Resolver.GetFormatterWithVerify<EsDailyPositionMonitoring?>().Deserialize(ref reader, options) },
                _ => Skip(ref reader, value)
            };
            return value;
        }
        finally { reader.Depth--; }
    }
    static StrategyPositionSnapshot Skip(ref MessagePackReader reader, StrategyPositionSnapshot value) { reader.Skip(); return value; }
}
