namespace TomasAI.IFM.Shared.EventModelActor;
/// <summary>Operational capability exposed to actors without depending on its runtime implementation.</summary>
public interface ISupervisorRuntimeContext : IActorFailureSink, IActorRuntimeMetricsSourceProvider
{
    void RegisterWorker(ISupervisorWorkerMetricsSource worker);
    void RemoveWorker(ISupervisorWorkerMetricsSource worker);
    void RegisterProjector(ISupervisorProjectorMetricsSource projector);
    /// <summary>Reads effective contracts from actual registered owners without using actor mailboxes.</summary>
    SupervisorProjectionContractPlan CaptureProjectionContractPlan()
        => new([], ["SupervisorRuntime.ContractPlanUnavailable"]);
    SupervisorRuntimeSnapshot CaptureSnapshot(DateTime? fromUtc = null, DateTime? toUtc = null);
    IReadOnlyList<SupervisorFailureRecord> ReadFailures(DateTime fromUtc, DateTime toUtc);
}
