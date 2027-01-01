using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Small immutable control receipts survive replacement of run stores.</summary>
public static class BacktestingControlEvidence
{
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static async Task<byte[]> ReadAsync(string path, CancellationToken token, int maximum = 65536)
    {
        if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("BACKTEST.EVIDENCE.ABSOLUTE_PATH_REQUIRED");
        await using var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > maximum) throw new InvalidDataException("BACKTEST.EVIDENCE.TOO_LARGE");
        using var buffer = new MemoryStream(); await file.CopyToAsync(buffer, token).ConfigureAwait(false); return buffer.ToArray();
    }
    public static async Task<T> ReadAsync<T>(string path, CancellationToken token)
        => JsonSerializer.Deserialize<T>(await ReadAsync(path, token).ConfigureAwait(false))
            ?? throw new InvalidDataException("BACKTEST.EVIDENCE.INVALID");
    public static async Task WriteOrVerifyAsync(string path, byte[] bytes, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("BACKTEST.EVIDENCE.ABSOLUTE_PATH_REQUIRED");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            if (!(await ReadAsync(path, token, Math.Max(65536, bytes.Length)).ConfigureAwait(false)).AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("BACKTEST.EVIDENCE.CONFLICT");
            return;
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        await using (var stream = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        { await stream.WriteAsync(bytes, token).ConfigureAwait(false); stream.Flush(true); }
        File.Move(temporary, path, overwrite: false);
    }
    public static string RequireWithin(string path, string directory)
    {
        var full = Path.GetFullPath(path);
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        if (!Path.IsPathFullyQualified(path) || !full.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("BACKTEST.EVIDENCE.PATH_NOT_OWNED");
        return full;
    }
}
