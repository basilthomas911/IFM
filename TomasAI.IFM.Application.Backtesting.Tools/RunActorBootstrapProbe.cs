using TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Technical qualification uses the same composition as the product
/// worker. A null run grants no trading opening permission or product acceptance.</summary>
internal static class RunActorBootstrapProbe
{
    public static Task<int> RunAsync(string datasetPath, string manifestPath, string metadataPath,
        string reportPath, string? historyManifest = null)
        => ReplayApplicationHost.RunAsync(datasetPath, manifestPath, metadataPath, reportPath, historyManifest);
}
