namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>An offline operation has no qualified local source/adapter. Never
/// retry through a provider, fabricate a result or report the feed as ready.</summary>
public sealed class ReplayNoCoverageException : InvalidOperationException
{
    public string Code => "REPLAY.NO_COVERAGE";
    public string Operation { get; }
    public ReplayNoCoverageException(string operation) : base($"REPLAY.NO_COVERAGE: {operation}")
    { ArgumentException.ThrowIfNullOrWhiteSpace(operation); Operation = operation; }
}
