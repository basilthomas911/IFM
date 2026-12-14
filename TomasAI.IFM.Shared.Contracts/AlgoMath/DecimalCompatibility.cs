// Preserves the .NET 10 Decimal.DecCalc conversion algorithms, adapted to public
// decimal/UInt128 APIs. Reference: dotnet/runtime v10.0.1 Decimal.DecCalc.cs.
// Copyright (c) .NET Foundation and Contributors. Licensed under the MIT license.
namespace TomasAI.IFM.Shared.AlgoMath;

/// <summary>Stable .NET 10 floating/decimal conversions for existing persisted calculation contracts.
/// Use only at versioned compatibility boundaries; this is not a global replacement for numeric casts.</summary>
public static class DecimalCompatibility
{
    static ReadOnlySpan<double> Powers10 =>
    [1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9,
     1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19,
     1e20, 1e21, 1e22, 1e23, 1e24, 1e25, 1e26, 1e27, 1e28];

    public static decimal FromDouble(double value)
        => FromBinary(value, (int)((BitConverter.DoubleToUInt64Bits(value) >> 52) & 0x7ff) - 1022, 14);

    public static decimal FromSingle(float value)
        => FromBinary(value, (int)((BitConverter.SingleToUInt32Bits(value) >> 23) & 0xff) - 126, 6);

    static decimal FromBinary(double value, int exponent, int fractionalDigits)
    {
        if (exponent < -94) return 0m;
        if (exponent > 96) throw new OverflowException("Value was either too large or too small for a Decimal.");
        var negative = value < 0;
        if (negative) value = -value;
        var scaled = value;
        var power = fractionalDigits - ((exponent * 19728) >> 16);
        if (power >= 0)
        {
            power = Math.Min(power, 28);
            scaled *= Powers10[power];
        }
        else if (power != -1 || scaled >= Powers10[fractionalDigits + 1]) scaled /= Powers10[-power];
        else power = 0;
        if (scaled < Powers10[fractionalDigits] && power < 28) { scaled *= 10; power++; }
        // The single-argument ToEven operation is unchanged by .NET 11's digits-overload change.
        var mantissa = (ulong)(long)Math.Round(scaled);
        if (mantissa == 0) return 0m;
        UInt128 coefficient = mantissa;
        if (power < 0)
        {
            for (var i = 0; i < -power; i++) coefficient *= 10;
            power = 0;
            if (coefficient >> 96 != 0) throw new OverflowException("Value was either too large or too small for a Decimal.");
        }
        else
        {
            var removable = Math.Min(power, fractionalDigits);
            while (removable > 0 && mantissa % 10 == 0) { mantissa /= 10; power--; removable--; }
            coefficient = mantissa;
        }
        return new decimal(unchecked((int)(uint)coefficient), unchecked((int)(uint)(coefficient >> 32)),
            unchecked((int)(uint)(coefficient >> 64)), negative, (byte)power);
    }

    public static double ToDouble(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var low = ((ulong)(uint)bits[1] << 32) | (uint)bits[0];
        var result = ((double)low + (double)(uint)bits[2] * 1.8446744073709552e19) / Powers10[(bits[3] >> 16) & 0xff];
        return bits[3] < 0 ? -result : result;
    }

    public static float ToSingle(decimal value) => (float)ToDouble(value);
}
