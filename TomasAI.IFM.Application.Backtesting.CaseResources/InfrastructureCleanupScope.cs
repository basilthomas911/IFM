namespace TomasAI.IFM.Application.Backtesting.CaseResources;

/// <summary>Permission to retain a receipt after an owned service exits. This is not process-join or financial evidence.</summary>
public static class InfrastructureCleanupScope
{
    public static bool IsJoinReceipt(string infrastructureRoot,string path,int ownedProcessId,long ownedStartedUtcTicks)
    {
        if(ownedProcessId<1||ownedStartedUtcTicks<1||!Path.IsPathFullyQualified(path)||!Path.IsPathFullyQualified(infrastructureRoot))return false;
        return Path.GetDirectoryName(Path.GetFullPath(path))!.Equals(Path.GetFullPath(infrastructureRoot),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)
            &&Path.GetFileName(path)==$"console-join-{ownedProcessId}-{ownedStartedUtcTicks}.json";
    }
}
