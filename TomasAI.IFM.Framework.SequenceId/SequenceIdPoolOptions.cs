namespace TomasAI.IFM.Framework.SequenceId;

/// <summary>Explicit bounded preparation budget; database allocation size remains unchanged.</summary>
public sealed record SequenceIdPoolOptions(int BlockCount, int LowWatermark, long MaximumId = int.MaxValue)
{
    public void Validate()
    {
        if (BlockCount is < 2 or > 64)
            throw new ArgumentOutOfRangeException(nameof(BlockCount));
        if (LowWatermark < 1 || LowWatermark > (BlockCount - 1) * SequenceIdSettings.AllocationSize)
            throw new ArgumentOutOfRangeException(nameof(LowWatermark));
        if (MaximumId < SequenceIdSettings.AllocationSize)
            throw new ArgumentOutOfRangeException(nameof(MaximumId));
    }
}
