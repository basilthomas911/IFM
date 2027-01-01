using System.Collections.Immutable;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Model;
using TomasAI.IFM.Domain.Portfolio.OrderComposition.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Actual normal application resources for one owned Run. No worker/controller/fixture implementation is a dependency.</summary>
public sealed record EsDailyNormalFinancialResources(
    EsDailyReplayExecutionBinding Replay, EsDailyPaperOwner Paper,
    PortfolioOrderCompositionStore Composition, PortfolioDecisionStateCache Cache,
    FinancialAuthorityPreparationStore Authority, IPostgresEventTransaction Transactions,
    EsDailySnapshotFinancialOwner FinancialPublisher, EsDailySnapshotFinancialMemory FinancialMemory,
    EsDailyBoundedAuditSink Audit, IEsDailyBoundedOriginalJournalReader? Journal,
    Func<CancellationToken, ValueTask<IEsDailySnapshotFiniteTimerLease?>> AcquireTimer,
    IReadOnlyList<EsDailyPublishedPortfolioRiskPolicy> PreparedPolicies)
{
    public IReadOnlyList<EsDailySnapshotAuxiliaryPublication> RuntimeConfigurations { get; init; } = [];
    public Func<IDisposable>? EnterRunContext { get; init; }
}

/// <summary>Application-owned binding to the existing authority, protected handoff, audit and flat-close owners.
/// Construction neither starts services nor prepares/activates a grant. The host must retain these resources until actual join.</summary>
public sealed partial class EsDailyTypedNormalFinancialComposition
{
    readonly EsDailyNormalFinancialResources resources;
    readonly EsDailyFinancialPublicationRequest request;
    readonly EsDailyExecutionPlan plan;
    readonly EsDailySessionEntityId session;
    public EsDailyTypedFinancialBinding Binding { get; }
    public EsDailySnapshotOpeningHandoff Opening { get; }
    public EsDailyTypedAsyncHandoff? AsyncHandoff { get; }
    public IReadOnlyList<EsDailySnapshotAuxiliaryPublication> RuntimeConfigurations { get; }
    public EsDailyAuditSinkStatus AuditStatus => resources.Audit.Status;
    public bool IndependentAuditPersistence=>resources.Audit.IndependentPersistence;
    public Task CompleteAuditAsync(CancellationToken token)=>resources.Audit.StopAsync(token);
    bool observedClosure;
    public bool ObservedFinancialClosure
    {
        get
        {
            if(Volatile.Read(ref observedClosure))return true;
            using var context=resources.EnterRunContext?.Invoke();
            var complete=resources.Paper.ReplayEvidence is { Retired: true } evidence &&
                evidence.Session==session && evidence.Grant.GrantId==plan.GrantId;
            if(complete)Volatile.Write(ref observedClosure,true);
            return complete;
        }
    }

