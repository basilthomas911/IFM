using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.MarketData;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Valid metadata mechanics only. Its synthetic files must never be
/// executed, decoded or reported as genuine historical trading coverage.</summary>
internal static class BacktestingSyntheticSourceFixture
{
    internal static ReplayEsDataset Create(string root, DateOnly date)
    {
        var path = Path.Combine(root, "synthetic-artifact.bin");
        File.WriteAllText(path, "Synthetic metadata mechanics only; never executable or decoded.");
        var file = new ReplayLocalFile(path, new FileInfo(path).Length, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))));
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).AddDays(-1).AddHours(23);
        return new(1, file, file, new("GLBX.MDP3", file.Sha256, path, file.Bytes, file.Sha256), file,
            new("GLBX.MDP3", file.Sha256, path, file.Bytes, file.Sha256, "ES20261218", "ESZ6", 42, 1,
                start.AddDays(-7), start.AddDays(1)),
            [new("synthetic-source", 1, path, file.Bytes, file.Sha256, start.AddHours(-23), start.AddDays(1))],
            "ES20261218", "ESZ6", 42, 1, date, start, start.AddMinutes(5).AddSeconds(1), start.AddHours(23),
            EconomicCalendar: file, InitializationPublicationStartUtc: start.AddMinutes(5), ReplayExecutable: file);
    }
}
