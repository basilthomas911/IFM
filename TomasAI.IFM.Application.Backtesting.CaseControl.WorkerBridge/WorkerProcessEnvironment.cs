using System.Diagnostics;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

/// <summary>Explicit child environment. Runtime scratch files belong to the attempt, not the Windows profile.</summary>
internal static class WorkerProcessEnvironment
{
    internal static string Configure(ProcessStartInfo start,string mutableDirectory)
    {
        if(!Path.IsPathFullyQualified(mutableDirectory))throw new ArgumentException("Absolute owned mutable directory required.");
        var temporary=WorkerBridgeFiles.Owned(mutableDirectory,Path.Combine(mutableDirectory,"runtime-temp"));
        var allowed=new HashSet<string>(["SystemRoot","WINDIR","PATH","DOTNET_ROOT","DOTNET_ROOT_X64","DOTNET_MULTILEVEL_LOOKUP","COMSPEC","PROCESSOR_ARCHITECTURE","NUMBER_OF_PROCESSORS"],StringComparer.OrdinalIgnoreCase);
        foreach(var key in start.Environment.Keys.Where(key=>!allowed.Contains(key)).ToArray())start.Environment.Remove(key);
        start.Environment["TEMP"]=temporary;start.Environment["TMP"]=temporary;
        start.Environment["DOTNET_ENVIRONMENT"]="Backtesting";start.Environment["ASPNETCORE_ENVIRONMENT"]="Backtesting";
        return temporary;
    }
}
