namespace TomasAI.IFM.Shared.Workloads;

/// <summary>Durable raw market-data source ownership, independent of enabling downstream EOD/indicator consumers.</summary>
public sealed class StorageWorkloadSelection
{
    public static StorageWorkloadSelection Normal {get;}=new(true);
    public static StorageWorkloadSelection AuthenticatedFileReplay {get;}=new(false);
    public bool RequiresScylla{get;}
    StorageWorkloadSelection(bool requiresScylla)=>RequiresScylla=requiresScylla;
}
