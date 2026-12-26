using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Match the native shell's exact decimal contract, including nested Outlook inputs.</summary>
public static class BacktestingMarketOutlookWire
{
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new DecimalTextConverter() } };
    public static JsonElement Serialize(MarketOutlookReadModel value) => JsonSerializer.SerializeToElement(value,Options);
    public static JsonElement SerializeBollingerHistory(TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal.FuturesBbSignalReadModel[] values)
        => JsonSerializer.SerializeToElement(values,Options);
    sealed class DecimalTextConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer,decimal value,JsonSerializerOptions options) => writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
    }
}
