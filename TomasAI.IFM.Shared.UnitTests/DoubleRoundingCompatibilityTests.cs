using TomasAI.IFM.Shared.AlgoMath;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests;

public sealed class DoubleRoundingCompatibilityTests
{
    [Theory]
    // Bit patterns captured from the unchanged model on actual .NET 10.0.11.
    [InlineData(-4616194121654385771L, -4616189618054758400L)]
    [InlineData(-4616203128853640511L, -4616207632453267882L)]
    public void Existing_binary_midpoint_results_are_preserved(long input, long expected)
        => Assert.Equal(expected, BitConverter.DoubleToInt64Bits(
            DoubleRoundingCompatibility.RoundToEven(BitConverter.Int64BitsToDouble(input), 3)));

    [Fact]
    public void Special_values_signed_zero_and_digit_validation_are_preserved()
    {
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e16, -1e16, -0d })
            Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(DoubleRoundingCompatibility.RoundToEven(value, 3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DoubleRoundingCompatibility.RoundToEven(1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DoubleRoundingCompatibility.RoundToEven(1, 16));
    }
}
