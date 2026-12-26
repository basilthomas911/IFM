using System.Collections.Immutable;
using TomasAI.IFM.Application.Contracts.Portfolio;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;

namespace Ifm.SnapshotNormalQualification;

/// <summary>Explicit incapable legacy read binding. Never returns financial state or readiness.</summary>
public sealed class DenyPortfolioFundOrderReader : IPortfolioFundOrderReader
{
    readonly object gate = new();
    readonly Queue<string> diagnostics = [];
    const int MaximumDiagnostics = 16;
    long attempts;
    public long Attempts => Interlocked.Read(ref attempts);
    public ImmutableArray<string> Diagnostics { get { lock (gate) return diagnostics.ToImmutableArray(); } }
    public Task<FundOrderProjectionReadModel> ReadOrderAsync(PortfolioFundId fund, int orderId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref attempts);
        lock (gate)
        {
            if (diagnostics.Count == MaximumDiagnostics) diagnostics.Dequeue();
            diagnostics.Enqueue("NORMAL.AUDIT_PROBE.PORTFOLIO_READ_DENIED");
        }
        throw new InvalidOperationException("NORMAL.AUDIT_PROBE.PORTFOLIO_READ_DENIED");
    }
}
