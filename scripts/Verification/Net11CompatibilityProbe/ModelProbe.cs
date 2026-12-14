using System.Globalization;
using System.Reflection;
using TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery;
using TomasAI.IFM.Domain.MarketData.Analytics.OptionVolatility;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Query.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

internal static class ModelProbe
{
    public static object Capture(decimal[] values)
    {
        var day = new DateOnly(2026, 10, 23);
        FinancialTransactionRow Row(int ordinal, LedgerTransactionKind kind, decimal amount)
            => new(ordinal, Guid.Empty, ordinal, ordinal,
                new() { TransactionKind = kind, Amount = amount, AccountingDate = day }, null);
        var financial = FundPerformanceMetricsCalculator.Calculate([
            Row(1, LedgerTransactionKind.OpeningBalance, 50000m), Row(2, LedgerTransactionKind.RealizedPnl, 378.13m),
            Row(3, LedgerTransactionKind.RealizedPnl, -243.12m), Row(4, LedgerTransactionKind.Commission, 5.2m),
            Row(5, LedgerTransactionKind.RealizedPnl, 411.75m)], new(day, day));
        var sqrt = typeof(VolatilitySeriesConstructor).GetMethod("CheckedSqrt", BindingFlags.Static | BindingFlags.NonPublic)!;
        var volatility = values.Select(x => ((decimal)sqrt.Invoke(null, [x])!).ToString("G29", CultureInfo.InvariantCulture)).ToArray();
        var at = new DateTimeOffset(2026, 10, 23, 15, 0, 0, TimeSpan.Zero);
        RegimeDiscoverySignalCacheAdapter.Publish(new FuturesAtrSignalReadModel
        {
            ContractId = "MIGRATION-PROBE-ES", TimePeriod = TimeFrameType.FiveMinutes, PeriodLength = 14,
            ValueDate = day, Timestamp = new(15, 0), AtrValue = 17.41, AtrBaseline = 14.1, AtrRatio = 1.23, IsWarm = true,
            Metadata = new() { ContractId = "MIGRATION-PROBE-ES", MarketDataAsOfUtc = at, CalculatedAtUtc = at,
                ValueDate = day, IsValid = true, SignalKey = new(MarketSeriesIdentity.ForContract("MIGRATION-PROBE-ES"),
                    MarketAnalyticsSignalKind.Atr, TimeFrameType.FiveMinutes, "atr") }
        }, new FixedClock(at));
        var observations = (IEnumerable<KeyValuePair<MarketAnalyticsSignalKey, RegimeDiscoverySignalObservation>>)
            typeof(RegimeDiscoveryMarketSignalSnapshotProvider).GetField("Observations", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var cached = observations.Select(x => x.Value).OrderBy(x => x.Metric).Select(x => new
            { x.Metric, Value = x.Value.ToString("G29", CultureInfo.InvariantCulture), Bits = decimal.GetBits(x.Value) }).ToArray();
        var forwardDelta = Enumerable.Range(-2000, 4001).Select(i => i / 2000d)
            .SelectMany(value => new[] { Math.BitDecrement(value), value, Math.BitIncrement(value) })
            .Select(value =>
            {
                var model = new TomasAI.IFM.Domain.Trade.Shared.ViewModels.IronCondorForwardDeltaDataModel(value);
                return new { Input = BitConverter.DoubleToInt64Bits(value), Min = BitConverter.DoubleToInt64Bits(model.Min),
                    Value = BitConverter.DoubleToInt64Bits(model.Value), Max = BitConverter.DoubleToInt64Bits(model.Max) };
            }).ToArray();
        return new { Financial = financial, Volatility = volatility, CachedAtr = cached, ForwardDelta = forwardDelta };
    }

    sealed class FixedClock(DateTimeOffset at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at;
    }
}
