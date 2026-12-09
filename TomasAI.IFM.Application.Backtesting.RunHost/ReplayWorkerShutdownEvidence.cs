namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Observed cleanup facts, independent of trading reconciliation.
/// A stopped initialization can retain unfinished work; it is not a completed replay.</summary>
public sealed record ReplayWorkerShutdownEvidence(DateTimeOffset PhysicalStartedAtUtc,
    DateTimeOffset LogicalBeforeUtc, DateTimeOffset? LogicalAfterUtc, long OutstandingCausalWork,
    string? PendingBusinessFailure, bool SourceAdmissionClosed = false, bool ActorsJoined = false,
    bool SupervisorStopped = false, bool ApplicationStopped = false, bool NativeJoined = false,
    bool ResourcesReleased = false, DateTimeOffset? PhysicalCompletedAtUtc = null)
{
    public bool Complete => SourceAdmissionClosed && ActorsJoined && SupervisorStopped && ApplicationStopped
        && NativeJoined && ResourcesReleased && LogicalAfterUtc is not null && PhysicalCompletedAtUtc is not null;

    public static bool IsCleanStartupStop(Exception failure, bool explicitStartupStop, bool physicalDeadlineExpired,
        ReplayWorkerShutdownEvidence? shutdown)
        => failure is OperationCanceledException && explicitStartupStop && !physicalDeadlineExpired && shutdown is { Complete: true };
}
