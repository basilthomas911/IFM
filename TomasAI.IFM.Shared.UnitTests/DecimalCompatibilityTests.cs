using System.Globalization;
using TomasAI.IFM.Shared.AlgoMath;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests;

public sealed class DecimalCompatibilityTests
{
    [Theory]
    [InlineData("0.1", "0.1")]
    [InlineData("1.23", "1.23")]
    [InlineData("-123.4567", "-123.4567")]
    [InlineData("0.08164965809277261", "0.0816496580927726")]
    public void Binary_to_decimal_retains_the_existing_persisted_significant_digits(string source, string expected)
        => Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture),
            DecimalCompatibility.FromDouble(double.Parse(source, CultureInfo.InvariantCulture)));

    [Fact]
    public void Special_values_preserve_overflow_and_underflow_contracts()
    {
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, Math.ScaleB(1, 96), -Math.ScaleB(1, 96) })
            Assert.Throws<OverflowException>(() => DecimalCompatibility.FromDouble(value));
        Assert.Equal(decimal.GetBits(0m), decimal.GetBits(DecimalCompatibility.FromDouble(-double.Epsilon)));
        Assert.Equal(14.1m, DecimalCompatibility.FromSingle(float.Parse("14.1", CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Decimal_to_double_retains_the_prior_rounding_and_negative_zero_bits()
    {
        var value = decimal.Parse("10000000000000.099609375", CultureInfo.InvariantCulture);
        var expected = double.Parse("10000000000000.09765625", CultureInfo.InvariantCulture);
        Assert.Equal(BitConverter.DoubleToUInt64Bits(expected), BitConverter.DoubleToUInt64Bits(DecimalCompatibility.ToDouble(value)));
        Assert.Equal(1UL << 63, BitConverter.DoubleToUInt64Bits(DecimalCompatibility.ToDouble(new decimal(0, 0, 0, true, 28))));
    }
}
