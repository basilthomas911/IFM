using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>One committed stage authorizes one repeatable external operation.
/// Implementations persist their receipt before returning, compare every fence,
/// and reconcile ambiguous completion using OperationId rather than repeating it.</summary>
public sealed record BacktestingRunEffect(BacktestingRun Run, Guid OperationId, string Step)
{
    public static BacktestingRunEffect Create(BacktestingRun run, string step)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (!run.Id.IsValid || run.Generation <= 0 || run.Revision <= 0 || string.IsNullOrWhiteSpace(step))
            throw new ArgumentException("A committed run and named step are required.");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(':', "IFM.Backtesting.Effect.v1",
            run.Id.Value.ToString("N"), run.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture),
            run.TargetRegistrySha256, step)));
        return new(run, new Guid(bytes.AsSpan(0, 16)), step);
    }
}

/// <summary>Evidence references a retained, immutable operational receipt, never
/// a synthesized financial result. An empty or foreign proof cannot advance state.</summary>
public sealed record BacktestingRunEffectReceipt(Guid RunId, long Generation, Guid OperationId,
    string TargetRegistrySha256, string EvidenceSha256, string Detail)
{
    public void Require(BacktestingRunEffect effect)
    {
        if (RunId != effect.Run.Id.Value || Generation != effect.Run.Generation || OperationId != effect.OperationId
            || TargetRegistrySha256 != effect.Run.TargetRegistrySha256
            || EvidenceSha256 is not { Length: 64 } || !EvidenceSha256.All(char.IsAsciiHexDigitLower)
            || string.IsNullOrWhiteSpace(Detail) || Detail.Length > 4096)
            throw new InvalidOperationException("BACKTEST.EFFECT.RECEIPT_FENCED");
    }
}

/// <summary>Owning application layer coordinates processes and reset services.
/// Quiescence must prove all owned writers exited/fenced; Reset cannot delete the
/// control plane. Replay returns only after EOF/Stop admission and causal drain.
/// No implementation or qualified default is installed by actor bootstrap.</summary>
public interface IBacktestingRunEffects
{
    Task<BacktestingRunEffectReceipt> QuiesceAsync(BacktestingRunEffect effect, CancellationToken physicalCancellation);
    Task<BacktestingRunEffectReceipt> ResetAsync(BacktestingRunEffect effect, CancellationToken physicalCancellation);
    Task<BacktestingRunEffectReceipt> PrepareAsync(BacktestingRunEffect effect, CancellationToken physicalCancellation);
    Task<BacktestingRunEffectReceipt> ReplayAndDrainAsync(BacktestingRunEffect effect, CancellationToken physicalCancellation);
}