    public EsDailyTypedNormalFinancialComposition(EsDailyNormalFinancialResources resources,
        EsDailyFinancialPublicationRequest request, EsDailySessionEntityId session,
        EsDailyHandoffCapability capability, int maximumPreparedItems, long maximumPreparedBytes,
        Action<EsDailySnapshotOpeningReceipt> observe, CancellationToken materialLifetime)
    {
        ArgumentNullException.ThrowIfNull(resources); ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(capability); ArgumentNullException.ThrowIfNull(observe);
        if (!capability.AllowFinancialCommit) throw new ArgumentException("Explicit financial capability required; use the disabled adapter otherwise.");
        plan = resources.Replay.Plan ?? throw new InvalidOperationException("ES_DAILY.TYPED.ACTUAL_RUN_PLAN_REQUIRED");
        var ramSource = resources.Replay.RamSource;
        var source = resources.Replay.SnapshotSource;
        if (ramSource is null)
        {
            if (source is null || resources.Journal is null) throw new InvalidOperationException("ES_DAILY.TYPED.ACTUAL_JOURNAL_BINDING_REQUIRED");
            source.Require(session, source.JournalEpoch, resources.Journal.Limits);
        }
        else
        {
            ramSource.RequireHealthy();
            if (ramSource.Identity.Session != session || ramSource.Identity.RunId != resources.Replay.RunId || source is not null)
                throw new InvalidDataException("ES_DAILY.TYPED.ACTUAL_RAM_BINDING_REQUIRED");
        }
        if (session.ScopeId != resources.Replay.RunId || request.Scope != resources.Replay.RunId.ToString("D") ||
            request.Contract != session.Contract || request.Session != session.Date ||
            plan.SetId != resources.Replay.ConfigurationId || plan.Account != resources.Replay.Account ||
            resources.PreparedPolicies.Count != 4 || resources.AcquireTimer is null)
            throw new InvalidDataException("ES_DAILY.TYPED.FRESH_ACTUAL_RUN_SCOPE_REQUIRED");
        if (!resources.Paper.Ready || resources.Paper.ActiveGrant is not { } actualGrant)
            throw new InvalidOperationException("ES_DAILY.TYPED.ACTUAL_INITIALIZED_FINANCIAL_OWNER_REQUIRED");
        EsDailyStandingGrantSnapshotProjection.RequirePlan(plan, actualGrant);
        this.resources = resources; this.request = request; this.session = session;
        RuntimeConfigurations = resources.RuntimeConfigurations.Select(p => p with
        {
            Targets = p.Targets.ToImmutableDictionary(t => t.Key, t => new EsDailySnapshotAuxiliaryTarget
            { Configuration = t.Value.Configuration, Catalog = t.Value.Catalog,
                Extensions = t.Value.Extensions.Remove(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailyCapturedRiskAuthorityCodec.ExtensionKey) })
        }).ToArray();
        IEsDailySnapshotProtectionAdmission protection;
        if (ramSource is not null) protection = new RamEsDailySnapshotProtectionAdmission(ramSource, resources.Paper, resources.AcquireTimer);
        else
        {
            var owner = new PaperEsDailySnapshotProtectionOwner(resources.Paper, session, source!.JournalEpoch, resources.AcquireTimer);
            protection = new CommittedEsDailySnapshotProtectionAdmission(resources.Journal!, owner, source.Limits.MaximumFrames);
        }
        Opening = new(new EsDailySnapshotOpeningPreparation(), capability, maximumPreparedItems, maximumPreparedBytes,
            observe, resources.Paper.SubmitSnapshotOpeningAsync, protection);
        if (ramSource is not null)
        {
            // The independently configured audit writer outlives the replay source frame.
            if(!resources.Audit.IndependentPersistence)resources.Audit.BindAppendScope(resources.Replay.EnterMaterialScope);
            resources.Paper.InitializeFreshWavePosition();
            AsyncHandoff = new(DispatchRuntimeMaterialAsync,
                () => resources.Paper.WaveOpeningBlockReason ?? resources.Paper.OpeningBlockReason,
                materialLifetime, resources.Paper.TryReserveWaveOpening, ReadSubmissionHandoffOutcome);
            resources.Paper.RamFinancialStateChanged += NotifyFinancialChanged;
        }
        // A real standing grant is already material even when this Run never selects an entry.
        Binding = new(ReadAuthorityAsync, resources.Audit, DrainAuditAsync, Opening, JoinFinancialOwnerAsync, materialLifetime,
            initiallyRequiresFinancialJoin: true, observeRuntime: ramSource is null ? null : resources.Audit.TryRecordRuntime,
            asyncHandoff: AsyncHandoff, readCachedAuthority: ramSource is null ? null : ReadCachedAuthority,
            readCachedPositionState: ramSource is null ? null : ReadCachedPositionState,
            readCachedFinancialInput: ramSource is null ? null : CaptureCachedFinancialInput);
    }

    /// <summary>Finite replay-driver admission boundary; never waits for a future fill or audit.</summary>
    public async ValueTask AwaitCurrentFinancialBoundaryAsync(CancellationToken token)
    {
        if (AsyncHandoff is not null) await AsyncHandoff.JoinAdmissionAsync(token).ConfigureAwait(false);
        await resources.Paper.ReconcileRamFinancialChangesAsync(token).ConfigureAwait(false);
        await resources.Paper.JoinRamCloseAdmissionAsync(token).ConfigureAwait(false);
        await resources.Paper.ReconcileRamFinancialChangesAsync(token).ConfigureAwait(false);
        if (ObservedFinancialClosure && resources.Replay.RamSource is not null)
            await StopFinancialCacheAsync(token).ConfigureAwait(false);
    }

