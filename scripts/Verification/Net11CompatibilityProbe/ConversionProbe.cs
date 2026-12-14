using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Shared.AlgoMath;

internal static class ConversionProbe
{
    // The control invokes actual .NET 10 casts; the candidate invokes the adapter.
    // Explicit bits avoid runtime PRNG changes and compile-time numeric folding.
    public static object Capture()
    {
        var native = Environment.Version.Major == 10;
        var rows = new List<string>();
        ulong state = 0x2839a54fe1239876;
        ulong Next() => state = unchecked(state * 6364136223846793005UL + 1442695040888963407UL);
        string DecimalResult(Func<decimal> conversion)
        {
            try { return string.Join(",", decimal.GetBits(conversion())); }
            catch (OverflowException) { return "OverflowException"; }
        }
        void FromDouble(double value)
        {
            var expected = DecimalResult(() => native ? (decimal)value : DecimalCompatibility.FromDouble(value));
            var actual = DecimalResult(() => DecimalCompatibility.FromDouble(value));
            if (expected != actual) throw new InvalidDataException($"Double adapter differs from native control: {value.ToString("R", CultureInfo.InvariantCulture)}: {expected} vs {actual}");
            rows.Add("D:" + BitConverter.DoubleToUInt64Bits(value) + ":" + expected);
        }
        void FromSingle(float value)
        {
            var expected = DecimalResult(() => native ? (decimal)value : DecimalCompatibility.FromSingle(value));
            var actual = DecimalResult(() => DecimalCompatibility.FromSingle(value));
            if (expected != actual) throw new InvalidDataException($"Single adapter differs from native control: {value.ToString("R", CultureInfo.InvariantCulture)}: {expected} vs {actual}");
            rows.Add("F:" + BitConverter.SingleToUInt32Bits(value) + ":" + expected);
        }
        void FromDecimal(decimal value)
        {
            var expectedDouble = BitConverter.DoubleToUInt64Bits(native ? (double)value : DecimalCompatibility.ToDouble(value));
            var expectedSingle = BitConverter.SingleToUInt32Bits(native ? (float)value : DecimalCompatibility.ToSingle(value));
            if (expectedDouble != BitConverter.DoubleToUInt64Bits(DecimalCompatibility.ToDouble(value))
                || expectedSingle != BitConverter.SingleToUInt32Bits(DecimalCompatibility.ToSingle(value)))
                throw new InvalidDataException($"Decimal adapter differs from native control: {value}");
            rows.Add("M:" + string.Join(",", decimal.GetBits(value)) + ":" + expectedDouble + ":" + expectedSingle);
        }
        foreach (var value in new[] { 0d, -0d, double.Epsilon, -double.Epsilon, double.MaxValue, double.MinValue,
            double.NaN, double.PositiveInfinity, double.NegativeInfinity, .1, 1e-28, 5e-29, Math.BitDecrement(5e-29),
            Math.ScaleB(1, 96), Math.BitDecrement(Math.ScaleB(1, 96)), Math.BitIncrement(.1), Math.BitDecrement(.1) }) FromDouble(value);
        foreach (var value in new[] { 0f, -0f, float.Epsilon, float.MaxValue, float.MinValue, float.NaN,
            float.PositiveInfinity, float.NegativeInfinity, 14.1f, 1e-28f }) FromSingle(value);
        foreach (var value in new[] { 0m, decimal.MaxValue, decimal.MinValue, new decimal(0, 0, 0, true, 28),
            decimal.Parse("10000000000000.099609375", CultureInfo.InvariantCulture) }) FromDecimal(value);
        for (var i = 0; i < 8192; i++)
        {
            FromDouble(BitConverter.UInt64BitsToDouble(Next()));
            FromSingle(BitConverter.UInt32BitsToSingle((uint)Next()));
            FromDecimal(new decimal(unchecked((int)Next()), unchecked((int)Next()), unchecked((int)Next()),
                (Next() & 1) != 0, (byte)(Next() % 29)));
        }
        return new { Cases = rows.Count, Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", rows)))) };
    }
}
