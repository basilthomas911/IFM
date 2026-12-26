using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

public sealed class CanonicalBoundaryTests
{
    [Fact]
    public void OriginalDoubleBoundariesRetainExactBitsAndOrdering()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/boundary-vectors.json")));
        var limits = new EsDailyCanonicalLimits(4, 100, 4);
        foreach (var vector in document.RootElement.GetProperty("vectors").EnumerateArray())
        {
            var original = JsonSerializer.Deserialize<EsDailyCanonicalValue>(vector.GetProperty("node"))!;
            var encoded = EsDailyCanonical.Encode(original, limits);
            Assert.Equal(vector.GetProperty("expectedHex").GetString(), Convert.ToHexStringLower(encoded));
            Assert.Equal(vector.GetProperty("expectedSha256").GetString(), EsDailyCanonical.Hash(original, limits));
            var copy = Assert.IsType<EsDailyCanonicalValue.Float64>(JsonSerializer.Deserialize<EsDailyCanonicalValue>(JsonSerializer.Serialize(original)));
            var cutoffBits = ulong.Parse(vector.GetProperty("cutoffBitsHex").GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var cutoff = BitConverter.UInt64BitsToDouble(cutoffBits);
            var value = BitConverter.UInt64BitsToDouble(copy.Bits);
            var expected = vector.GetProperty("relation").GetString() switch { "Below" => -1, "Equal" => 0, "Above" => 1, _ => throw new InvalidDataException() };
            Assert.Equal(expected, value.CompareTo(cutoff));
        }
    }
}
