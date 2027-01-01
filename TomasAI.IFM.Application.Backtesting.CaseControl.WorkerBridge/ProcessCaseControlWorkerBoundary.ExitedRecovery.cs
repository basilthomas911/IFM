using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

public sealed partial class ProcessCaseControlWorkerBoundary
{
    static bool ExactProcessHasExited(WorkerProcessIdentity expected)
    {
        Process process;try{process=Process.GetProcessById(expected.ProcessId);}catch(ArgumentException){return true;}
        using(process)
        {
            if(process.HasExited)return true;
            // A reused PID proves that the old creation has exited. Never signal or join the unrelated process.
            if(process.StartTime.ToUniversalTime().Ticks!=expected.ProcessStartedUtcTicks)return true;
            RequireSameProcess(Capture(process,expected.ExecutableSha256),expected);return false;
        }
    }
    string ExitedWitnessPath(WorkerV2LaunchPlan plan)=>Path.Combine(plan.Invocation.ProtocolDirectory,"recovery","observed-exit-"+owner.Epoch+".json");
    async Task<string> ExitedWitnessHashAsync(WorkerV2LaunchPlan plan,CancellationToken token)=>WorkerBridgeFiles.Hash(await WorkerBridgeFiles.ReadAsync(ExitedWitnessPath(plan),token));
    async Task ObserveExitedRecoveryAsync(ControlAttemptAddress address,WorkerV2LaunchPlan plan,WorkerV2Ownership ownership,CancellationToken token)
    {
        fence.Require(address,"AuthenticateExisting");
        var launch=await WorkerBridgeFiles.ReadAsync<WorkerProcessIdentity>(Path.Combine(plan.Invocation.ProtocolDirectory,"launch-process.json"),token);RequireSameProcess(launch,ownership.Worker);
        var exit=await ReadArchivedExitOriginalAsync(address,plan,ownership,token);
        if(!ExactProcessHasExited(ownership.Worker))WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_RECOVERY_PROCESS_STILL_LIVE");
        var witness=new WorkerExitedRecoveryWitness(2,address.RunId,address.Generation,owner.ControllerId,owner.Epoch,ownership.Worker,
            WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(ownership,WorkerBridgeFiles.Json)),WorkerBridgeFiles.Hash(await WorkerBridgeFiles.ReadAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json"),token)),await SealHashAsync(plan,token),DateTimeOffset.UtcNow);
        fence.Require(address,"AuthenticateExisting");var path=ExitedWitnessPath(plan);
        if(!File.Exists(path))await WorkerBridgeFiles.WriteImmutableAsync(path,witness,token);
        if(await ArchivedExitAsync(address,plan,ownership,token) is null)WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_RECOVERY_WITNESS_MISSING");
    }
    async Task<WorkerV2Reply?> ArchivedExitAsync(ControlAttemptAddress address,WorkerV2LaunchPlan plan,WorkerV2Ownership ownership,CancellationToken token)
    {
        var path=ExitedWitnessPath(plan);if(!File.Exists(path))return null;store.RequireCurrent(owner);
        var witness=await WorkerBridgeFiles.ReadAsync<WorkerExitedRecoveryWitness>(path,token);
        if(witness.Version!=2||witness.RunId!=address.RunId||witness.Generation!=address.Generation||witness.ControllerId!=owner.ControllerId||witness.ControllerEpoch!=owner.Epoch||witness.Worker!=ownership.Worker
            ||witness.OwnershipSha256!=WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(ownership,WorkerBridgeFiles.Json))||witness.SealSha256!=await SealHashAsync(plan,token)
            ||witness.ExitSha256!=WorkerBridgeFiles.Hash(await WorkerBridgeFiles.ReadAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json"),token)))WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_RECOVERY_WITNESS_CHANGED");
        if(!ExactProcessHasExited(ownership.Worker))WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_RECOVERY_PROCESS_STILL_LIVE");
        return await ReadArchivedExitOriginalAsync(address,plan,ownership,token);
    }
    async Task<WorkerV2Reply> ReadArchivedExitOriginalAsync(ControlAttemptAddress address,WorkerV2LaunchPlan plan,WorkerV2Ownership ownership,CancellationToken token)
    {
        var exit=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json"),token);RequireReplyOwnership(exit,ownership);
        if(exit.Version!=2||exit.RunId!=address.RunId||exit.Generation!=address.Generation||exit.ControllerId==Guid.Empty||exit.ControllerEpoch<ownership.LaunchControllerEpoch||exit.ControllerEpoch>owner.Epoch
            ||exit.Status!="Joined"||!exit.AdmissionClosed||!exit.OriginalsPreserved)WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_RECOVERY_ORIGINALS_UNPROVEN");
        _=Cut(exit);_=await PendingAsync(plan,exit,token);
        if(plan.Invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication)
        {
            if(!exit.NormalApplicationStarted||!exit.NormalApplicationJoined||!WorkerBridgeFiles.IsHash(exit.FinancialEvidenceSha256))WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_RECOVERY_NORMAL_WRITERS_UNPROVEN");
            var bytes=await WorkerBridgeFiles.ReadAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"financial-at-cut.json"),token);
            if(WorkerBridgeFiles.Hash(bytes)!=exit.FinancialEvidenceSha256)WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_RECOVERY_FINANCIAL_CHANGED");
            _=WorkerFinancialCutFacts.Read(bytes,plan.Invocation,exit);
        }
        else if(exit.NormalApplicationStarted||exit.NormalApplicationJoined)WorkerBridgeFiles.Fail("WORKER.BRIDGE.PROTOCOL_SCOPE_CONFLICT");
        return exit;
    }
}
