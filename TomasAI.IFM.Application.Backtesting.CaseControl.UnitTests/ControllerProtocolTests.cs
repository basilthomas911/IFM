using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

public sealed class ControllerProtocolTests
{
    const string Capability="component-control-capability";static readonly string Hash=new('a',64);static readonly DateTimeOffset Cut=new(2026,11,4,14,25,0,TimeSpan.Zero);
    [Fact] public async Task Identical_start_retry_returns_immutable_receipt_before_missing_sources_or_revision_check()
    {
        using var f=new Fixture();var request=Request();var receipt=await f.Controller.StartAsync(request,Capability);f.Preflight.Throw=true;
        Assert.Equal(CanonicalJson.Hash(receipt),CanonicalJson.Hash(await f.Controller.StartAsync(request with{ExpectedRevision=999},Capability)));Assert.Equal(1,f.Preflight.Calls);Assert.Equal(0,f.Worker.Starts);
        await Assert.ThrowsAsync<ControlStoreException>(()=>f.Controller.StartAsync(request with{SubmittedInputs=new JsonObject{["caseSha256"]=new string('b',64),["schemaVersion"]=2}},Capability));Assert.Equal(1,f.Preflight.Calls);
    }
    [Fact] public async Task Different_concurrent_starts_cannot_allocate_two_active_attempts()
    {
        using var f=new Fixture();var first=await f.Controller.StartAsync(Request(),Capability);
        await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.StartAsync(Request(),Capability));Assert.Equal(1,f.Preflight.Calls);Assert.Equal(1,(await f.Status()).LastGeneration);Assert.Equal(0,f.Worker.Preparations);
    }
    [Fact] public async Task Unauthorized_mutation_neither_reads_receipts_nor_prepares_or_journals()
    {
        using var f=new Fixture();var revision=f.Store.Read().Revision;await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.StartAsync(Request(),"foreign"));Assert.Equal(revision,f.Store.Read().Revision);Assert.Equal(0,f.Preflight.Calls);Assert.Equal(0,f.Worker.Preparations);
    }
    [Fact] public async Task Legacy_inventory_rejection_retains_diagnostic_but_never_invents_an_attempt_or_operation_binding()
    {
        using var f=new Fixture(complete:false);await Assert.ThrowsAsync<ControlStoreException>(()=>f.Controller.StartAsync(Request(),Capability));var status=await f.Status();Assert.Null(status.Current);Assert.Single(status.Journal!);Assert.Empty(f.Store.Read().Operations);Assert.Equal(0,f.Preflight.Calls);
    }
    [Fact] public async Task Unsupported_old_worker_is_rejected_durably_without_loading_case_or_starting_worker()
    {
        using var f=new Fixture();f.Worker.Supported=false;var request=Request();var receipt=await f.Controller.StartAsync(request,Capability);Assert.Equal("Rejected",receipt["Status"]!.GetValue<string>());Assert.Null((await f.Status()).Current);Assert.Equal(0,f.Preflight.Calls);Assert.Equal(0,f.Worker.Starts);Assert.Equal(CanonicalJson.Hash(receipt),CanonicalJson.Hash(await f.Controller.StartAsync(request,Capability)));
    }
    [Fact] public async Task Validation_failure_is_rejected_with_no_pseudorun_and_stable_redelivery()
    {
        using var f=new Fixture();f.Preflight.Throw=true;var request=Request();var reply=await f.Controller.StartAsync(request,Capability);Assert.Equal("Rejected",reply["Status"]!.GetValue<string>());Assert.Null((await f.Status()).Current);Assert.Equal(0,(await f.Status()).LastGeneration);Assert.Equal(0,f.Worker.Starts);await f.Controller.StartAsync(request,Capability);Assert.Equal(1,f.Preflight.Calls);
    }
    [Fact] public async Task Stop_during_preparation_joins_the_inflight_task_and_remains_Stopped_without_starting_a_worker()
    {
        using var f=new Fixture();f.Worker.BlockPreparation=true;var accepted=await f.Accept();var advance=f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,Capability);await f.Worker.PreparationEntered.Task;
        var current=(await f.Status()).Current!;var stopRequest=Mutation(current);var stop=await f.Controller.StopAsync(stopRequest,Capability);await advance;
        var stopped=(await f.Status()).Current!;Assert.True(stopped.Outcome==ControlOutcome.Stopped,JsonSerializer.Serialize(stopped));Assert.Equal(ControlWorkerState.NotCreated,stopped.Worker);Assert.Equal(0,f.Worker.Starts);Assert.True(f.Worker.PreparationExited);Assert.Equal(1,f.Worker.Drains);Assert.Equal(CanonicalJson.Hash(stop),CanonicalJson.Hash(await f.Controller.StopAsync(stopRequest,Capability)));
    }
    [Fact] public async Task Normal_EOF_records_one_original_terminal_and_new_Start_has_fresh_generation_and_identity()
    {
        using var f=new Fixture();var running=await f.Run();await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);var first=await f.Status();Assert.Equal(ControlOutcome.Passed,first.Current!.Outcome);Assert.Single(first.Terminals!);
        var accepted=await f.Controller.StartAsync(Request(first.Current.Revision),Capability);var second=(await f.Status()).Current!;Assert.NotEqual(running.RunId,second.RunId);Assert.Equal(running.Generation+1,second.Generation);Assert.Equal(ControlWorkerState.NotCreated,second.Worker);Assert.Null(second.WorkerIdentity);Assert.Single((await f.Status()).Terminals!);
    }
    [Fact] public async Task Stop_before_terminal_wins_EOF_but_mandatory_failure_before_commit_remains_Failed()
    {
        foreach(var fail in new[]{false,true})
        {
            using var f=new Fixture();var running=await f.Run();f.Worker.BlockDrain=true;var eof=f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);await f.Worker.DrainEntered.Task;
            await f.Controller.StopAsync(Mutation((await f.Status()).Current!),Capability);
            if(fail)await f.Controller.ReportFailureAsync(running.RunId,running.Generation,ControlCloseReason.NoProgressTimeout,"Typed no-progress watchdog",Capability);
            f.Worker.DrainRelease.TrySetResult();await eof;Assert.Equal(fail?ControlOutcome.Failed:ControlOutcome.Stopped,(await f.Status()).Current!.Outcome);Assert.Single((await f.Status()).Terminals!);
        }
    }
    [Theory][InlineData(false)][InlineData(true)]public async Task Future_accepted_response_remains_pending_even_when_joined(bool stop)
    {
        using var f=new Fixture();var running=await f.Run();f.Worker.Pending=[new("accepted-order","original-broker-42",Cut.AddMinutes(3),"Pending",Hash)];
        if(stop)await f.Controller.StopAsync(Mutation(running),Capability);else await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);
        var final=(await f.Status()).Current!;Assert.Equal(stop?ControlOutcome.Stopped:ControlOutcome.Failed,final.Outcome);Assert.Equal(ControlWorkerState.Joined,final.Worker);Assert.Equal(ControlReconciliation.Incomplete,final.Reconciliation);Assert.Single(final.PendingObligations!);Assert.Equal(Cut.AddMinutes(1),final.FinalCut!.BusinessUtc);
        await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.StartAsync(Request(final.Revision),Capability));await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.ResetAsync(Mutation(final),Capability));
    }
    [Fact] public async Task Cleanup_cannot_advance_the_cut_or_discharge_a_later_response()
    {
        using var f=new Fixture();var running=await f.Run();f.Worker.AdvanceDrainCut=true;await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);
        var failed=(await f.Status()).Current!;Assert.Equal(ControlOutcome.Failed,failed.Outcome);Assert.Equal(ControlWorkerState.Unjoined,failed.Worker);Assert.True(failed.AdmissionClosed);Assert.Equal(Cut.AddMinutes(1),failed.FinalCut!.BusinessUtc);Assert.NotNull(failed.AdmissionFenceEvidenceSha256);
    }
    [Theory][InlineData(false)][InlineData(true)]public async Task Only_original_completion_already_due_at_cut_may_discharge_an_obligation(bool later)
    {
        using var f=new Fixture();var running=await f.Run();f.Worker.Pending=[new("accepted-order","broker42",Cut.AddSeconds(later?120:30),"Pending",Hash)];f.Worker.Completed=[new("accepted-order",Cut.AddMinutes(1),"NormalFill.v1",Hash)];
        await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);Assert.Equal(later?ControlOutcome.Failed:ControlOutcome.Passed,(await f.Status()).Current!.Outcome);
    }
    [Fact] public async Task Controller_takeover_fences_old_owner_and_joins_same_worker_without_new_trading_Start()
    {
        using var f=new Fixture();var running=await f.Run();var firstEpoch=f.Lease.Epoch;f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),firstEpoch);var recovered=f.NewController();
        await Assert.ThrowsAsync<ControlStoreException>(()=>f.Controller.StopAsync(Mutation(running),Capability));await recovered.RecoverAsync(Mutation(running),Capability);var status=await recovered.ReadStatusAsync(Capability);
        Assert.Equal(running.RunId,status.Current!.RunId);Assert.Equal(running.Generation,status.Current.Generation);Assert.Equal(firstEpoch+1,status.Current.OwnerEpoch);Assert.NotEqual(status.Current.Generation,status.Current.OwnerEpoch);Assert.Equal(1,f.Worker.Starts);Assert.Equal(1,f.Worker.Preparations);Assert.Equal(1,f.Worker.Recoveries);Assert.Equal(ControlWorkerState.Joined,status.Current.Worker);Assert.Equal(ControlOutcome.Failed,status.Current.Outcome);
    }
    [Fact] public async Task Same_pid_with_wrong_process_start_or_resource_identity_cannot_be_recovered()
    {
        using var f=new Fixture();var running=await f.Run();f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),f.Store.Read().Epoch);var controller=f.NewController();f.Worker.BadRecovery=true;await controller.RecoverAsync(Mutation(running),Capability);var failed=(await controller.ReadStatusAsync(Capability)).Current!;Assert.Equal(ControlWorkerState.Unjoined,failed.Worker);Assert.False(failed.AdmissionClosed);Assert.Equal(1,f.Worker.Starts);Assert.Equal(0,f.Worker.Drains);
    }
    [Fact] public async Task Terminal_is_immutable_and_late_evidence_appends_invalidation_and_blocks_reset()
    {
        using var f=new Fixture();var running=await f.Run();await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);var state=await f.Status();var terminal=state.Terminals!.Single();
        await f.Controller.AppendLateEvidenceInvalidationAsync(running.RunId,running.Generation,Hash,"Contradictory original financial evidence",Capability);var changed=await f.Status();Assert.Equal(terminal,changed.Terminals!.Single());Assert.Equal(ControlOutcome.Passed,changed.Current!.Outcome);Assert.Single(changed.Invalidations!);await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.ResetAsync(Mutation(changed.Current),Capability));
    }
    [Fact] public async Task Foreign_EOF_is_rejected_and_terminal_Stop_is_noop_without_another_join()
    {
        using var f=new Fixture();var running=await f.Run();await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity! with{WorkerToken=Guid.NewGuid()},Capability));Assert.Equal(0,f.Worker.Closes);
        await f.Controller.StopAsync(Mutation(running),Capability);var final=(await f.Status()).Current!;var noOp=await f.Controller.StopAsync(Mutation(final) with{ExpectedRevision=1},Capability);Assert.Equal("Terminal",noOp["Status"]!.GetValue<string>());Assert.Equal(1,f.Worker.Drains);
    }
    [Theory][InlineData("close")][InlineData("drain")]public async Task Ignored_cleanup_cancellation_is_physically_bounded_and_never_means_joined(string effect)
    {
        using var f=new Fixture(options:new(TimeSpan.FromSeconds(2),TimeSpan.FromMilliseconds(150)));var running=await f.Run();f.Worker.IgnoreCloseCancellation=effect=="close";f.Worker.IgnoreDrainCancellation=effect=="drain";
        var elapsed=System.Diagnostics.Stopwatch.StartNew();await f.Controller.StopAsync(Mutation(running),Capability);Assert.True(elapsed.Elapsed<TimeSpan.FromSeconds(3));var final=(await f.Status()).Current!;Assert.Equal(ControlOutcome.Failed,final.Outcome);Assert.Equal(ControlWorkerState.Unjoined,final.Worker);Assert.Contains((await f.Status()).Effects!,row=>row.Status=="Pending");await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.ResetAsync(Mutation(final),Capability));
        f.Worker.CloseRelease.TrySetResult();f.Worker.DrainRelease.TrySetResult();await Settled(f);Assert.Equal(ControlOutcome.Failed,(await f.Status()).Current!.Outcome);Assert.Single((await f.Status()).Terminals!);
    }
    [Fact] public async Task Late_Start_identity_after_timeout_is_retained_and_same_attempt_recovery_waits_actual_creation_task()
    {
        using var f=new Fixture(options:new(TimeSpan.FromMilliseconds(250),TimeSpan.FromMilliseconds(120)));f.Worker.IgnoreStartCancellation=true;var accepted=await f.Accept();await f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,Capability);var original=(await f.Status()).Terminals!.Single();Assert.Equal(ControlWorkerState.Unjoined,original.Worker);
        await f.Controller.RecoverAsync(Mutation((await f.Status()).Current!),Capability);Assert.False((await f.Status()).RecoveryResolutions!.Last().Joined);Assert.Equal(0,f.Worker.Starts);
        f.Worker.StartRelease.TrySetResult();await Settled(f);Assert.Equal(1,f.Worker.Starts);Assert.Single((await f.Status()).LateWorkers!);
        await f.Controller.RecoverAsync(Mutation((await f.Status()).Current!),Capability);var recovered=await f.Status();Assert.True(recovered.RecoveryResolutions!.Last().Joined);Assert.Equal(original,recovered.Terminals!.Single());Assert.Equal(1,f.Worker.Starts);Assert.Equal(ControlOutcome.Failed,recovered.Current!.Outcome);
    }
    [Fact] public async Task Ignored_Prepare_timeout_retains_pending_effect_without_worker_creation_or_trading_resume()
    {
        using var f=new Fixture(options:new(TimeSpan.FromMilliseconds(180),TimeSpan.FromMilliseconds(100)));f.Worker.IgnorePreparationCancellation=true;var accepted=await f.Accept();await f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,Capability);Assert.Equal(ControlWorkerState.Unjoined,(await f.Status()).Current!.Worker);Assert.Equal(0,f.Worker.Starts);Assert.Contains((await f.Status()).Effects!,effect=>effect.Kind=="Prepare"&&effect.Status=="Pending");f.Worker.PreparationRelease.TrySetResult();await Settled(f);Assert.Equal(ControlOutcome.Failed,(await f.Status()).Current!.Outcome);
    }
    [Fact] public async Task Failed_launch_with_verified_no_child_remains_NotCreated_rather_than_Joined()
    {
        using var f=new Fixture();f.Worker.ThrowBeforeStart=true;var accepted=await f.Accept();await f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,Capability);var final=(await f.Status()).Current!;Assert.Equal(ControlOutcome.Failed,final.Outcome);Assert.Equal(ControlWorkerState.NotCreated,final.Worker);Assert.Null(final.WorkerIdentity);Assert.Equal(0,f.Worker.Starts);
    }
    [Fact] public async Task Drain_cannot_mutate_the_controllers_original_pending_obligation_snapshot()
    {
        using var f=new Fixture();var running=await f.Run();f.Worker.Pending=[new("original-operation","broker-original",Cut.AddMinutes(3),"Pending",Hash)];f.Worker.MutateCloseReceipt=true;await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);var final=(await f.Status()).Current!;Assert.Equal(ControlOutcome.Failed,final.Outcome);Assert.Equal("original-operation",final.PendingObligations!.Single().OperationId);Assert.Equal(Cut.AddMinutes(3),final.PendingObligations.Single().ResponseDueUtc);
    }
    [Fact] public async Task Reset_crash_after_effect_never_repeats_effect_and_requires_explicit_closure_resolution()
    {
        using var f=new Fixture();var running=await f.Run();await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);var terminal=(await f.Status()).Terminals!.Single();var request=Mutation((await f.Status()).Current!);f.Worker.ThrowAfterReset=true;
        await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.ResetAsync(request,Capability));var retry=await f.Controller.ResetAsync(request,Capability);Assert.Equal("Resetting",retry["Status"]!.GetValue<string>());Assert.Equal(1,f.Worker.Resets);Assert.NotNull((await f.Status()).ActiveReset);Assert.Equal(request.OperationId,f.Worker.LastResetOperation);
        var priorRevision=(await f.Status()).Current!.Revision;await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.StartAsync(Request(priorRevision),Capability));f.Worker.ThrowAfterReset=false;await f.Controller.RecoverAsync(Mutation((await f.Status()).Current!),Capability);Assert.Null((await f.Status()).ActiveReset);Assert.Equal(terminal,(await f.Status()).Terminals!.Single());Assert.Equal(1,f.Worker.Resets);
    }
    [Fact] public async Task Original_unjoined_terminal_can_gain_new_epoch_closure_without_rewriting_its_original()
    {
        using var f=new Fixture();var running=await f.Run();f.Worker.AdvanceDrainCut=true;await f.Controller.ReportEndOfFileAsync(running.RunId,running.Generation,running.WorkerIdentity!,Capability);var terminal=(await f.Status()).Terminals!.Single();f.Worker.AdvanceDrainCut=false;f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),f.Store.Read().Epoch);var controller=f.NewController();
        await controller.RecoverAsync(Mutation((await controller.ReadStatusAsync(Capability)).Current!),Capability);var status=await controller.ReadStatusAsync(Capability);Assert.Equal(terminal,status.Terminals!.Single());Assert.True(status.RecoveryResolutions!.Last().Joined);Assert.Equal(1,f.Worker.Starts);
        await controller.ResetAsync(Mutation(status.Current!),Capability);Assert.Equal(f.Lease.Epoch,f.Worker.LastResetEpoch);
    }
    [Fact] public async Task Actuator_rechecks_exact_epoch_after_await_and_cannot_create_an_old_owner_worker()
    {
        using var f=new Fixture();f.Worker.StrictFence=true;f.Worker.IgnoreStartCancellation=true;var accepted=await f.Accept();var advance=f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,Capability);
        using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3)))while(!(await f.Status()).Effects!.Any(effect=>effect.Kind=="Start"&&effect.Status=="Pending"))await Task.Delay(5,deadline.Token);
        f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),f.Store.Read().Epoch);var replacement=f.NewController();f.Worker.StartRelease.TrySetResult();await Assert.ThrowsAsync<ControlStoreException>(()=>advance);Assert.Equal(0,f.Worker.Starts);
        await replacement.RecoverAsync(Mutation((await replacement.ReadStatusAsync(Capability)).Current!),Capability);var recovered=await replacement.ReadStatusAsync(Capability);Assert.Equal(0,f.Worker.Starts);Assert.Equal(ControlOutcome.Failed,recovered.Current!.Outcome);Assert.Equal(ControlWorkerState.NotCreated,recovered.Current.Worker);Assert.DoesNotContain(recovered.Effects!,effect=>effect.Status=="Pending");Assert.Equal(accepted.Generation,recovered.Current.Generation);
    }
    [Fact] public async Task Validation_phase_cleanup_and_progress_deadlines_keep_distinct_typed_diagnostics()
    {
        using(var f=new Fixture(options:new(TimeSpan.FromMilliseconds(100),TimeSpan.FromMilliseconds(80))))
        {f.Preflight.IgnoreCancellation=true;var rejected=await f.Controller.StartAsync(Request(),Capability);Assert.Equal("CONTROL.VALIDATION_TIMEOUT",rejected["Code"]!.GetValue<string>());Assert.Equal(504,rejected["HttpStatus"]!.GetValue<int>());Assert.Null((await f.Status()).Current);f.Preflight.Release.TrySetResult();}
        using(var f=new Fixture(options:new(TimeSpan.FromMilliseconds(150),TimeSpan.FromMilliseconds(80))))
        {f.Worker.IgnorePreparationCancellation=true;var accepted=await f.Accept();await f.Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,Capability);var failed=await f.Status();Assert.Equal("CONTROL.PHASE_TIMEOUT",failed.Current!.FailureCode);Assert.Equal("Preparing",failed.Current.FailurePhase);Assert.Contains(failed.Journal!,entry=>entry.Kind=="CleanupFailureDiagnostic"&&entry.Detail.Contains("CONTROL.CLEANUP_TIMEOUT",StringComparison.Ordinal));f.Worker.PreparationRelease.TrySetResult();await Settled(f);}
        foreach(var (reason,code) in new[]{(ControlCloseReason.OverallTimeout,"CONTROL.OVERALL_TIMEOUT"),(ControlCloseReason.NoProgressTimeout,"CONTROL.NO_PROGRESS_TIMEOUT")})
        {using var f=new Fixture();var running=await f.Run();await f.Controller.ReportFailureAsync(running.RunId,running.Generation,reason,"Physical watchdog elapsed; original watermark retained.",Capability);Assert.Equal(code,(await f.Status()).Current!.FailureCode);Assert.Equal(Cut.AddMinutes(1),(await f.Status()).Current!.FinalCut!.BusinessUtc);}
    }
    static async Task Settled(Fixture f)
    {using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));while((await f.Status()).Effects?.Any(effect=>effect.Status=="Pending")==true)await Task.Delay(5,deadline.Token);}
    static StartControlRequest Request(long revision=0)=>new(Guid.NewGuid(),revision,new JsonObject{["schemaVersion"]=2,["caseSha256"]=Hash});
    static MutateControlRequest Mutation(ControlAttempt value)=>new(Guid.NewGuid(),value.RunId,value.Generation,value.Revision);
    sealed class Fixture:IDisposable
    {
        readonly string root=Path.Combine(Path.GetTempPath(),"ifm-w03-controller-fixture-"+Guid.NewGuid().ToString("N"));readonly CaseControllerOptions controllerOptions;public VersionedControlStore Store{get;}public ControlStoreOwnerLease Lease{get;set;}public readonly FakePreflight Preflight=new();public readonly FakeWorker Worker=new();public CaseController Controller{get;}
        public Fixture(bool complete=true,CaseControllerOptions? options=null)
        {
            controllerOptions=options??new(TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(2));
            var inventory=complete?LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="isolated-control-fixture",coverage="Complete",exportRevision="fixture1",sourceSchemaSha256=Hash,sourceSnapshotSha256=Hash,writerAdmissionClosed=true,operations=Array.Empty<object>()})):LegacyControlInventory.Incomplete("isolated-control-fixture");
            Store=VersionedControlStore.Open(root,inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);Controller=NewController();
        }
        public CaseController NewController(){Worker.RequireOwner=()=>Store.RequireCurrent(Lease);var fence=new ControllerEffectFence(Store,Lease);Worker.EffectFence=fence.Require;return new(Store,Lease,Preflight,Worker,new AllowCapability(),controllerOptions);}
        public Task<CaseControlState> Status()=>Controller.ReadStatusAsync(Capability);
        public async Task<ControlAttempt> Accept(){await Controller.StartAsync(Request(),Capability);return (await Status()).Current!;}
        public async Task<ControlAttempt> Run(){var accepted=await Accept();await Controller.AdvanceAsync(accepted.RunId,accepted.Generation,accepted.Revision,Capability);return (await Status()).Current!;}
        public void Dispose(){Lease.Dispose();Directory.Delete(root,true);}
    }
    sealed class AllowCapability:ICaseControlAuthorization
    {public ValueTask AuthorizeAsync(string capability,ControlPermission permission,CancellationToken token){if(capability!=Capability)throw new CaseControlException(401,"CONTROL.UNAUTHORIZED","Missing scoped capability.");return ValueTask.CompletedTask;}}
    sealed class FakePreflight:ICaseControlPreflight
    {public int Calls;public bool Throw,IgnoreCancellation;public readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);public async Task<QualifiedControlCase> VerifyAsync(JsonObject input,CancellationToken token){Calls++;if(IgnoreCancellation)await Release.Task;if(Throw)throw new InvalidDataException("Controlled unavailable sources");return new QualifiedControlCase(Hash,Hash,Cut,Cut.AddHours(1));}}
    sealed class FakeWorker:ICaseControlWorkerBoundary
    {
        public bool Supported=true;public bool SupportsEpochFenceAndFinalCut=>Supported;public Action RequireOwner=()=>{};public int Preparations,Starts,Closes,Drains,Recoveries,Resets;public bool BlockPreparation,PreparationExited,BlockDrain,AdvanceDrainCut,BadRecovery,IgnorePreparationCancellation,IgnoreStartCancellation,IgnoreCloseCancellation,IgnoreDrainCancellation,ThrowAfterReset,ThrowBeforeStart,MutateCloseReceipt;public Guid? LastResetOperation;public long LastResetEpoch;
        public readonly TaskCompletionSource PreparationEntered=new(TaskCreationOptions.RunContinuationsAsynchronously),DrainEntered=new(TaskCreationOptions.RunContinuationsAsynchronously),DrainRelease=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource PreparationRelease=new(TaskCreationOptions.RunContinuationsAsynchronously),StartRelease=new(TaskCreationOptions.RunContinuationsAsynchronously),CloseRelease=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ControlledWorkerIdentity? Identity;public ControlPendingObligation[] Pending=[];public ControlEstablishedTerminal[] Completed=[];
        public bool StrictFence;public Action<ControlAttemptAddress,string> EffectFence=(_,_)=>{};void Require(ControlAttemptAddress address,string kind){RequireOwner();if(StrictFence)EffectFence(address,kind);}
        public async Task PrepareAsync(ControlAttemptAddress attempt,JsonObject input,CancellationToken token){Require(attempt,"Prepare");Preparations++;PreparationEntered.TrySetResult();try{if(IgnorePreparationCancellation)await PreparationRelease.Task;else if(BlockPreparation)await Task.Delay(Timeout.Infinite,token);Require(attempt,"Prepare");}finally{PreparationExited=true;}}
        public async Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress attempt,CancellationToken token){Require(attempt,"Start");if(ThrowBeforeStart)throw new IOException("Controlled launch failure before process creation.");if(IgnoreStartCancellation)await StartRelease.Task;else token.ThrowIfCancellationRequested();Require(attempt,"Start");Starts++;Identity=new(Guid.NewGuid(),12345,Cut,Hash,"CaseWorkerEpochFence.v2");return Identity;}
        public async Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? expected,ControlCloseReason reason,CancellationToken token){Require(attempt,"CloseAdmission");Closes++;if(IgnoreCloseCancellation)await CloseRelease.Task;Require(attempt,"CloseAdmission");return new WorkerCloseReceipt(true,true,Identity,Identity is null?null:new(Cut.AddMinutes(1),10,5,"native:10"),Pending,Hash);}
        public async Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress attempt,WorkerCloseReceipt closed,CancellationToken token){Require(attempt,"DrainAndJoin");Drains++;DrainEntered.TrySetResult();if(MutateCloseReceipt){closed.PendingObligations[0]=new("fabricated-operation","broker-fake",Cut.AddSeconds(30),"Pending",Hash);Completed=[new("fabricated-operation",Cut.AddMinutes(1),"NormalFill.v1",Hash)];}if(IgnoreDrainCancellation)await DrainRelease.Task;else if(BlockDrain)await DrainRelease.Task.WaitAsync(token);Require(attempt,"DrainAndJoin");return new(true,AdvanceDrainCut?closed.FinalCut! with{BusinessUtc=Cut.AddMinutes(2)}:closed.FinalCut,Identity is null?ControlReconciliation.NotRequired:ControlReconciliation.Complete,true,false,[],Hash,Completed);}
        public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? expected,CancellationToken token){Require(attempt,"AuthenticateExisting");Recoveries++;return Task.FromResult(new WorkerRecoveryReceipt(!BadRecovery,true,BadRecovery?Identity! with{ProcessStartedAtUtc=Cut.AddSeconds(1)}:Identity,Hash));}
        public Task ResetFreshAsync(ControlAttemptAddress attempt,CancellationToken token){Require(attempt,"ResetFresh");Resets++;LastResetOperation=attempt.EffectOperationId;LastResetEpoch=attempt.OwnerEpoch;if(ThrowAfterReset)throw new IOException("Controlled crash after owned reset effect.");return Task.CompletedTask;}
    }
}




