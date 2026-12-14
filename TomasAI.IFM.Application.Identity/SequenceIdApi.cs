using TomasAI.IFM.Shared.Identity;
namespace TomasAI.IFM.Application.Identity;
/// <summary>Application capability for allocating durable business identities.</summary>
public interface ISequenceIdApi
{
    /// <summary>Off-path registration only; retain the returned cache-only handle for submission.</summary>
    TomasAI.IFM.Framework.SequenceId.ICachedSequenceIdPool GetOrCreatePool(string owner, SequenceName name,
        TomasAI.IFM.Framework.SequenceId.SequenceIdPoolOptions options)
        => throw new NotSupportedException("This identity provider does not support prewarmed pools.");
    ValueTask<long> GetSequenceIdAsync(SequenceName name, CancellationToken cancellationToken = default);
    ValueTask<long> GetHighWatermarkAsync(SequenceName name, CancellationToken cancellationToken = default);
}
/// <summary>Preserves the provider's reservation and high-watermark semantics.</summary>
public sealed class SequenceIdApi(TomasAI.IFM.Framework.SequenceId.ISequenceIdGenerator generator) : ISequenceIdApi
{
    readonly TomasAI.IFM.Framework.SequenceId.ISequenceIdGenerator generator = generator ?? throw new ArgumentNullException(nameof(generator));
    public TomasAI.IFM.Framework.SequenceId.ICachedSequenceIdPool GetOrCreatePool(string owner, SequenceName name,
        TomasAI.IFM.Framework.SequenceId.SequenceIdPoolOptions options)
        => generator is TomasAI.IFM.Framework.SequenceId.IPrewarmedSequenceIdGenerator prepared
            ? prepared.GetOrCreatePool(owner, name, options)
            : throw new NotSupportedException("This identity provider does not support prewarmed pools.");
    public ValueTask<long> GetSequenceIdAsync(SequenceName name, CancellationToken cancellationToken = default)
        => generator.GetSequenceIdAsync(name, cancellationToken);
    public ValueTask<long> GetHighWatermarkAsync(SequenceName name, CancellationToken cancellationToken = default)
        => generator.GetHighWatermarkAsync(name, cancellationToken);
}
