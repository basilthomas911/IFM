namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;

/// <summary>Explicit opt-in profile. No registration or Development activation follows from constructing options.</summary>
public sealed record EsDailyExecutionRuntimeOptions(bool Enabled, string Lane, TimeSpan MaximumEvidenceAge,
    TimeSpan ShutdownDeadline)
{
    public TimeSpan DispatchSoftDeadline { get; init; } = TimeSpan.FromMilliseconds(250);
    public TimeSpan OwnerStallDeadline { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>In-process host capability; never serialized or accepted from actor ingress.</summary>
public sealed class EsDailyExecutionHostPermit { }

public sealed record EsDailySubmissionResult(Guid CommandId, Guid IntentId, string Outcome,
    string Category, string BrokerOrderId = "", bool HistoryCommitted = false);
