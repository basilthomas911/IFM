using MessagePack;
using MessagePack.Formatters;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Shared;

/// <summary>Preserves the pre-morning wire bytes and replay hashes when appended evidence is absent.</summary>
public sealed class DailyFuturesEntryStateFormatter : IMessagePackFormatter<DailyFuturesEntryState?>
{
    public void Serialize(ref MessagePackWriter writer, DailyFuturesEntryState? value, MessagePackSerializerOptions options)
    {
        if (value is null) { writer.WriteNil(); return; }
        writer.WriteArrayHeader(value.EsDaily is not null ? 14 : value.Morning is null ? 12 : 13);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.Policy, options);
        options.Resolver.GetFormatterWithVerify<Guid>().Serialize(ref writer, value.DcTriggerId, options);
        options.Resolver.GetFormatterWithVerify<string>().Serialize(ref writer, value.ContractId, options);
        options.Resolver.GetFormatterWithVerify<DateOnly>().Serialize(ref writer, value.ValueDate, options);
        options.Resolver.GetFormatterWithVerify<DateTime>().Serialize(ref writer, value.DcAtUtc, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.DcPrice, options);
        options.Resolver.GetFormatterWithVerify<decimal>().Serialize(ref writer, value.Threshold, options);
        options.Resolver.GetFormatterWithVerify<DailyItiAtrThreshold?>().Serialize(ref writer, value.Atr, options);
        options.Resolver.GetFormatterWithVerify<bool>().Serialize(ref writer, value.Consumed, options);
        options.Resolver.GetFormatterWithVerify<int>().Serialize(ref writer, value.LifecycleVersion, options);
        options.Resolver.GetFormatterWithVerify<Guid?>().Serialize(ref writer, value.OpeningWorkflowId, options);
        options.Resolver.GetFormatterWithVerify<Guid?>().Serialize(ref writer, value.OpeningDcTriggerId, options);
        if (value.Morning is not null || value.EsDaily is not null)
            options.Resolver.GetFormatterWithVerify<EsMorningEntryEvidence?>().Serialize(ref writer, value.Morning, options);
        if (value.EsDaily is not null)
            options.Resolver.GetFormatterWithVerify<EsDailyEntryEvidence?>().Serialize(ref writer, value.EsDaily, options);
    }

    public DailyFuturesEntryState? Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        if (reader.TryReadNil()) return null;
        options.Security.DepthStep(ref reader);
        try
        {
            var count = reader.ReadArrayHeader(); var value = new DailyFuturesEntryState();
            for (var i = 0; i < count; i++) value = i switch
            {
                0 => value with { Policy = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                1 => value with { DcTriggerId = options.Resolver.GetFormatterWithVerify<Guid>().Deserialize(ref reader, options) },
                2 => value with { ContractId = options.Resolver.GetFormatterWithVerify<string>().Deserialize(ref reader, options) },
                3 => value with { ValueDate = options.Resolver.GetFormatterWithVerify<DateOnly>().Deserialize(ref reader, options) },
                4 => value with { DcAtUtc = options.Resolver.GetFormatterWithVerify<DateTime>().Deserialize(ref reader, options) },
                5 => value with { DcPrice = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                6 => value with { Threshold = options.Resolver.GetFormatterWithVerify<decimal>().Deserialize(ref reader, options) },
                7 => value with { Atr = options.Resolver.GetFormatterWithVerify<DailyItiAtrThreshold?>().Deserialize(ref reader, options) },
                8 => value with { Consumed = options.Resolver.GetFormatterWithVerify<bool>().Deserialize(ref reader, options) },
                9 => value with { LifecycleVersion = options.Resolver.GetFormatterWithVerify<int>().Deserialize(ref reader, options) },
                10 => value with { OpeningWorkflowId = options.Resolver.GetFormatterWithVerify<Guid?>().Deserialize(ref reader, options) },
                11 => value with { OpeningDcTriggerId = options.Resolver.GetFormatterWithVerify<Guid?>().Deserialize(ref reader, options) },
                12 => value with { Morning = options.Resolver.GetFormatterWithVerify<EsMorningEntryEvidence?>().Deserialize(ref reader, options) },
                13 => value with { EsDaily = options.Resolver.GetFormatterWithVerify<EsDailyEntryEvidence?>().Deserialize(ref reader, options) },
                _ => Skip(ref reader, value)
            };
            return value;
        }
        finally { reader.Depth--; }
    }
    static DailyFuturesEntryState Skip(ref MessagePackReader reader, DailyFuturesEntryState value) { reader.Skip(); return value; }
}
