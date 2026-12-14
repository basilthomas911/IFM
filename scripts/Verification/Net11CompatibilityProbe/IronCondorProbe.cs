using System.Globalization;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Plan.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position.IronCondor.ForwardPrice;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan;

internal static class IronCondorProbe
{
    public static object Capture()
    {
        static string D(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
        static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);
        var legacy = new[] { TradeType.ShortIronCondor, TradeType.LongIronCondor }
            .SelectMany(strategy => Enumerable.Range(0, 12).Select(band =>
            {
                var warning = IronCondorLegacyValueInitializers.CalculateMdiWarningRatio(strategy, band * 10);
                return new { Strategy = strategy, Band = band, Warning = Bits(warning),
                    Limit = Bits(IronCondorLegacyValueInitializers.CalculateMdiLimitRatio(strategy, band * 10)),
                    Threshold = D(IronCondorLegacyValueInitializers.CalculateMdiPriceThreshold(warning, 17.41m)) };
            })).ToArray();
        var trailing = new[] { .2, .25, .3, .35, .4, .55, .83 }.Select(stop => new
        {
            Stop = Bits(stop), Next = Bits(IronCondorLegacyValueInitializers.CalculateNextTrailingStopRatio(stop)),
            Threshold = D(IronCondorLegacyValueInitializers.CalculateTrailingStopThreshold(stop, 100m)),
            Raise = new[] { 25m, 35m, 40m, 60m }.Select(profit => IronCondorLegacyRuleCompute.ShouldRaiseTrailingStop(profit, 100m, stop)),
            Reached = new[] { 15m, 20m, 25m, 50m }.Select(profit => IronCondorLegacyRuleCompute.TrailingStopReached(profit, 100m, stop))
        }).ToArray();
        var prices = Enumerable.Range(0, 8).Select(index =>
        {
            var day = new DateOnly(2026, 10, 23);
            var at = day.ToDateTime(new TimeOnly(15, 0), DateTimeKind.Utc);
            var legs = Enumerable.Range(0, 4).Select(i => new IronCondorForwardPriceLeg(
                new Guid(i + 1, 0, 0, new byte[8]), "OFFLINE-COMPAT-" + i, i >= 2, i % 2 == 0 ? -1 : 1,
                i % 2 == 0 ? 25 + index * .1 : 10, .4, i % 2 == 0 ? 25m : 10m, 50m, "USD")).ToArray();
            var position = new StrategyPositionSnapshot
            {
                Id = StrategyPositionId.Create(new TradeEntityId(1, 2, 3, 700001), TradeStrategyKind.IronCondor),
                StrategyKind = TradeStrategyKind.IronCondor, ValueDate = day, AsOfUtc = at, PositionSequence = 1, RouteGeneration = 1,
                Legs = legs.Select(l => new StrategyPositionLeg { TradeLegId = l.TradeLegId, ContractId = l.ContractId,
                    SignedQuantity = l.SignedQuantity, PutCall = (byte)(l.IsCall ? 1 : 2), CurrentPrice = l.MarkPrice }).ToArray()
            };
            var request = new CalculateIronCondorForwardPriceCommand
            {
                EntityId = new(position.Id, day), Position = position, RequestedAtUtc = at,
                IronCondorForwardPriceInputs = new() { TradeDate = day.AddDays(-30), MaturityDate = day.AddDays(10), OptionLegs = legs }
            };
            var price = IronCondorForwardPriceCalculation.Calculate(request);
            var risk = IronCondorForwardPriceCalculation.CalculateRisk(new() { IronCondorForwardPrice = price }, 10m, 500m);
            return new { Put = D(price.PutForwardPricePoints), Call = D(price.CallForwardPricePoints), Total = D(price.ForwardPrice),
                Pnl = D(risk.ForwardPnl!.Value), Loss = D(risk.ForwardLoss), Ratio = Bits(risk.ForwardLossRatio), risk.ExitRecommended,
                WireSha256 = Convert.ToHexString(SHA256.HashData(MessagePackSerializer.Serialize(price))) };
        }).ToArray();
        return new { Legacy = legacy, Trailing = trailing, Prices = prices,
            Xma = Bits(IronCondorLegacyValueInitializers.CalculateFiveDayXma(Enumerable.Range(0, 8).Select(i => 6000m + i / 3m).ToArray())) };
    }
}
