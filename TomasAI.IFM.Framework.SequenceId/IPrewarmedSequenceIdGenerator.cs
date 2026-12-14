namespace TomasAI.IFM.Framework.SequenceId;

/// <summary>Additive off-path preparation surface on the existing sequence authority.</summary>
public interface IPrewarmedSequenceIdGenerator
{
    /// <summary>Registers an exclusive, named pool without allocating database IDs. Reuse its handle on the hot path.</summary>
    ICachedSequenceIdPool GetOrCreatePool(string owner, SequenceName sequence, SequenceIdPoolOptions options);
}
