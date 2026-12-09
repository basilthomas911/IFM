using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;

namespace TomasAI.IFM.Application.Backtesting.Worker.MarketData;

/// <summary>Uses the ordinary supervised-source admission and drain for one
/// exact replay epoch. This does not bypass downstream source fencing.</summary>
public sealed class ReplayDatasetAdmission(DatasetWorkerAdmissionRegistry registry,
    ReplayTimeProvider clock, DateOnly valueDate, long manifestRevision,
    Action<DatasetWorkerAdmissionRegistry, DatasetWorkerAdmission>? bind = null) : IAsyncDisposable
{
    readonly DatasetWorkerAdmission identity = new("GLBX.MDP3", valueDate,
        clock.Identity.RunId, clock.WorkerGenerationId, manifestRevision);
    bool disposed;
    public void Admit()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        registry.Admit(identity);
        try { bind?.Invoke(registry, identity); }
        catch { registry.Close(identity.Dataset, identity.GenerationId); throw; }
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        registry.Close(identity.Dataset, identity.GenerationId);
        await registry.WaitForProcessingDrainAsync(identity.Dataset, identity.GenerationId,
            TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
    }
}
