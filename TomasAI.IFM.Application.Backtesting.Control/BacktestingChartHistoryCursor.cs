using System.Globalization;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Strict observer-only cursor; malformed client JSON cannot become
/// an internal error or silently default a missing paging fence.</summary>
public sealed record BacktestingChartHistoryCursor(Guid RunId, long Generation, Guid Epoch, DateOnly Date, long Offset)
{
    public static BacktestingChartHistoryCursor Decode(string encoded)
    {
        if (encoded.Length > 1024) throw new ArgumentException("Chart cursor is too large.");
        try
        {
            using var json = JsonDocument.Parse(Convert.FromBase64String(encoded));
            var row = json.RootElement;
            if (row.ValueKind != JsonValueKind.Object
                || !row.TryGetProperty("runId", out var runValue) || runValue.ValueKind != JsonValueKind.String || !runValue.TryGetGuid(out var run) || run == Guid.Empty
                || !row.TryGetProperty("generation", out var generationValue) || !generationValue.TryGetInt64(out var generation) || generation <= 0
                || !row.TryGetProperty("epoch", out var epochValue) || epochValue.ValueKind != JsonValueKind.String || !epochValue.TryGetGuid(out var epoch) || epoch == Guid.Empty
                || !row.TryGetProperty("date", out var dateValue) || dateValue.ValueKind != JsonValueKind.String
                || !DateOnly.TryParseExact(dateValue.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !row.TryGetProperty("offset", out var offsetValue) || !offsetValue.TryGetInt64(out var offset) || offset < 0)
                throw new ArgumentException("Chart cursor fields are invalid.");
            return new(run, generation, epoch, date, offset);
        }
        catch (Exception error) when (error is FormatException or JsonException or InvalidOperationException)
        { throw new ArgumentException("Invalid chart cursor.", error); }
    }
}
