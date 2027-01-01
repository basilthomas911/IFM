using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;

namespace TomasAI.IFM.Application.Backtesting.Worker.MarketData;

/// <summary>Uses the ordinary supervised-source admission and drain for one
/// exact replay epoch. This does not bypass downstream source fencing.</summary>
public sealed class ReplayDatasetAdmission(DatasetWorkerAdmissionRegistry registry,
    ReplayTimeProvider clock, DateOnly valueDate, long manifestRevision,
    Action<DatasetWorkerAdmissionRegistry, DatasetWorkerAdmission>? bind = null, IReadOnlyList<string>? datasets = null) : IAsyncDisposable
{
    readonly DatasetWorkerAdmission[] identities = (datasets ?? ["GLBX.MDP3"]).Distinct(StringComparer.Ordinal)
        .Select(dataset => dataset is "GLBX.MDP3" or "XCBF.PITCH" ? new DatasetWorkerAdmission(dataset, valueDate,
            clock.Identity.RunId, clock.WorkerGenerationId, manifestRevision) : throw new ArgumentException("Unknown replay dataset.")).ToArray();
    bool disposed;
    public void Admit()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (identities.Length == 0) throw new InvalidOperationException("Replay dataset admission cannot be empty.");
        try { foreach (var identity in identities) { registry.Admit(identity); bind?.Invoke(registry, identity); } }
        catch { foreach (var identity in identities) registry.Close(identity.Dataset, identity.GenerationId); throw; }
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        foreach (var identity in identities) registry.Close(identity.Dataset, identity.GenerationId);
        await Task.WhenAll(identities.Select(identity => registry.WaitForProcessingDrainAsync(identity.Dataset, identity.GenerationId,
            TimeSpan.FromSeconds(20), CancellationToken.None))).ConfigureAwait(false);
    }
}