    public EsDailyTypedFinancialCapture CaptureCachedFinancialInput(EsDailySnapshotCaptureTrigger trigger)
    {
        var cut = checked((resources.Replay.Clock.GetUtcNow().UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
        if (trigger.Namespace != request.Namespace || trigger.EvaluationScopeId != request.Scope || trigger.KnowledgeCutNs != cut)
            throw new InvalidDataException("ES_DAILY.TYPED.ACTUAL_FINANCIAL_CUT_REQUIRED");
        var position = resources.Paper.ReadWaveFinancialInput();
        var grant = resources.Paper.ActiveGrant;
        return FinancialCache.Capture(position, cut, FinancialDecisionStateInvalidation.Current(plan.Portfolio),
            grant?.OwnerGeneration ?? Guid.Empty, resources.Paper.OpeningBlockReason is null, AsyncHandoff?.State.Phase == "Unknown");
    }

    public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyWaveFinancialInput ReadCachedPositionState(
        EsDailySnapshotCaptureTrigger trigger) => CaptureCachedFinancialInput(trigger).PositionInput;

    EsDailySnapshotAuxiliaryPublication ReadCachedAuthority(EsDailySnapshotCaptureTrigger trigger)
    {
        var result = ReadAuthorityAsync(trigger, CancellationToken.None);
        if (!result.IsCompletedSuccessfully) throw new InvalidOperationException("ES_DAILY.TYPED.CACHED_AUTHORITY_MUST_BE_SYNCHRONOUS");
        return result.Result;
    }

    async ValueTask DispatchRuntimeMaterialAsync(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyRuntimeGroupResult runtime, CancellationToken token)
    {
        using var materialScope = resources.Replay.EnterMaterialScope();
        resources.Paper.BindWaveStrategyOwner(runtime);
        var groupId=runtime.Group.GroupId;
        Volatile.Write(ref submissionHandoffOutcome,new("Pending",groupId));
        EnsureSubmissionNotifications();
        try
        {
            // Material work remains on the independent financial worker; wait for the actual broker owner receipt.
            var wire = TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyRuntimeWireMaterializer.Materialize(runtime,
                EsDailySnapshotRiskInputCodec.Limits, new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailyRuntimePayloadMaterializer());
            foreach (var snapshot in wire.Snapshots)
            {
                var decisions = wire.Decisions.Where(d => d.Identity == snapshot.Identity).ToImmutableArray();
                if (decisions.Any(d => d.Operator == EsDailyOperator.RiskManagement && d.BusinessDecision == EsDailyBusinessDecision.RiskApproved))
                {
                    submissionGroups[snapshot.Identity.EvaluationId]=groupId;
                    await Opening.DispatchAsync(snapshot, decisions, token).ConfigureAwait(false);
                }
            }
            if(ReadSubmissionHandoffOutcome(groupId).Phase=="Pending")
                Volatile.Write(ref submissionHandoffOutcome,new("Unknown",groupId,"NoAuthoritativeBrokerReceipt"));
        }
        catch
        {
            // Existing material ownership remains responsible for an ambiguous broker effect.
            if(ReadSubmissionHandoffOutcome(groupId).Phase=="Pending")
                Volatile.Write(ref submissionHandoffOutcome,new("Unknown",groupId,"SubmissionDispatchFailed"));
            throw;
        }
        finally
        {
            resources.Paper.ReleaseUnusedWaveHandoff(groupId);
            NotifyFinancialChanged();
        }
    }

    async ValueTask<EsDailyCachedFinancialState> RefreshFinancialAuthorityCoreAsync(CancellationToken token)
    {
        var now = resources.Replay.Clock.GetUtcNow().UtcDateTime;
        var cut = checked((now.Ticks - DateTime.UnixEpoch.Ticks) * 100);
        var capturedGeneration = FinancialDecisionStateInvalidation.Current(plan.Portfolio);
        var state = await resources.Composition.ReadDecisionStateAsync(plan.Portfolio, token).ConfigureAwait(false);
        if (state.CapturedAtUtc != now) throw new InvalidDataException("ES_DAILY.TYPED.FINANCIAL_FRAME_CHANGED");
        EsDailyCachedFinancialState Captured(EsDailySnapshotAuxiliaryPublication value)
        {
            if (state.Generation != capturedGeneration || FinancialDecisionStateInvalidation.Current(plan.Portfolio) != capturedGeneration)
                throw new InvalidDataException("ES_DAILY.TYPED.FINANCIAL_GENERATION_CHANGED");
            var expiry = resources.Paper.ActiveGrant?.ValidUntilUtc ?? state.ValidUntilUtc;
            if (state.ValidUntilUtc < expiry) expiry = state.ValidUntilUtc;
            return new(value,state.FinancialRevision,state.Generation,plan.OwnerGeneration,cut,checked((expiry.Ticks-DateTime.UnixEpoch.Ticks)*100));
        }
        resources.Cache.Publish(state);
        // The genuine publisher remains the owner of missing/partial financial observations.
        resources.FinancialPublisher.Refresh(request);
        var publication = resources.FinancialMemory.Read(request, cut);
        if (!EsDailyStandingGrantSnapshotProjection.HasCompleteGenericPublication(request, publication, cut))
            return Captured(publication ?? EsDailySnapshotFinancialProjection.Missing(request, cut));
        var grant = resources.Paper.ActiveGrant;
        if (!resources.Paper.Ready || grant is null)
            throw new InvalidOperationException("ES_DAILY.TYPED.ACTUAL_PAPER_OWNER_REQUIRED");
        EsDailyStandingGrantSnapshotProjection.RequirePlan(plan, grant);
        var financial = await resources.Authority.ReadAsync(plan.Portfolio, token).ConfigureAwait(false);
        var hold = await EsDailyStandingGrantReadbackRules.ReadAsync(resources.Transactions, grant, token).ConfigureAwait(false);
        var fund = state.Funds.Single(f => f.FundId == grant.FundId);
        var used = new FinancialCapacityUsage(fund.Usage.ToArray())
        {
            ReservedFundLossCapital = fund.Usage.Where(u => u.ScopeKind == CapacityScopeKind.Fund &&
                u.ScopeKey == FinancialScopeKeys.Fund(grant.FundId) && u.Measure == CapacityMeasure.LossCharge && u.Unit == CapacityUnit.Usd).Sum(u => u.Held)
        };
        if (financial.Revision != state.FinancialRevision || financial.Epoch != grant.AuthorityEpoch ||
            !EsDailyUnusedStandingGrantCapacity.Matches(grant, used) ||
            !EsDailyStandingGrantReadbackRules.MatchesCurrentBrokerCash(grant, hold, state.FinancialRevision,
                resources.Paper.ReadReconciledBrokerCash(), state.CapturedAtUtc))
            return Captured(publication!); // Preserve normal unavailable capacity; never remove a foreign or consumed hold.
        var withinGrant = EsDailyExecutionStage.WithinStandingGrant(financial, grant);
        var policies = EsDailyPreparedFinancialPolicyRefresh.Refresh(resources.PreparedPolicies, withinGrant, grant.FundId, now);
        if (resources.Replay.Clock.GetUtcNow().UtcDateTime != now)
            throw new InvalidDataException("ES_DAILY.TYPED.FINANCIAL_FRAME_CHANGED");
        return Captured(EsDailyStandingGrantSnapshotProjection.Create(request, state, grant, policies, cut));
    }

    async Task<EsDailyAuditSinkStatus> DrainAuditAsync(CancellationToken token)
    {
        await resources.Audit.DrainAsync(token).ConfigureAwait(false);
        return resources.Audit.Status;
    }

    async ValueTask JoinFinancialOwnerAsync(CancellationToken token)
    {
        // Retain actual late broker responses and their original Run until material completion.
        await resources.Paper.JoinSnapshotSubmissionResponsesAsync(token).ConfigureAwait(false);
        // Existing normal accounting, flat readback, owner disposal and standing-grant retirement. Never strategy replay.
        await resources.Paper.CompleteReplayAsync(token).ConfigureAwait(false);
        if (!ObservedFinancialClosure) throw new InvalidOperationException("ES_DAILY.TYPED.ACTUAL_FINANCIAL_JOIN_UNCONFIRMED");
        StopSubmissionNotifications();
        if (resources.Replay.RamSource is not null)
        {
            await StopFinancialCacheAsync(token).ConfigureAwait(false);
            resources.Paper.RamFinancialStateChanged -= NotifyFinancialChanged;
        }
    }
}
