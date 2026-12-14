// Preserves Math.Round(double, digits)'s .NET 10 scaling algorithm.
// Reference: dotnet/runtime v10.0.1 System/Math.cs.
// Copyright (c) .NET Foundation and Contributors. Licensed under the MIT license;
// see DecimalCompatibility.LICENSE.txt in this directory.
namespace TomasAI.IFM.Shared.AlgoMath;

/// <summary>Preserves existing binary midpoint rounding at demonstrated compatibility boundaries.</summary>
public static class DoubleRoundingCompatibility
{
    static ReadOnlySpan<double> Powers10 =>
        [1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15];

    /// <summary>Rounds using the prior scale, round-to-even, unscale sequence.</summary>
    public static double RoundToEven(double value, int digits)
    {
        if ((uint)digits > 15) throw new ArgumentOutOfRangeException(nameof(digits));
        if (Math.Abs(value) < 1e16)
        {
            var scale = Powers10[digits];
            value = Math.Round(value * scale) / scale;
        }
        return value;
    }
}
