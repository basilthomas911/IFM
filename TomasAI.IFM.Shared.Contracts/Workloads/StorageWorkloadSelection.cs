namespace TomasAI.IFM.Shared.Workloads;

/// <summary>Durable raw market-data source ownership, independent of enabling downstream EOD/indicator consumers.</summary>
public sealed class StorageWorkloadSelection
{
    public static StorageWorkloadSelection Normal {get;}=new(true,false);
    public static StorageWorkloadSelection AuthenticatedFileReplay {get;}=new(false,false);
    public static StorageWorkloadSelection NormalFileArchive {get;}=new(false,true);
    public bool RequiresScylla{get;}
    public bool UsesNormalFileArchive{get;}
    StorageWorkloadSelection(bool requiresScylla,bool normalFileArchive){RequiresScylla=requiresScylla;UsesNormalFileArchive=normalFileArchive;}
    public static StorageWorkloadSelection Parse(string? mode)=>mode switch
    {
        null or "" or "Scylla"=>Normal,
        "FileArchive"=>NormalFileArchive,
        _=>throw new ArgumentException("Unknown explicit raw storage mode.",nameof(mode))
    };
}
