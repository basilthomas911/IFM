namespace TomasAI.IFM.IntegrationTesting;

/// <summary>Gives separately owned integration hosts disjoint process-exclusive recovery and emulator files.</summary>
public static class IsolatedHostStatePaths
{
    static readonly string[] RecoverySections = ["TradeSessionBarRecovery", "ItiIngressRecovery", "TdiResultRecovery",
        "IronCondorPositionRecovery", "FuturesOptionRoutingRecovery", "FuturesRoutingRecovery", "DailyFuturesExitRecovery",
        "WorkflowInitializationRecovery", "WorkflowCompositionRecovery", "WorkflowMarketConditionRecovery",
        "WorkflowReservationRecovery", "WorkflowCompositionFunctionRecovery", "WorkflowSelectionFunctionRecovery",
        "WorkflowAssessmentFunctionRecovery", "WorkflowRegimeFunctionRecovery", "WorkflowPublicationRecovery"];

    public static IReadOnlyDictionary<string, string> Settings(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var absolute = Path.GetFullPath(root);
        var settings = RecoverySections.ToDictionary(section => $"AppSettings:{section}:Directory",
            section => Path.Combine(absolute, "recovery", section), StringComparer.Ordinal);
        settings.Add("TradeBroker:Emulator:LedgerPath", Path.Combine(absolute, "emulator", "ledger.json"));
        settings.Add("Actors:RealtimeMailboxes:Directory", Path.Combine(absolute, "realtime-mailboxes"));
        return settings;
    }
}
