namespace TomasAI.IFM.Application.MarketData.Storage;

public sealed record RawFuturesStorageOptions
{
    public bool Enabled { get; init; }
    public bool RequireSourceHealth { get; init; } = true;
    public string Directory { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "RawFuturesStorage");
    /// <summary>Retained sealed journals, outside the native bounded spool. Null selects its sibling directory.</summary>
    public string? ArchiveDirectory { get; init; }
    public string ResolvedArchiveDirectory => Path.GetFullPath(ArchiveDirectory ?? Directory + "-archive");
    public string Scope { get; init; } = "development";
    public string NatsUrl { get; init; } = "nats://127.0.0.1:4222";
    public int BatchCount { get; init; } = 64;
    public int FlushMilliseconds { get; init; } = 10;
    public string Subject => $"ifm.{Scope}.rawfutures.storage.v1";
    public string Stream => "IFM_RAW_FUTURES_" + Scope.Replace('-', '_');
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Directory) || Scope.Length is < 1 or > 64
            || Scope.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') || BatchCount is < 1 or > 64
            || FlushMilliseconds is < 1 or > 25) throw new InvalidOperationException("Invalid raw futures storage configuration.");
        var spool = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory));
        var archive = Path.TrimEndingDirectorySeparator(ResolvedArchiveDirectory);
        if (string.Equals(spool, archive, StringComparison.OrdinalIgnoreCase)
            || archive.StartsWith(spool + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || spool.StartsWith(archive + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Retained raw archives must be outside the native spool directory.");
        RequireDirectDirectoryAncestry(spool);
        RequireDirectDirectoryAncestry(archive);
    }
    static void RequireDirectDirectoryAncestry(string path)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
            if (directory.LinkTarget is not null || directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Raw spool/archive directory ancestry must not use symbolic links or junction aliases.");
    }
}
