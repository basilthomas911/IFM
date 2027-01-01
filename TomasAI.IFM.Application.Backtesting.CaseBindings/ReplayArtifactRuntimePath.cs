namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

/// <summary>Codec-derived runtime filenames. Portable CAS bytes and source identities remain unchanged.</summary>
public static class ReplayArtifactRuntimePath
{
    public static string Relative(string sha256,string schemaId)
    {
        if(!RuntimeBindingRequest.Hash(sha256))RuntimeBindingRequest.Fail("BIND.ARTIFACT_PATH_HASH","A complete immutable content hash is required.");
        var extension=schemaId switch{"Binary.Dll.v1"=>".dll","Binary.Exe.v1"=>".exe",_=>""};
        return "artifacts/"+sha256+extension;
    }
    public static string Owned(string inputDirectory,string sha256,string schemaId)=>Path.Combine(inputDirectory,Relative(sha256,schemaId).Replace('/',Path.DirectorySeparatorChar));
}
