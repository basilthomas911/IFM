using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;

namespace TomasAI.IFM.Application.Backtesting.CaseControl;

/// <summary>Version-two surviving control coordinator. Mutations are durable and epoch fenced; no worker is resumed as new trading.</summary>
public sealed class CaseController
{
    public const string FingerprintAlgorithm="IFM.Backtesting.SubmittedRequest.v2";
    readonly VersionedControlStore store;readonly ControlStoreOwnerLease owner;readonly ICaseControlPreflight preflight;readonly ICaseControlWorkerBoundary worker;readonly ICaseControlAuthorization authorization;
    readonly CaseControllerOptions options;readonly TimeProvider physical;readonly SemaphoreSlim serial=new(1,1);readonly IControlSupervision? supervision;
    readonly Dictionary<Guid,CancellationTokenSource> preparations=new();
    readonly Dictionary<Guid,TaskCompletionSource> preparationJoined=new();
    readonly Dictionary<Guid,(Guid RunId,Task Physical,TaskCompletionSource Retained)> physicalEffects=new();
    static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    public long OwnerEpoch=>owner.Epoch;public Guid ControllerId=>owner.ControllerId;
    public CaseController(VersionedControlStore store,ControlStoreOwnerLease owner,ICaseControlPreflight preflight,ICaseControlWorkerBoundary worker,ICaseControlAuthorization authorization,CaseControllerOptions? options=null,TimeProvider? physicalClock=null,IControlSupervision? supervision=null)
    {
        this.store=store;this.owner=owner;this.preflight=preflight;this.worker=worker;this.authorization=authorization;this.options=options??CaseControllerOptions.Default;physical=physicalClock??TimeProvider.System;this.supervision=supervision;
        if(this.options.PhaseTimeout<=TimeSpan.Zero||this.options.PhaseTimeout>TimeSpan.FromDays(1)||this.options.CleanupTimeout<=TimeSpan.Zero||this.options.CleanupTimeout>TimeSpan.FromMinutes(5)||this.options.MaximumJournalEntries is <32 or >65536||this.options.MaximumTerminalAttempts is <1 or >4096)throw new ArgumentException("Finite control budgets and cleanup reserve required.");
    }
    public async Task<CaseControlState> ReadStatusAsync(string capability,CancellationToken token=default)
    {await authorization.AuthorizeAsync(capability,ControlPermission.Read,token);await serial.WaitAsync(token);try{return State(store.Read());}finally{serial.Release();}}
    public async Task<JsonObject> StartAsync(StartControlRequest request,string capability,CancellationToken token=default)
    {
        await authorization.AuthorizeAsync(capability,ControlPermission.Start,token);if(request.OperationId==Guid.Empty||request.ExpectedRevision<0||request.SubmittedInputs is null)Fail(400,"CONTROL.INVALID_INPUT","A scoped operation, expected revision and submitted inputs are required.");
        var validationEntry=physical.GetUtcNow();
        var input=(JsonObject)request.SubmittedInputs.DeepClone();var fingerprint=CanonicalJson.Hash(input);ControlBudget? validationBudget=null;
        await serial.WaitAsync(token);try
        {
            store.RequireCurrent(owner);StoredOperationReceipt? duplicate;
            try{duplicate=store.FindOperation(request.OperationId,FingerprintAlgorithm,fingerprint);if(duplicate is not null)return duplicate.ReadReply();store.RequireFreshStartAllowed();}
            catch(ControlStoreException rejected)
            {
                var rejectedSnapshot=store.Read();var rejectedState=State(rejectedSnapshot);Commit(rejectedSnapshot,Journal(rejectedState,"StartRejectedBeforeAcceptance",null,$"Operation={request.OperationId:N}; SubmittedSha256={fingerprint}; {rejected.Code}"));throw;
            }
            var snapshot=store.Read();var state=State(snapshot);RequireRevision(state.Current,request.ExpectedRevision);
            if(state.Current is {Phase:not ControlPhase.Terminal})Fail(409,"CONTROL.ACTIVE_ATTEMPT","One attempt already owns admission.");
            if(state.Current is {} prior&&!SafeToReplace(prior,state))Fail(409,"CONTROL.PREDECESSOR_UNSAFE","Unjoined, pending or unpreserved state blocks a new Start/reset.");
            if(state.Current is {} priorAttempt&&(state.Invalidations??[]).Any(row=>row.RunId==priorAttempt.RunId&&row.Generation==priorAttempt.Generation))Fail(409,"CONTROL.PREDECESSOR_INVALIDATED","Contradictory material evidence requires explicit reviewed resolution before destructive initialization.");
            if((state.Journal?.Length??0)>options.MaximumJournalEntries-16||(state.Terminals?.Length??0)>=options.MaximumTerminalAttempts)Fail(503,"CONTROL.RETENTION_LIMIT","Preserved control evidence reached its bounded retention capacity.");
            QualifiedControlCase qualified;
            try
            {
                if(!worker.SupportsEpochFenceAndFinalCut)Fail(503,"CONTROL.WORKER_PROTOCOL_UNSUPPORTED","The selected worker cannot authenticate controller epochs and final-cut fencing; trading launch is blocked.");
                validationBudget=supervision?.BeginValidation(request.OperationId,fingerprint,input,validationEntry);
                using var budget=CancellationTokenSource.CreateLinkedTokenSource(token,validationBudget?.Owner.AdmissionToken??CancellationToken.None);budget.CancelAfter(options.PhaseTimeout);
                try
                {
                    var verification=validationBudget is null?preflight.VerifyAsync((JsonObject)input.DeepClone(),budget.Token):validationBudget.ValidateOnce(ct=>preflight.VerifyAsync((JsonObject)input.DeepClone(),ct));
                    qualified=await verification.WaitAsync(budget.Token);
                    validationBudget?.Owner.RequireAdmission();validationBudget?.Owner.ObserveProgress("QualifiedCaseValidation",1);
                }
                catch(OperationCanceledException)when(budget.IsCancellationRequested&&!token.IsCancellationRequested){throw new CaseControlException(504,validationBudget?.Snapshot().Failure?.Code??"CONTROL.VALIDATION_TIMEOUT","Qualified-case validation exceeded its original physical budget; no attempt or worker was created.");}
                if(!Hash(qualified.ResolvedCaseSha256)||!Hash(qualified.QualificationSha256)||qualified.AdmissionUtc.Offset!=TimeSpan.Zero||qualified.BusinessEndExclusiveUtc.Offset!=TimeSpan.Zero||qualified.AdmissionUtc>=qualified.BusinessEndExclusiveUtc)Fail(400,"CONTROL.QUALIFICATION_INVALID","Exact resolved identity and a qualified half-open interval are required.");
            }
            catch(Exception error)when(error is not OperationCanceledException||!token.IsCancellationRequested)
            {
                var rejected=Reply("Rejected",error is CaseControlException control?control.Code:error is SupervisionException supervisionError?supervisionError.Code:"CONTROL.VALIDATION_FAILED",null,Safe(error.Message),error is CaseControlException typed?typed.Status:error is SupervisionException?504:422);
                var next=Journal(state,"StartRejected",null,Safe(error.Message));Commit(snapshot,next,new(request.OperationId,FingerprintAlgorithm,fingerprint,rejected.ToJsonString(Json)));return rejected;
            }
            store.RequireCurrent(owner);snapshot=store.Read();state=State(snapshot);RequireRevision(state.Current,request.ExpectedRevision);
            var generation=checked(state.LastGeneration+1);if(validationBudget?.Identity.Generation is{} reservedGeneration&&reservedGeneration!=generation)throw new SupervisionException("SUPERVISION.RESERVED_GENERATION_CHANGED");var accepted=new ControlAttempt(validationBudget?.Identity.RunId??Guid.NewGuid(),generation,request.OperationId,fingerprint,qualified.ResolvedCaseSha256,qualified.QualificationSha256,1,owner.Epoch,ControlPhase.Accepted,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,physical.GetUtcNow(),qualified.AdmissionUtc,qualified.BusinessEndExclusiveUtc,input);
            if(validationBudget is not null)supervision!.BindRun(validationBudget,accepted.RunId,accepted.Generation);
            var updated=Journal(state with{LastGeneration=generation,Current=accepted},"StartAccepted",accepted,"Durable acceptance precedes fresh initialization; runtime bindings are not request fingerprint inputs.");
            var receipt=Reply("Accepted","CONTROL.START_ACCEPTED",accepted,null,202);Commit(snapshot,updated,new(request.OperationId,FingerprintAlgorithm,fingerprint,receipt.ToJsonString(Json)));return receipt;
        }
        finally{try{validationBudget?.Retain();}finally{serial.Release();}}
    }
    /// <summary>Explicit host-owned scheduling step after accepted Start. A retry cannot repeat worker creation.</summary>
    public async Task<JsonObject> AdvanceAsync(Guid runId,long generation,long expectedRevision,string capability,CancellationToken token=default)
    {
        await authorization.AuthorizeAsync(capability,ControlPermission.Start,token);ControlAttempt attempt;CancellationTokenSource preparation;
        await serial.WaitAsync(token);try
        {
            store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);attempt=RequireAttempt(state,runId,generation);RequireRevision(attempt,expectedRevision);
            if(attempt.OwnerEpoch!=owner.Epoch)Fail(409,"CONTROL.RECOVERY_REQUIRED","A replacement controller must reconcile/join the same attempt; it cannot resume trading preparation.");
            if(attempt.Phase!=ControlPhase.Accepted)return Reply("NoOp","CONTROL.ALREADY_ADVANCED",attempt,null);
            attempt=attempt with{Phase=ControlPhase.Preparing,Revision=attempt.Revision+1,OwnerEpoch=owner.Epoch};Commit(snapshot,Journal(state with{Current=attempt},"PreparationStarted",attempt,"Fresh run-owned initialization only; no preserved trading state is initialization."));
            var attemptBudget=supervision?.Find(runId,generation);
            preparation=CancellationTokenSource.CreateLinkedTokenSource(token,attemptBudget?.Owner.AdmissionToken??CancellationToken.None);preparation.CancelAfter(options.PhaseTimeout);preparations.Add(runId,preparation);preparationJoined.Add(runId,new(TaskCreationOptions.RunContinuationsAsynchronously));
        }
        finally{serial.Release();}
        try
        {
            supervision?.Find(runId,generation)?.Owner.EnterPhase("PreparationAndStartup");
            await RunEffectAsync(Address(attempt),"Prepare",async()=>{await worker.PrepareAsync(Address(attempt),(JsonObject)attempt.SubmittedInputs.DeepClone(),preparation.Token);return true;},preparation.Token);
            supervision?.Find(runId,generation)?.Owner.ObserveProgress("OwnedPreparation",1);
            await serial.WaitAsync(CancellationToken.None);try
            {
                store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);attempt=RequireAttempt(state,runId,generation);
                if(attempt.Phase!=ControlPhase.Preparing)return Reply("NoOp","CONTROL.PREPARATION_FENCED",attempt,null);
                attempt=attempt with{Phase=ControlPhase.Launching,Worker=ControlWorkerState.Prepared,Revision=attempt.Revision+1};Commit(snapshot,Journal(state with{Current=attempt},"WorkerLaunchIntent",attempt,"One immutable launch intent; recovery authenticates this attempt and never repeats Start."));
            }
            finally{serial.Release();}
            var created=await RunEffectAsync(Address(attempt),"Start",()=>worker.StartAsync(Address(attempt),preparation.Token),preparation.Token);RequireWorker(created);
            await serial.WaitAsync(CancellationToken.None);try
            {
                store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);attempt=RequireAttempt(state,runId,generation);
                if(attempt.Phase!=ControlPhase.Launching)
                {
                    if(attempt.Phase!=ControlPhase.Terminal){attempt=attempt with{WorkerIdentity=created,Worker=ControlWorkerState.Running,Revision=attempt.Revision+1};Commit(snapshot,Journal(state with{Current=attempt},"LateWorkerIdentityRetained",attempt,"No late worker identity can be discarded during finalization."));}
                    else
                    {
                        var evidence=CanonicalJson.Hash(JsonSerializer.SerializeToNode(created,Json));var late=new ControlLateWorkerIdentity(attempt.RunId,attempt.Generation,owner.Epoch,attempt.TerminalEvidenceSha256!,created,evidence);
                        var updated=state with{LateWorkers=[..state.LateWorkers??[],late]};
                        if(attempt.Outcome!=ControlOutcome.Failed)updated=updated with{Invalidations=[..state.Invalidations??[],new(attempt.RunId,attempt.Generation,evidence,"A worker appeared after original terminal commitment; original terminal preserved and qualification invalidated.",physical.GetUtcNow())]};
                        Commit(snapshot,Journal(updated,"LateWorkerIdentityAfterTerminal",attempt,"Exact process/start/resource identity appended without rewriting the original terminal; recovery may join only this attempt."));
                    }
                    return Reply("NoOp","CONTROL.LATE_WORKER_FENCED",attempt,null);
                }
                attempt=attempt with{Phase=ControlPhase.Running,Worker=ControlWorkerState.Running,WorkerIdentity=created,AdmissionClosed=false,Reconciliation=ControlReconciliation.Pending,Revision=attempt.Revision+1};Commit(snapshot,Journal(state with{Current=attempt},"WorkerRunning",attempt,"Authenticated exact-attempt worker; admission remains epoch fenced."));
                var runningBudget=supervision?.Find(runId,generation);runningBudget?.Owner.EnterPhase("Replay");runningBudget?.Owner.ObserveProgress("WorkerReady",1);
                return Reply("Running","CONTROL.WORKER_RUNNING",attempt,null);
            }
            finally{serial.Release();}
        }
        catch(Exception error)
        {
            bool stopped;await serial.WaitAsync(CancellationToken.None);try{stopped=(error is OperationCanceledException||error is CaseControlException{Code:"CONTROL.EFFECT_ADMISSION_CLOSED"})&&State(store.Read()).Current?.UserStopRequested==true;}finally{serial.Release();}
            var deadline=error is OperationCanceledException&&!token.IsCancellationRequested&&preparation.IsCancellationRequested&&!stopped;
            var supervisedFailure=supervision?.Find(runId,generation)?.Snapshot().Failure;
            var reason=stopped?ControlCloseReason.UserStop:supervisedFailure?.Code.Contains("NO_PROGRESS",StringComparison.Ordinal)==true?ControlCloseReason.NoProgressTimeout:supervisedFailure?.Code.Contains("OVERALL",StringComparison.Ordinal)==true?ControlCloseReason.OverallTimeout:deadline?ControlCloseReason.PhaseTimeout:ControlCloseReason.Failure;
            await FinalizeAsync(runId,generation,reason,stopped?null:(supervisedFailure?.Code??(deadline?"CONTROL.PHASE_TIMEOUT":"CONTROL.PREPARATION_FAILED"))+": "+Safe(error.Message),null,CancellationToken.None,skipPreparationJoin:true);
            ControlAttempt? final;await serial.WaitAsync(CancellationToken.None);try{final=State(store.Read()).Current;}finally{serial.Release();}return Reply(final?.Outcome.ToString()??"Failed",stopped?"CONTROL.PREPARATION_STOPPED":"CONTROL.PREPARATION_FAILED",final,Safe(error.Message));
        }
        finally{await serial.WaitAsync(CancellationToken.None);try{preparations.Remove(runId);if(preparationJoined.Remove(runId,out var joined))joined.TrySetResult();preparation.Dispose();}finally{serial.Release();}}
    }
    public async Task<JsonObject> StopAsync(MutateControlRequest request,string capability,CancellationToken token=default)
    {
        await authorization.AuthorizeAsync(capability,ControlPermission.Stop,token);var fingerprint=MutationHash("Stop",request);ControlAttempt current;
        await serial.WaitAsync(token);try
        {
            store.RequireCurrent(owner);var duplicate=store.FindOperation(request.OperationId,FingerprintAlgorithm,fingerprint);if(duplicate is not null)return duplicate.ReadReply();
            var snapshot=store.Read();var state=State(snapshot);current=RequireAttempt(state,request.RunId,request.Generation);
            if(current.Phase==ControlPhase.Terminal){var terminal=Reply("Terminal","CONTROL.STOP_TERMINAL_NOOP",current,null);Commit(snapshot,Journal(state,"StopTerminalNoOp",current,"Committed terminal outcome remains immutable."),new(request.OperationId,FingerprintAlgorithm,fingerprint,terminal.ToJsonString(Json)));return terminal;}
            if(current.OwnerEpoch!=owner.Epoch)Fail(409,"CONTROL.RECOVERY_REQUIRED","Replacement owner must authenticate/fence the existing attempt through recovery.");
            RequireRevision(current,request.ExpectedRevision);current=current with{UserStopRequested=true,Revision=current.Revision+1};
            var receipt=Reply("Stopping","CONTROL.STOP_ACCEPTED",current,null,202);Commit(snapshot,Journal(state with{Current=current},"StopAccepted",current,"Close new admission and drain only the captured final cut; no time advance."),new(request.OperationId,FingerprintAlgorithm,fingerprint,receipt.ToJsonString(Json)));
            if(preparations.TryGetValue(current.RunId,out var pending))pending.Cancel();
        }
        finally{serial.Release();}
        await FinalizeAsync(current.RunId,current.Generation,ControlCloseReason.UserStop,null,null,CancellationToken.None);
        await serial.WaitAsync(CancellationToken.None);try{return store.FindOperation(request.OperationId,FingerprintAlgorithm,fingerprint)!.ReadReply();}finally{serial.Release();}
    }
    public async Task<JsonObject> ReportEndOfFileAsync(Guid runId,long generation,ControlledWorkerIdentity workerIdentity,string capability,CancellationToken token=default)
    {await authorization.AuthorizeAsync(capability,ControlPermission.Report,token);await FinalizeAsync(runId,generation,ControlCloseReason.EndOfFile,null,workerIdentity,token);await serial.WaitAsync(token);try{return Reply("Terminal","CONTROL.EOF_RECORDED",State(store.Read()).Current,null);}finally{serial.Release();}}
    public async Task<JsonObject> ReportFailureAsync(Guid runId,long generation,ControlCloseReason reason,string diagnostic,string capability,CancellationToken token=default)
    {
        await authorization.AuthorizeAsync(capability,ControlPermission.Report,token);if(reason is ControlCloseReason.UserStop or ControlCloseReason.EndOfFile or ControlCloseReason.ControllerRecovery)Fail(400,"CONTROL.FAILURE_REASON","A typed mandatory failure reason is required; controller recovery requires its separate authentication protocol.");
        await FinalizeAsync(runId,generation,reason,Safe(diagnostic),null,token);await serial.WaitAsync(token);try{return Reply("Terminal","CONTROL.FAILURE_RECORDED",State(store.Read()).Current,Safe(diagnostic));}finally{serial.Release();}
    }
    public async Task<JsonObject> RecoverAsync(MutateControlRequest request,string capability,CancellationToken token=default)
    {
        await authorization.AuthorizeAsync(capability,ControlPermission.Recover,token);var fingerprint=MutationHash("Recover",request);ControlAttempt attempt;ControlledWorkerIdentity? recoveryWorker;bool recoveringTerminal=false;
        await serial.WaitAsync(token);try
        {
            store.RequireCurrent(owner);var duplicate=store.FindOperation(request.OperationId,FingerprintAlgorithm,fingerprint);if(duplicate is not null)return duplicate.ReadReply();
            var snapshot=store.Read();var state=State(snapshot);attempt=RequireAttempt(state,request.RunId,request.Generation);RequireRevision(attempt,request.ExpectedRevision);
            recoveryWorker=attempt.WorkerIdentity??(state.LateWorkers??[]).LastOrDefault(row=>row.RunId==attempt.RunId&&row.Generation==attempt.Generation&&row.OriginalTerminalEvidenceSha256==attempt.TerminalEvidenceSha256)?.Worker;
            if(state.ActiveRecovery is {ControllerEpoch:var activeEpoch}&&activeEpoch==owner.Epoch)Fail(409,"CONTROL.RECOVERY_ACTIVE","One serialized same-attempt recovery is already active.");
            if(attempt.Phase==ControlPhase.Terminal&&SafeToReplace(attempt,state with{ActiveRecovery=null})){var terminal=Reply("Terminal","CONTROL.RECOVERY_TERMINAL_NOOP",attempt,null);Commit(snapshot,Journal(state with{ActiveRecovery=null},"RecoveryTerminalNoOp",attempt,"Original terminal record retained; any stale control-only recovery witness is closed by existing exact join proof."),new(request.OperationId,FingerprintAlgorithm,fingerprint,terminal.ToJsonString(Json)));return terminal;}
            recoveringTerminal=attempt.Phase==ControlPhase.Terminal;
            if(!recoveringTerminal)attempt=attempt with{OwnerEpoch=owner.Epoch,FinalizerEpoch=0,Revision=attempt.Revision+1,MandatoryFailure=attempt.MandatoryFailure??"Controller ownership lost; reconcile/join same attempt without trading resume.",FailurePhase=attempt.FailurePhase??attempt.Phase.ToString(),FailureCode=attempt.FailureCode??"CONTROL.CONTROLLER_RECOVERY"};
            var receipt=Reply("Recovering","CONTROL.SAME_ATTEMPT_RECOVERY",attempt,null,202);var recoveringState=(recoveringTerminal?state:state with{Current=attempt}) with{ActiveRecovery=new(attempt.RunId,attempt.Generation,owner.Epoch,request.OperationId)};Commit(snapshot,Journal(recoveringState,recoveringTerminal?"TerminalOwnershipRecoveryAccepted":"ControllerRecoveryAccepted",attempt,"New ownership epoch is distinct from unchanged attempt generation; original terminal remains immutable."),new(request.OperationId,FingerprintAlgorithm,fingerprint,receipt.ToJsonString(Json)));
        }
        finally{serial.Release();}
        try
        {
            if(!worker.SupportsEpochFenceAndFinalCut)Fail(503,"CONTROL.RECOVERY_FENCE_UNSUPPORTED","Legacy worker cannot prove same-attempt controller-epoch fencing.");
            using var budget=new CancellationTokenSource(options.CleanupTimeout);var address=Address(attempt with{OwnerEpoch=owner.Epoch});var authenticated=await RunEffectAsync(address,"AuthenticateExisting",()=>worker.AuthenticateAndFenceExistingAsync(address,recoveryWorker,budget.Token),budget.Token);
            if(!authenticated.AuthenticatedSameAttempt||!authenticated.EpochFenceEstablished||!Hash(authenticated.EvidenceSha256)||recoveryWorker is not null&&authenticated.Worker!=recoveryWorker)Fail(503,"CONTROL.RECOVERY_AUTHENTICATION_FAILED","Existing process/resource identity was not authenticated; no new worker may launch.");
            if(authenticated.Worker is not null)RequireWorker(authenticated.Worker);
            await serial.WaitAsync(CancellationToken.None);try
            {
                store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);var current=RequireAttempt(state,attempt.RunId,attempt.Generation);
                if(recoveringTerminal&&authenticated.Worker is{} discovered&&current.WorkerIdentity is null&&!(state.LateWorkers??[]).Any(row=>row.RunId==current.RunId&&row.Generation==current.Generation&&row.Worker==discovered))
                    state=state with{LateWorkers=[..state.LateWorkers??[],new(current.RunId,current.Generation,owner.Epoch,current.TerminalEvidenceSha256!,discovered,authenticated.EvidenceSha256)]};
                Commit(snapshot,Journal(state,"SameAttemptOwnershipAuthenticated",current,"EpochFenceEvidenceSha256="+authenticated.EvidenceSha256+"; WorkerIdentitySha256="+CanonicalJson.Hash(JsonSerializer.SerializeToNode(authenticated.Worker,Json))));
            }
            finally{serial.Release();}
            if(recoveringTerminal)
            {
                var closed=Detach(await RunEffectAsync(address,"CloseAdmission",()=>worker.CloseAdmissionAsync(address,authenticated.Worker,ControlCloseReason.ControllerRecovery,budget.Token),budget.Token));
                if(!closed.Authenticated||!closed.AdmissionClosed||closed.Worker!=authenticated.Worker||!Hash(closed.EvidenceSha256))Fail(503,"CONTROL.RECOVERY_FENCE_UNPROVEN","Original terminal ownership could not be fenced.");
                RequireCut(attempt with{WorkerIdentity=closed.BusinessAdmissionEstablished?authenticated.Worker:null},closed.FinalCut);if(attempt.FinalCut is not null&&attempt.FinalCut!=closed.FinalCut)Fail(503,"CONTROL.RECOVERY_CUT_CHANGED","Recovery cannot extend the original terminal cut.");
                await AwaitPhysicalEffectsAsync(attempt.RunId,budget.Token);
                var drained=Detach(await RunEffectAsync(address,"DrainAndJoin",()=>worker.DrainAndJoinAsync(address,Detach(closed),budget.Token),budget.Token));if(drained.ObservedFinalCut!=closed.FinalCut||!Hash(drained.EvidenceSha256))Fail(503,"CONTROL.RECOVERY_CUT_CHANGED","Recovery cleanup advanced the original business/source cut.");
                var pending=MergePending([..attempt.PendingObligations??[],..closed.PendingObligations],drained.PendingObligations,drained.CompletedAtCut,closed.FinalCut);
                var recon=pending.Length>0||drained.UnexpectedExposure||drained.Reconciliation==ControlReconciliation.Pending?ControlReconciliation.Incomplete:drained.Reconciliation;
                await RecordRecoveryResolutionAsync(attempt,new(attempt.RunId,attempt.Generation,owner.Epoch,attempt.TerminalEvidenceSha256!,drained.Joined,true,recon,drained.OriginalsPreserved?ControlEvidenceState.Complete:ControlEvidenceState.Incomplete,pending,drained.EvidenceSha256,physical.GetUtcNow()));
            }
            else await FinalizeAsync(attempt.RunId,attempt.Generation,ControlCloseReason.ControllerRecovery,attempt.MandatoryFailure,authenticated.Worker,CancellationToken.None);
        }
        catch(Exception error)
        {
            if(recoveringTerminal)await RecordRecoveryResolutionAsync(attempt,new(attempt.RunId,attempt.Generation,owner.Epoch,attempt.TerminalEvidenceSha256!,false,false,ControlReconciliation.Incomplete,ControlEvidenceState.Incomplete,attempt.PendingObligations??[],CanonicalJson.Hash(JsonValue.Create(Safe(error.Message))),physical.GetUtcNow()));
            else await RetainUnjoinedFailureAsync(attempt.RunId,attempt.Generation,"Recovery: "+Safe(error.Message));
        }
        finally
        {
            await serial.WaitAsync(CancellationToken.None);try
            {
                store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);
                if(state.ActiveRecovery?.OperationId==request.OperationId)Commit(snapshot,Journal(state with{ActiveRecovery=null},"RecoveryControlJoined",state.Current,"Same-attempt recovery effect completed or retained an explicit unresolved-ownership result."));
            }
            finally{serial.Release();}
        }
        await serial.WaitAsync(CancellationToken.None);try{return store.FindOperation(request.OperationId,FingerprintAlgorithm,fingerprint)!.ReadReply();}finally{serial.Release();}
    }
    public async Task<JsonObject> ResetAsync(MutateControlRequest request,string capability,CancellationToken token=default)
    {
        await authorization.AuthorizeAsync(capability,ControlPermission.Reset,token);var fingerprint=MutationHash("Reset",request);ControlAttempt attempt;ControlBudget? administrativeBudget=null;
        await serial.WaitAsync(token);try
        {
            store.RequireCurrent(owner);var duplicate=store.FindOperation(request.OperationId,FingerprintAlgorithm,fingerprint);if(duplicate is not null)return duplicate.ReadReply();
            var snapshot=store.Read();var state=State(snapshot);attempt=RequireAttempt(state,request.RunId,request.Generation);RequireRevision(attempt,request.ExpectedRevision);store.RequireFreshStartAllowed();
            if(!SafeToReplace(attempt,state))Fail(409,"CONTROL.RESET_UNSAFE","Only joined, fully preserved, financially reconciled terminal state permits reset.");
            if((state.Invalidations??[]).Any(row=>row.RunId==attempt.RunId&&row.Generation==attempt.Generation))Fail(409,"CONTROL.PREDECESSOR_INVALIDATED","Contradictory material evidence blocks reset.");
            administrativeBudget=supervision?.BeginAdministrativeReset(request.OperationId,fingerprint,attempt.RunId,attempt.Generation);
            var reply=Reply("Resetting","CONTROL.RESET_ACCEPTED",attempt,"Durable reset intent precedes the idempotently identified owned reset effect.",202);
            Commit(snapshot,Journal(state with{ActiveReset=new(attempt.RunId,attempt.Generation,owner.Epoch,request.OperationId)},"FreshResetAccepted",attempt,"An interrupted reset remains uncertain and cannot be replayed as a new reset."),new(request.OperationId,FingerprintAlgorithm,fingerprint,reply.ToJsonString(Json)));
        }
        finally{serial.Release();}
        try
        {
            using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(TimeSpan.FromSeconds(administrativeBudget?.Owner.Profile.CleanupSeconds??options.PhaseTimeout.TotalSeconds));var address=Address(attempt with{OwnerEpoch=owner.Epoch}) with{EffectOperationId=request.OperationId};
            await RunEffectAsync(address,"ResetFresh",async()=>{if(administrativeBudget is null){await worker.ResetFreshAsync(address,budget.Token);return true;}return await administrativeBudget.Owner.RunCleanupAsync(async ct=>{await worker.ResetFreshAsync(address,ct);return true;},budget.Token);},budget.Token);
            if(administrativeBudget is not null){administrativeBudget.StopMonitors();if(!await administrativeBudget.Owner.JoinAsync())throw new CaseControlException(503,"CONTROL.RESET_PHYSICAL_UNJOINED","Administrative reset work has not physically joined.");administrativeBudget.Retain();}
            await serial.WaitAsync(CancellationToken.None);try
            {
                store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);if(state.ActiveReset?.OperationId!=request.OperationId)Fail(409,"CONTROL.RESET_INTENT_CHANGED","The exact reset intent is no longer selected.");
                Commit(snapshot,Journal(state with{ActiveReset=null},"FreshResetCompleted",attempt,"Exact owned reset effect completed; immutable originals and operation receipt retained."));
                return store.FindOperation(request.OperationId,FingerprintAlgorithm,fingerprint)!.ReadReply();
            }
            finally{serial.Release();}
        }
        catch(Exception error)
        {
            administrativeBudget?.Owner.FailResource("SUPERVISION.ADMIN_RESET_FAILED");
            await serial.WaitAsync(CancellationToken.None);try{store.RequireCurrent(owner);var snapshot=store.Read();Commit(snapshot,Journal(State(snapshot),"FreshResetUncertain",attempt,Safe(error.Message)));}finally{serial.Release();}
            throw new CaseControlException(503,"CONTROL.RESET_EFFECT_UNCERTAIN","Reset completion is unproven. Original intent is preserved; same-attempt recovery is required, never a repeated reset.");
        }        finally{administrativeBudget?.StopMonitors();administrativeBudget?.Retain();}
    }
    async Task RecordRecoveryResolutionAsync(ControlAttempt original,ControlRecoveryResolution resolution)
    {
        await serial.WaitAsync(CancellationToken.None);try
        {
            store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);var current=RequireAttempt(state,original.RunId,original.Generation);
            if(current.Phase!=ControlPhase.Terminal||current.TerminalEvidenceSha256!=resolution.OriginalTerminalEvidenceSha256)Fail(409,"CONTROL.RECOVERY_TERMINAL_CHANGED","Recovery must append against the exact immutable original terminal.");
            var safe=resolution.Joined&&resolution.AdmissionClosed&&resolution.Reconciliation is ControlReconciliation.Complete or ControlReconciliation.NotRequired&&resolution.Evidence==ControlEvidenceState.Complete&&resolution.PendingObligations.Length==0;
            var updated=state with{RecoveryResolutions=[..state.RecoveryResolutions??[],resolution]};
            if(safe)updated=updated with{ActiveReset=null,Effects=(state.Effects??[]).Select(effect=>effect.RunId==original.RunId&&effect.Generation==original.Generation&&effect.Status=="Pending"?effect with{Status="RecoveredClosed",FinishedAtUtc=physical.GetUtcNow(),EvidenceSha256=resolution.EvidenceSha256}:effect).ToArray()};
            Commit(snapshot,Journal(updated,"TerminalOwnershipResolution",current,"Closure/join facts appended separately; original terminal outcome and evidence are unchanged."));
        }
        finally{serial.Release();}
    }
    async Task<T> RunEffectAsync<T>(ControlAttemptAddress address,string kind,Func<Task<T>> effect,CancellationToken deadline)
    {
        var id=Guid.NewGuid();Task<T> operation;var retained=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await serial.WaitAsync(deadline);try
        {
            store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);var attempt=RequireAttempt(state,address.RunId,address.Generation);
            if(address.OwnerEpoch!=owner.Epoch||kind=="Prepare"&&(attempt.Phase!=ControlPhase.Preparing||attempt.UserStopRequested)||kind=="Start"&&(attempt.Phase!=ControlPhase.Launching||attempt.UserStopRequested))Fail(409,"CONTROL.EFFECT_ADMISSION_CLOSED","Effect permission was closed before dispatch.");
            if(kind is "Prepare" or "Start")supervision?.Find(address.RunId,address.Generation)?.Owner.RequireAdmission();
            var witness=new ControlEffectWitness(id,address.RunId,address.Generation,owner.Epoch,kind,"Pending",physical.GetUtcNow());Commit(snapshot,Journal(state with{Effects=[..state.Effects??[],witness]},"EffectIntent",attempt,kind+"; exact physical completion must be joined, not inferred from a cancelled await."));
            try{if(kind is "Prepare" or "Start")supervision?.Find(address.RunId,address.Generation)?.Owner.RequireAdmission();operation=effect();}catch(Exception error){operation=Task.FromException<T>(error);}
            physicalEffects.Add(id,(address.RunId,operation,retained));
            if(kind is "Prepare" or "Start" or "CloseAdmission" or "DrainAndJoin")supervision?.Find(address.RunId,address.Generation)?.Owner.TrackEstablishedEffect(operation);
            if(kind=="ResetFresh"&&address.EffectOperationId is{} resetOperation)supervision?.FindAdministrativeReset(resetOperation)?.Owner.TrackEstablishedEffect(operation);
        }
        finally{serial.Release();}
        try
        {
            var value=await operation.WaitAsync(deadline);await FinishEffectAsync(id,address,kind,operation,retained);return value;
        }
        catch
        {
            if(operation.IsCompleted)await FinishEffectAsync(id,address,kind,operation,retained);
            else _=ObservePhysicalCompletionAsync(id,address,kind,operation,retained);
            throw;
        }
    }
    async Task ObservePhysicalCompletionAsync<T>(Guid id,ControlAttemptAddress address,string kind,Task<T> operation,TaskCompletionSource retained)
    {
        try{await operation;}catch{_ = operation.Exception;}
        try{await FinishEffectAsync(id,address,kind,operation,retained);}catch{retained.TrySetResult();/* Original durable Pending plus epoch-fenced recovery remain authoritative. */}
    }
    async Task FinishEffectAsync<T>(Guid id,ControlAttemptAddress address,string kind,Task<T> operation,TaskCompletionSource retained)
    {
        await serial.WaitAsync(CancellationToken.None);try
        {
            store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);var existing=(state.Effects??[]).Single(row=>row.EffectId==id);
            if(existing.Status!="Pending"){physicalEffects.Remove(id);retained.TrySetResult();return;}
            var detail=operation.IsCompletedSuccessfully?"Physical effect completed.":Safe(operation.Exception?.GetBaseException().Message??"Physical effect cancelled.");
            var evidence=CanonicalJson.Hash(JsonValue.Create(detail));var updated=state with{Effects=(state.Effects??[]).Select(row=>row.EffectId==id?row with{Status=operation.IsCompletedSuccessfully?"Completed":"Faulted",FinishedAtUtc=physical.GetUtcNow(),EvidenceSha256=evidence}:row).ToArray()};
            if(kind=="Start"&&operation.IsCompletedSuccessfully&&operation.Result is ControlledWorkerIdentity created)
            {
                RequireWorker(created);var current=state.Current;
                if(current?.RunId==address.RunId&&current.Generation==address.Generation&&current.Phase==ControlPhase.Finalizing)
                    updated=updated with{Current=current with{WorkerIdentity=created,Worker=ControlWorkerState.Running,Revision=current.Revision+1}};
                else if(current?.RunId==address.RunId&&current.Generation==address.Generation&&current.Phase==ControlPhase.Terminal)
                {
                    var workerEvidence=CanonicalJson.Hash(JsonSerializer.SerializeToNode(created,Json));updated=updated with{LateWorkers=[..updated.LateWorkers??[],new(address.RunId,address.Generation,owner.Epoch,current.TerminalEvidenceSha256!,created,workerEvidence)]};
                    if(current.Outcome!=ControlOutcome.Failed)updated=updated with{Invalidations=[..updated.Invalidations??[],new(address.RunId,address.Generation,workerEvidence,"Late worker contradicts original terminal qualification; original record is preserved.",physical.GetUtcNow())]};
                }
            }
            Commit(snapshot,Journal(updated,"PhysicalEffectCompleted",updated.Current,kind+"; "+detail));physicalEffects.Remove(id);retained.TrySetResult();
        }
        finally{serial.Release();}
    }
    async Task AwaitPhysicalEffectsAsync(Guid runId,CancellationToken deadline)
    {
        while(true)
        {
            Task[] pending;await serial.WaitAsync(deadline);try{pending=physicalEffects.Values.Where(value=>value.RunId==runId).Select(value=>value.Retained.Task).ToArray();}finally{serial.Release();}
            if(pending.Length==0)return;await Task.WhenAll(pending).WaitAsync(deadline);
        }
    }
    public async Task AppendLateEvidenceInvalidationAsync(Guid runId,long generation,string evidenceSha256,string reason,string capability,CancellationToken token=default)
    {
        await authorization.AuthorizeAsync(capability,ControlPermission.Report,token);if(!Hash(evidenceSha256)||string.IsNullOrWhiteSpace(reason))Fail(400,"CONTROL.LATE_EVIDENCE_INVALID","A preserved original evidence identity and reason are required.");
        await serial.WaitAsync(token);try
        {
            store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);if(!(state.Terminals??[]).Any(row=>row.RunId==runId&&row.Generation==generation))Fail(404,"CONTROL.TERMINAL_UNKNOWN","No original terminal exists.");
            if((state.Invalidations??[]).Any(row=>row.RunId==runId&&row.Generation==generation&&row.EvidenceSha256==evidenceSha256))return;
            var invalidation=new ControlInvalidation(runId,generation,evidenceSha256,Safe(reason),physical.GetUtcNow());Commit(snapshot,Journal(state with{Invalidations=[..state.Invalidations??[],invalidation]},"QualificationInvalidated",state.Current,"Append-only invalidation; original terminal is not rewritten."));
        }
        finally{serial.Release();}
    }
    async Task FinalizeAsync(Guid runId,long generation,ControlCloseReason reason,string? mandatoryFailure,ControlledWorkerIdentity? reportingWorker,CancellationToken token,bool skipPreparationJoin=false)
    {
        ControlAttempt attempt;await serial.WaitAsync(token);try
        {
            store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);attempt=RequireAttempt(state,runId,generation);
            if(attempt.Phase==ControlPhase.Terminal)return;
            if(reason==ControlCloseReason.EndOfFile&&(attempt.WorkerIdentity is null||reportingWorker!=attempt.WorkerIdentity)||reportingWorker is not null&&attempt.WorkerIdentity is not null&&reportingWorker!=attempt.WorkerIdentity)Fail(409,"CONTROL.WORKER_IDENTITY_FENCED","Late or foreign worker evidence cannot finalize this attempt.");
            if(attempt.FinalizerEpoch==owner.Epoch)
            {
                if(mandatoryFailure is not null&&attempt.MandatoryFailure is null)
                {attempt=attempt with{MandatoryFailure=mandatoryFailure,FailurePhase=attempt.Phase.ToString(),FailureCode=FailureCode(reason),Revision=attempt.Revision+1};Commit(snapshot,Journal(state with{Current=attempt},"MandatoryFailureEstablished",attempt,mandatoryFailure));}
                return;
            }
            attempt=attempt with{Phase=ControlPhase.Finalizing,FinalizerEpoch=owner.Epoch,Revision=attempt.Revision+1,MandatoryFailure=attempt.MandatoryFailure??mandatoryFailure,FailurePhase=attempt.FailurePhase??(mandatoryFailure is null?null:attempt.Phase.ToString()),FailureCode=attempt.FailureCode??(mandatoryFailure is null?null:FailureCode(reason)),WorkerIdentity=attempt.WorkerIdentity??reportingWorker};
            Commit(snapshot,Journal(state with{Current=attempt},"FinalizationStarted",attempt,reason.ToString()));
        }
        finally{serial.Release();}
        try
        {
            var physicalBudget=supervision?.Find(runId,generation);physicalBudget?.Owner.SealAdmission("CONTROL.FINALIZING");physicalBudget?.Owner.BeginCleanup();
            using var budget=CancellationTokenSource.CreateLinkedTokenSource(physicalBudget?.Owner.CleanupToken??CancellationToken.None);
            budget.CancelAfter(physicalBudget is null?options.CleanupTimeout:TimeSpan.FromSeconds(physicalBudget.Owner.Profile.CleanupSeconds));store.RequireCurrent(owner);
            // No resource or worker effect was ever admitted. Preserve that positive fact before terminal failure.
            await serial.WaitAsync(CancellationToken.None);try
            {
                var untouchedSnapshot=store.Read();var untouchedState=State(untouchedSnapshot);var untouched=RequireAttempt(untouchedState,runId,generation);
                if(physicalBudget is not null&&untouched.Worker==ControlWorkerState.NotCreated&&untouched.WorkerIdentity is null
                    &&!(untouchedState.Effects??[]).Any(e=>e.RunId==runId&&e.Generation==generation&&e.Kind is "Prepare" or "Start")
                    &&!physicalEffects.Values.Any(e=>e.RunId==runId))
                {
                    var original=JsonSerializer.SerializeToNode(new{Version=1,Scope="NoBusinessOrResourceEffectEverAdmitted",runId,generation,ControllerEpoch=owner.Epoch,OriginalControlRevision=untouchedSnapshot.Revision,AdmittedPrepareOrStartEffects=0,KnownPhysicalEffects=0,WorkerIdentity=(string?)null,Budget=physicalBudget.Identity},Json)!;
                    var evidence=CanonicalJson.Hash(original);untouchedState=Journal(untouchedState,"NoBusinessAdmissionOriginal",untouched,original.ToJsonString(Json));
                    untouched=untouched with{Phase=ControlPhase.Terminal,Outcome=untouched.UserStopRequested?ControlOutcome.Stopped:ControlOutcome.Failed,Reconciliation=ControlReconciliation.NotRequired,Evidence=ControlEvidenceState.Complete,AdmissionClosed=true,TerminalEvidenceSha256=evidence,Revision=untouched.Revision+1};
                    CommitTerminal(untouchedSnapshot,untouchedState,untouched,"NoBusinessSupervisionFinalization");physicalBudget.Retain();return;
                }
            }
            finally{serial.Release();}
            var closed=Detach(await RunEffectAsync(Address(attempt),"CloseAdmission",()=>worker.CloseAdmissionAsync(Address(attempt),attempt.WorkerIdentity,reason,budget.Token),budget.Token));
            if(!closed.Authenticated||!closed.AdmissionClosed||!Hash(closed.EvidenceSha256)||attempt.WorkerIdentity is not null&&closed.Worker!=attempt.WorkerIdentity)Fail(503,"CONTROL.ADMISSION_FENCE_UNPROVEN","No terminal success may be inferred without exact worker admission closure.");
            if(closed.Worker is not null)RequireWorker(closed.Worker);
            RequireCut(attempt with{WorkerIdentity=closed.BusinessAdmissionEstablished?closed.Worker??attempt.WorkerIdentity:null},closed.FinalCut);
            await serial.WaitAsync(CancellationToken.None);try
            {
                store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);var latest=RequireAttempt(state,runId,generation);
                latest=latest with{AdmissionClosed=true,FinalCut=closed.FinalCut,WorkerIdentity=closed.Worker??latest.WorkerIdentity,AdmissionFenceEvidenceSha256=closed.EvidenceSha256,PendingObligations=closed.PendingObligations,Revision=latest.Revision+1};Commit(snapshot,Journal(state with{Current=latest},"AdmissionClosedAtFinalCut",latest,"Original cut and outstanding obligations retained before cleanup."));
            }
            finally{serial.Release();}
            if(!skipPreparationJoin)
            {
                Task? pendingPreparationTask=null;await serial.WaitAsync(CancellationToken.None);try{if(preparationJoined.TryGetValue(runId,out var joined))pendingPreparationTask=joined.Task;}finally{serial.Release();}
                if(pendingPreparationTask is not null)await pendingPreparationTask.WaitAsync(budget.Token);
            }
            await AwaitPhysicalEffectsAsync(runId,budget.Token);
            ControlAttempt afterPreparation;await serial.WaitAsync(CancellationToken.None);try{afterPreparation=State(store.Read()).Current!;}finally{serial.Release();}
            if(afterPreparation.WorkerIdentity is not null&&closed.Worker!=afterPreparation.WorkerIdentity)
            {
                closed=Detach(await RunEffectAsync(Address(afterPreparation),"CloseAdmission",()=>worker.CloseAdmissionAsync(Address(afterPreparation),afterPreparation.WorkerIdentity,reason,budget.Token),budget.Token));
                if(!closed.Authenticated||!closed.AdmissionClosed||closed.Worker!=afterPreparation.WorkerIdentity||closed.FinalCut!=afterPreparation.FinalCut)Fail(503,"CONTROL.LATE_WORKER_FENCE_UNPROVEN","Late-created worker could not prove the already captured final cut and closed admission.");
            }
            var drained=Detach(await RunEffectAsync(Address(attempt),"DrainAndJoin",()=>worker.DrainAndJoinAsync(Address(attempt),Detach(closed),budget.Token),budget.Token));
            if(!Hash(drained.EvidenceSha256)||drained.ObservedFinalCut!=closed.FinalCut)Fail(503,"CONTROL.FINAL_CUT_ADVANCED","Cleanup advanced business/source permission or lacks original evidence.");
            if(physicalBudget is not null){physicalBudget.StopMonitors();if(!await physicalBudget.Owner.JoinAsync())throw new CaseControlException(503,"CONTROL.SUPERVISION_PHYSICAL_UNJOINED","Established effects did not physically join the original attempt.");physicalBudget.Retain();}
            var pending=MergePending(closed.PendingObligations,drained.PendingObligations,drained.CompletedAtCut,closed.FinalCut);var recon=pending.Length>0||drained.UnexpectedExposure||drained.Reconciliation==ControlReconciliation.Pending?ControlReconciliation.Incomplete:drained.Reconciliation;
            await serial.WaitAsync(CancellationToken.None);try
            {
                store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);attempt=RequireAttempt(state,runId,generation);if(attempt.Phase==ControlPhase.Terminal)return;
                var failure=attempt.MandatoryFailure;
                if(reason!=ControlCloseReason.UserStop&&(recon is not(ControlReconciliation.Complete or ControlReconciliation.NotRequired)||!drained.OriginalsPreserved||!drained.Joined||drained.UnexpectedExposure))failure??="Happy lifecycle has unresolved financial obligations, exposure, originals or worker ownership.";
                var outcome=failure is not null?ControlOutcome.Failed:attempt.UserStopRequested||reason==ControlCloseReason.UserStop?ControlOutcome.Stopped:ControlOutcome.Passed;
                attempt=attempt with{Phase=ControlPhase.Terminal,Outcome=outcome,Reconciliation=recon,Worker=attempt.WorkerIdentity is null&&closed.Worker is null?ControlWorkerState.NotCreated:drained.Joined?ControlWorkerState.Joined:ControlWorkerState.Unjoined,Evidence=drained.OriginalsPreserved?ControlEvidenceState.Complete:ControlEvidenceState.Incomplete,
                    AdmissionClosed=true,FinalCut=closed.FinalCut,PendingObligations=pending,MandatoryFailure=failure,FailureCode=attempt.FailureCode??(failure is null?null:"CONTROL.RECONCILIATION_INCOMPLETE"),TerminalEvidenceSha256=drained.EvidenceSha256,Revision=attempt.Revision+1};
                if(reason==ControlCloseReason.ControllerRecovery&&drained.Joined&&drained.OriginalsPreserved)
                    state=state with{Effects=(state.Effects??[]).Select(effect=>effect.RunId==attempt.RunId&&effect.Generation==attempt.Generation&&effect.Status=="Pending"?effect with{Status="RecoveredClosed",FinishedAtUtc=physical.GetUtcNow(),EvidenceSha256=drained.EvidenceSha256}:effect).ToArray()};
                CommitTerminal(snapshot,state,attempt,"FinalizationCommitted");
            }
            finally{serial.Release();}
        }
        catch(Exception error){var code=error is OperationCanceledException?"CONTROL.CLEANUP_TIMEOUT":error is CaseControlException typed?typed.Code:"CONTROL.CLEANUP_FAILED";await RetainUnjoinedFailureAsync(runId,generation,code+": Finalization: "+Safe(error.Message),code);}
    }
    async Task RetainUnjoinedFailureAsync(Guid runId,long generation,string failure,string failureCode="CONTROL.OWNERSHIP_UNJOINED")
    {
        await serial.WaitAsync(CancellationToken.None);try
        {
            store.RequireCurrent(owner);var snapshot=store.Read();var state=State(snapshot);var attempt=RequireAttempt(state,runId,generation);if(attempt.Phase==ControlPhase.Terminal)return;
            attempt=attempt with{Phase=ControlPhase.Terminal,Outcome=ControlOutcome.Failed,Worker=ControlWorkerState.Unjoined,Reconciliation=ControlReconciliation.Incomplete,Evidence=ControlEvidenceState.Incomplete,AdmissionClosed=attempt.AdmissionFenceEvidenceSha256 is not null&&attempt.AdmissionClosed,MandatoryFailure=attempt.MandatoryFailure??failure,FailurePhase=attempt.FailurePhase??attempt.Phase.ToString(),FailureCode=attempt.FailureCode??failureCode,Revision=attempt.Revision+1,TerminalEvidenceSha256=CanonicalJson.Hash(JsonValue.Create(failure))};
            state=Journal(state,"CleanupFailureDiagnostic",attempt,failureCode+": "+failure);CommitTerminal(snapshot,state,attempt,"UnjoinedFailureRetained");
        }
        finally{serial.Release();}
    }
    void CommitTerminal(StoredControlSnapshot snapshot,CaseControlState state,ControlAttempt attempt,string kind)
    {
        if((state.Terminals??[]).Any(row=>row.RunId==attempt.RunId&&row.Generation==attempt.Generation))Fail(409,"CONTROL.TERMINAL_IMMUTABLE","Original terminal cannot be replaced.");
        var terminal=new ControlTerminalRecord(attempt.RunId,attempt.Generation,attempt.Outcome,attempt.Reconciliation,attempt.Worker,attempt.Evidence,attempt.FinalCut,attempt.TerminalEvidenceSha256!,attempt.Revision);
        Commit(snapshot,Journal(state with{Current=attempt,Terminals=[..state.Terminals??[],terminal]},kind,attempt,attempt.MandatoryFailure??attempt.Outcome.ToString()));
    }
    static ControlPendingObligation[] MergePending(ControlPendingObligation[] first,ControlPendingObligation[] second,ControlEstablishedTerminal[]? completed,ControlBusinessCut? finalCut)
    {
        var result=new Dictionary<string,ControlPendingObligation>(StringComparer.Ordinal);foreach(var row in first.Concat(second))
        {if(string.IsNullOrWhiteSpace(row.OperationId)||!Hash(row.OriginalEvidenceSha256)||row.Disposition is not("Pending" or "Unknown"))Fail(503,"CONTROL.PENDING_OBLIGATION_INVALID","An original pending/unknown operation cannot be relabelled terminal by cleanup.");if(result.TryGetValue(row.OperationId,out var prior)&&prior!=row)Fail(503,"CONTROL.PENDING_OBLIGATION_CONFLICT","Pending operation identity changed across final-cut drain.");result[row.OperationId]=row;}
        var terminals=new HashSet<string>(StringComparer.Ordinal);foreach(var terminal in completed??[])
        {
            if(!terminals.Add(terminal.OperationId)||!result.TryGetValue(terminal.OperationId,out var original)||finalCut is null||original.ResponseDueUtc is null||original.ResponseDueUtc>finalCut.BusinessUtc||terminal.BusinessUtc.Offset!=TimeSpan.Zero||terminal.BusinessUtc>finalCut.BusinessUtc||!Hash(terminal.EvidenceSha256)||terminal.NormalProtocol is not("NormalOrderAcknowledgement.v1" or "NormalFill.v1" or "NormalStopCancellation.v1"))Fail(503,"CONTROL.LATER_RESPONSE_NOT_TERMINAL","Only preserved normal completion already due at the final cut may discharge an obligation.");
            result.Remove(terminal.OperationId);
        }
        return result.Values.OrderBy(row=>row.OperationId,StringComparer.Ordinal).ToArray();
    }
    static void RequireCut(ControlAttempt attempt,ControlBusinessCut? cut)
    {
        if(cut is null){if(attempt.WorkerIdentity is not null)Fail(503,"CONTROL.FINAL_CUT_MISSING","An admitted worker must return its last admitted business/source cut.");return;}
        if(cut.BusinessUtc.Offset!=TimeSpan.Zero||cut.BusinessUtc<attempt.AdmissionUtc||cut.BusinessUtc>=attempt.BusinessEndExclusiveUtc||cut.SourceOrdinal<0||cut.FrameSequence<0||string.IsNullOrWhiteSpace(cut.NativeWatermark))Fail(503,"CONTROL.FINAL_CUT_INVALID","The final cut must be inside the admitted half-open business interval.");
    }
    static void RequireWorker(ControlledWorkerIdentity worker)
    {if(worker.WorkerToken==Guid.Empty||worker.ProcessId<=0||worker.ProcessStartedAtUtc.Offset!=TimeSpan.Zero||!Hash(worker.ResourceOwnerSha256)||worker.ProtocolVersion!="CaseWorkerEpochFence.v2")Fail(503,"CONTROL.WORKER_PROTOCOL_UNSUPPORTED","Exact process/start/resource identity and version-two epoch/final-cut protocol required.");}
    static bool SafeToReplace(ControlAttempt attempt,CaseControlState state)
    {
        if(attempt.Phase!=ControlPhase.Terminal)return false;
        if(state.ActiveRecovery is not null||state.ActiveReset is not null||(state.Effects??[]).Any(effect=>effect.RunId==attempt.RunId&&effect.Generation==attempt.Generation&&effect.Status=="Pending"))return false;
        var recovered=(state.RecoveryResolutions??[]).LastOrDefault(row=>row.RunId==attempt.RunId&&row.Generation==attempt.Generation&&row.OriginalTerminalEvidenceSha256==attempt.TerminalEvidenceSha256);
        if(recovered is not null)return recovered.Joined&&recovered.AdmissionClosed&&recovered.Reconciliation is ControlReconciliation.Complete or ControlReconciliation.NotRequired&&recovered.Evidence==ControlEvidenceState.Complete&&recovered.PendingObligations.Length==0;
        return attempt.AdmissionClosed&&attempt.Worker is ControlWorkerState.Joined or ControlWorkerState.NotCreated&&attempt.Reconciliation is ControlReconciliation.Complete or ControlReconciliation.NotRequired&&attempt.Evidence==ControlEvidenceState.Complete&&(attempt.PendingObligations?.Length??0)==0;
    }
    static string MutationHash(string verb,MutateControlRequest request)
    {if(request.OperationId==Guid.Empty||request.RunId==Guid.Empty||request.Generation<=0||request.ExpectedRevision<1)Fail(400,"CONTROL.INVALID_INPUT","Exact operation/run/generation/revision required.");return CanonicalJson.Hash(new JsonObject{["Verb"]=verb,["RunId"]=request.RunId.ToString("N"),["Generation"]=request.Generation});}
    static ControlAttempt RequireAttempt(CaseControlState state,Guid runId,long generation)
    {var current=state.Current??throw new CaseControlException(404,"CONTROL.RUN_UNKNOWN","No attempt is selected.");if(current.RunId!=runId||current.Generation!=generation)Fail(409,"CONTROL.ATTEMPT_FENCED","Foreign run/generation cannot mutate the selected attempt.");return current;}
    static void RequireRevision(ControlAttempt? attempt,long expected){if((attempt?.Revision??0)!=expected)Fail(409,"CONTROL.REVISION_CONFLICT","The expected current-attempt revision is stale.");}
    static ControlAttemptAddress Address(ControlAttempt attempt)=>new(attempt.RunId,attempt.Generation,attempt.SubmittedRequestSha256,attempt.ResolvedCaseSha256,attempt.OwnerEpoch,attempt.StartOperationId);
    CaseControlState Journal(CaseControlState state,string kind,ControlAttempt? attempt,string detail)
    {if((state.Journal?.Length??0)>=options.MaximumJournalEntries)Fail(503,"CONTROL.RETENTION_LIMIT","Original control journal capacity reached.");return state with{Journal=[..state.Journal??[],new(kind,attempt?.RunId,attempt?.Generation,owner.Epoch,attempt?.Revision??0,physical.GetUtcNow(),Safe(detail))]};}
    void Commit(StoredControlSnapshot snapshot,CaseControlState state,StoredOperationReceipt? receipt=null)
    {store.Commit(owner,snapshot.Revision,JsonSerializer.SerializeToNode(state,Json)!.AsObject(),receipt);}
    static CaseControlState State(StoredControlSnapshot snapshot)
    {if(snapshot.State.Count==0)return new();var state=snapshot.State.Deserialize<CaseControlState>(Json)??throw new CaseControlException(503,"CONTROL.STATE_INVALID","Control state is missing.");if(state.Version!=2)Fail(503,"CONTROL.STATE_VERSION_UNSUPPORTED","Unknown control state format is preserved and cannot execute.");return state;}
    JsonObject Reply(string status,string code,ControlAttempt? attempt,string? detail,int httpStatus=200)=>new(){["Version"]=2,["HttpStatus"]=httpStatus,["Status"]=status,["Code"]=code,["RunId"]=attempt?.RunId.ToString(),["Generation"]=attempt?.Generation,["Revision"]=attempt?.Revision,["ControllerEpoch"]=owner.Epoch,["Attempt"]=attempt is null?null:JsonSerializer.SerializeToNode(attempt,Json),["Detail"]=detail};
    static bool Hash(string? value)=>value is {Length:64}&&value.All(char.IsAsciiHexDigitLower);
    static string FailureCode(ControlCloseReason reason)=>reason switch{ControlCloseReason.PhaseTimeout=>"CONTROL.PHASE_TIMEOUT",ControlCloseReason.OverallTimeout=>"CONTROL.OVERALL_TIMEOUT",ControlCloseReason.NoProgressTimeout=>"CONTROL.NO_PROGRESS_TIMEOUT",ControlCloseReason.ControllerRecovery=>"CONTROL.CONTROLLER_RECOVERY",_=>"CONTROL.EXECUTION_FAILED"};
    static T Detach<T>(T value)=>JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value,Json),Json)??throw new CaseControlException(503,"CONTROL.EVIDENCE_INVALID","A detached original receipt is required.");
    static string Safe(string? value)=>string.IsNullOrWhiteSpace(value)?"Unspecified control failure.":value[..Math.Min(value.Length,2048)];
    static void Fail(int status,string code,string detail)=>throw new CaseControlException(status,code,detail);
}

