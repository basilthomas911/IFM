using System.Collections.Concurrent;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed class EsDailyPaperRoute(EsDailyExecutionGrant grant, EsDailyExecutionSession session,
    EsDailyPublishedPortfolioRiskPolicy[] policies, EsDailySessionEntityId id, ParameterVersionRef publication,
    long assignmentRevision, TimeProvider clock,ILogger? logger=null,
    TomasAI.IFM.Application.Storage.EventSourceDb.IEventSourceActorDbReadContext? sources=null) : IEsDailySubmissionRoute
{
    EsDailyExecutionSession ownerSession = session;
    internal void Adopt(EsDailyExecutionSession recovered) => Volatile.Write(ref ownerSession,recovered);

    readonly ConcurrentDictionary<(Guid,long),Lazy<Task<EsDailySubmissionResult>>> receipts = new();
    /// <summary>Recover an original snapshot submission from its durable reservation/outcome. Does not dispatch or create a legacy workflow view.</summary>
    public async Task<EsDailySubmissionResult> RecoverSnapshotReceiptAsync(Guid receipt,Guid technicalDecisionId,string evaluationId,CancellationToken token)
    {
        var reads=sources??throw new IOException("ES_DAILY.RECEIPT_SOURCE_UNAVAILABLE");
        var reserved=await TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence.EsDailyExecutionEventStore.FindReservationAsync(reads,grant.Lane,receipt,Guid.Empty,token).ConfigureAwait(false);
        var outcome=reserved is null?null:await TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence.EsDailyExecutionEventStore.ReadOutcomeAsync(reads,grant.Lane,reserved,token).ConfigureAwait(false);
        if(receipt==Guid.Empty||technicalDecisionId==Guid.Empty||reserved?.Proposal is not {} proposal||reserved.Hold is not{IsClosing:false} hold||
            reserved.OwnerGeneration!=grant.OwnerGeneration||outcome?.Transition is not(EsDailyExecutionTransition.Accepted or EsDailyExecutionTransition.Refused)||
            proposal.DecisionId!=technicalDecisionId||proposal.IntentId!=hold.IntentId||proposal.PayloadHash!=hold.PayloadHash||
            proposal.PayloadHash!=EsDailyExecutionPayloadHash.Compute(proposal)||proposal.Contract!=id.Contract||
            outcome.BrokerOrderId!=$"ESD/{grant.PortfolioId}/{grant.FundId}/{hold.OrderId}/{hold.TradeId}")
            throw new InvalidDataException("ES_DAILY.UNVERIFIED_SNAPSHOT_RESULT");
        var protection=EsDailySnapshotProtectionInput.Read(proposal);
        if(protection.Envelope.Protection is not{} actualProtection||actualProtection.GrantId!=grant.GrantId||actualProtection.FinancialOwnerGeneration!=grant.OwnerGeneration||actualProtection.ProofSession!=id)
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_RECEIPT_PROTECTION_MISSING");
        if(protection.Envelope.EvaluationId!=evaluationId||protection.Date!=id.Date||outcome.OwnerGeneration!=grant.OwnerGeneration||
            proposal.PolicyHash!=grant.PolicyHash||proposal.ConsumptionKey!=$"{grant.GrantId:N}/snapshot/{evaluationId}")
            throw new InvalidDataException("ES_DAILY.SNAPSHOT_RECEIPT_SCOPE_MISMATCH");
        return new(receipt,proposal.IntentId,outcome.Transition==EsDailyExecutionTransition.Accepted?"Accepted":"Refused",outcome.Category,outcome.BrokerOrderId);
    }
    public async Task RecoverReceiptAsync(IntrinsicTimeStrategyWorkflowView view,Guid receipt,CancellationToken token)
    {
        if(receipts.TryGetValue((view.WorkflowId.Value,view.WorkflowRevision),out var live) && live.IsValueCreated &&
            live.Value.IsCompletedSuccessfully && live.Value.Result.CommandId==receipt) return;
        var reads=sources ?? throw new IOException("ES_DAILY.RECEIPT_SOURCE_UNAVAILABLE");
        var reserved=await TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence.EsDailyExecutionEventStore
            .FindReservationAsync(reads,grant.Lane,receipt,Guid.Empty,token).ConfigureAwait(false);
        var outcome=reserved is null ? null : await TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence.EsDailyExecutionEventStore
            .ReadOutcomeAsync(reads,grant.Lane,reserved,token).ConfigureAwait(false);
        if(view.ExecutionGrantId!=grant.GrantId || reserved?.Proposal is not {} proposal || reserved.Hold is not { IsClosing:false } hold ||
            reserved.OwnerGeneration!=grant.OwnerGeneration || outcome?.Transition is not (EsDailyExecutionTransition.Accepted or EsDailyExecutionTransition.Refused) ||
            proposal.DecisionId!=view.DailyFuturesEntry?.EsDaily?.Decision.Id || proposal.IntentId!=hold.IntentId ||
            proposal.PayloadHash!=hold.PayloadHash || proposal.PayloadHash!=EsDailyExecutionPayloadHash.Compute(proposal) ||
            outcome.BrokerOrderId!=$"ESD/{grant.PortfolioId}/{grant.FundId}/{hold.OrderId}/{hold.TradeId}")
            throw new InvalidDataException("ES_DAILY.UNVERIFIED_RESULT");
        var calculation=MessagePack.MessagePackSerializer.Deserialize<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput);
        if(calculation.WorkflowId.Value!=view.WorkflowId.Value || calculation.InputWorkflowRevision!=checked(view.WorkflowRevision+1))
            throw new InvalidDataException("ES_DAILY.RECEIPT_WORKFLOW_MISMATCH");
        if(!MessagePack.MessagePackSerializer.Serialize(calculation.EsDailyStopEvidence).SequenceEqual(MessagePack.MessagePackSerializer.Serialize(view.DailyFuturesEntry!.EsDaily)))
            throw new InvalidDataException("ES_DAILY.RECEIPT_ENTRY_MISMATCH");
        var restored=new EsDailySubmissionResult(receipt,proposal.IntentId,
            outcome.Transition==EsDailyExecutionTransition.Accepted ? "Accepted" : "Refused",outcome.Category,outcome.BrokerOrderId);
        receipts.GetOrAdd((view.WorkflowId.Value,view.WorkflowRevision),_=>new(()=>Task.FromResult(restored)));
        // Force the same immutable verification path as a live submission, without invoking DispatchAsync.
        _=await receipts[(view.WorkflowId.Value,view.WorkflowRevision)].Value.ConfigureAwait(false);
        _=Verify(view,receipt);
    }
    public bool Owns(Guid owner,EsDailyEntryEvidence evidence) =>
        owner == grant.GrantId && evidence.SessionId == id && evidence.AssignmentRevision == assignmentRevision &&
        evidence.Portfolio.SetId == publication.SetId && evidence.Portfolio.Version == publication.Version &&
        evidence.Portfolio.PayloadSha256 == publication.PayloadSha256 && Volatile.Read(ref ownerSession).IsReady;

    public async ValueTask<Guid> SubmitAsync(IntrinsicTimeStrategyWorkflowView view)
    {
        var result = await receipts.GetOrAdd((view.WorkflowId.Value,view.WorkflowRevision),
            _ => new(() => DispatchAsync(view))).Value.ConfigureAwait(false);
        if (result.Outcome == "Unresolved") throw new InvalidOperationException("ES_DAILY.RECONCILIATION_REQUIRED");
        return result.CommandId;
    }

    public string Verify(IntrinsicTimeStrategyWorkflowView view, Guid receipt)
    {
        if (view.ExecutionGrantId != grant.GrantId || !receipts.TryGetValue((view.WorkflowId.Value,view.WorkflowRevision),out var saved)
            || !saved.IsValueCreated || !saved.Value.IsCompletedSuccessfully || saved.Value.Result.CommandId != receipt ||
            saved.Value.Result.Outcome is not ("Accepted" or "Rejected" or "Refused" or "BusyDropped"))
            throw new InvalidOperationException("ES_DAILY.UNVERIFIED_RESULT");
        return saved.Value.Result.Outcome;
    }

    async Task<EsDailySubmissionResult> DispatchAsync(IntrinsicTimeStrategyWorkflowView view)
    {
        var evidence = view.DailyFuturesEntry?.EsDaily;
        if (evidence == null || !Owns(view.ExecutionGrantId,evidence)) throw new InvalidOperationException("ES_DAILY.OWNER_CHANGED");
        var calculation = Prepare(view,grant,policies,clock.GetUtcNow().UtcDateTime,out var selected);
        var submitted = await Volatile.Read(ref ownerSession).SubmitOpeningAsync(calculation,selected.Strategy).ConfigureAwait(false);
        if(submitted.Outcome!="Accepted")logger?.LogWarning("ES Daily {Strategy} submission {Outcome}: {Reason}. Decision {DecisionId}",
            selected.Strategy,submitted.Outcome,submitted.Category,evidence.Decision.Id);
        if (Volatile.Read(ref ownerSession).ReplayCoordinated)
            await Volatile.Read(ref ownerSession).DrainCommittedAsync(CancellationToken.None).ConfigureAwait(false);
        return submitted.CommandId == Guid.Empty ? submitted with { CommandId = Guid.NewGuid() } : submitted;
    }

    public static TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteRiskManagementPipelineCommand Prepare(
        IntrinsicTimeStrategyWorkflowView view,EsDailyExecutionGrant grant,EsDailyPublishedPortfolioRiskPolicy[] policies,
        DateTime now,out EsDailyPublishedPortfolioRiskPolicy selected)
    {
        var evidence = view.DailyFuturesEntry!.EsDaily!;
        var composition = view.OrderComposition.Result!.ReadCompositionResult();
        var candidate = composition.Candidate ?? throw new InvalidOperationException("ES_DAILY.NO_CANDIDATE");
        selected = policies.Single(x => x.Authority.DeploymentKey == candidate.DeploymentKey);
        if (candidate.PortfolioId != 0 && candidate.PortfolioId != grant.PortfolioId ||
            candidate.FundId != 0 && candidate.FundId != grant.FundId)
            throw new InvalidOperationException("ES_DAILY.WRONG_FUND");
        var selection = view.TradeSelection.Result!.SelectionResult!;
        var intent = selection.SelectedCandidate!;
        if (candidate.DeploymentKey != intent.DeploymentKey || candidate.AssignmentVersion != intent.AssignmentVersion ||
            composition.DecisionContext.SelectionResultHash != view.TradeSelection.Result.PayloadSha256 ||
            candidate.CandidateHash != CompositionHash.Candidate(candidate))
            throw new InvalidOperationException("ES_DAILY.SELECTION_MISMATCH");
        // The neutral catalog index is not a Fund assignment version. Bind a detached risk input to the committed Fund authority.
        var bound = StrategyStageResultEnvelope.CreateSelection(selection with
            { SelectedCandidate = intent with { AssignmentVersion = selected.Authority.AssignmentVersion } });
        composition = composition with { DecisionContext = composition.DecisionContext with { SelectionResultHash = bound.PayloadSha256 } };
        candidate = candidate with { PortfolioId = grant.PortfolioId, FundId = grant.FundId,
            AssignmentVersion = selected.Authority.AssignmentVersion, CandidateHash = "" };
        candidate = candidate with { CandidateHash = CompositionHash.Candidate(candidate) };
        var result = StrategyStageResultEnvelope.CreateComposition(composition with { Candidate = candidate },524288);
        var sized = view with { TradeSelection = view.TradeSelection with { Result = bound }, OrderComposition = view.OrderComposition with { Result = result },
            ExpiresAtUtc = new[] { view.ExpiresAtUtc, evidence.EntryWindowEndUtc, evidence.FlattenAtUtc }.Min() };
        var limits = selected.SizingAuthority.Limits.Select(x => x.ScopeKind == CapacityScopeKind.Fund &&
            x.Measure == CapacityMeasure.GrossContracts && x.Enabled ? x with { Maximum = Math.Min(x.Maximum,1) } : x).ToArray();
        var snapshot = new FinancialAdmissionSnapshot(grant.BookId,grant.PortfolioId,grant.FundId,"Active",true,true,
            selected.Authority,grant.AvailableCash,limits,[],"Emulator",grant.AccountAlias,selected.SizingAuthority.PerTradeLossBudget);
        var calculation = RiskPreparation.Create(sized,RiskParameterSet.Read(selected.PayloadJson),
            new(FinancialReadStatus.Found,snapshot,grant.GrantRevision,now),Guid.NewGuid(),now);
        return calculation;
    }

    public static CapacityRequirements CapitalEnvelope(EsDailyPublishedPortfolioRiskPolicy[] prepared,CapacityUsed[] usage,EsDailyCapitalPolicy? capital,decimal cash,int maximumContracts=15)
    {
        var old=Envelope(prepared,usage);
        if(capital is null)return old;
        if(!capital.IsQualifiedPaperPolicy)throw new InvalidOperationException("ES_DAILY.UNKNOWN_CAPITAL_POLICY");
        var quantity=EsDailyQuantityModel.Size(capital,cash,Math.Min(capital.MaximumContracts,maximumContracts));
        if(quantity==0)throw new InvalidOperationException("ES_DAILY.INSUFFICIENT_BUFFERED_CAPITAL");
        var result=old with{GrossContracts=quantity,MarginFunding=quantity*(Math.Max(capital.AllocationPerContract,capital.InitialMarginPerContract)+EsDailyQuantityModel.Target(capital)),MarginRequirement=quantity*capital.InitialMarginPerContract,FeeReserve=quantity*2m*(capital.CommissionPerSide+capital.SlippagePerSide),VariationReserve=0,SettlementCash=0};
        result=result with{Exposures=old.Exposures.Select(x=>x with{Amount=x.Measure switch{
            CapacityMeasure.GrossContracts=>quantity,CapacityMeasure.SettlementCash=>CapacityAdmissionModel.Funding(result),CapacityMeasure.Margin=>result.MarginRequirement,CapacityMeasure.Delta=>50m*quantity,_=>x.Amount}}).ToArray()};
        return result with{ContentHash=CapacityAdmissionModel.Hash(result)};
    }

    public static CapacityRequirements Envelope(EsDailyPublishedPortfolioRiskPolicy[] prepared,CapacityUsed[]? usage = null)
    {
        if (prepared.Length != 4 || prepared.Select(x => x.Strategy).Distinct().Count() != 4)
            throw new InvalidOperationException("ES_DAILY.FOUR_POLICIES_REQUIRED");
        var policies = prepared.Select(x => RiskParameterSet.Read(x.PayloadJson)).ToArray();
        var underlying=prepared.Select(x => x.SizingAuthority.UnderlyingId).Distinct(StringComparer.Ordinal).Single();
        var margin = policies.Max(x => x.MarginPerGrossContract);
        var fee = policies.Max(x => x.FeePerGrossContract);
        var variation = policies.Max(x => x.VariationReservePerGrossContract);
        var loss = prepared.Min(x => x.SizingAuthority.PerTradeLossBudget);
        var notional = prepared.SelectMany(x => x.SizingAuthority.Limits)
            .Where(x => x.Measure == CapacityMeasure.GrossNotional && x.Enabled).Min(x =>
            {
                var existing = usage?.SingleOrDefault(u => u.ScopeKind == x.ScopeKind && u.ScopeKey == x.ScopeKey &&
                    u.Measure == x.Measure && u.Unit == x.Unit);
                return x.Maximum - (existing == null ? 0 : Math.Abs(existing.Working)+Math.Abs(existing.Held)+Math.Abs(existing.Position));
            });
        notional = decimal.Floor(notional * 100m) / 100m;
        if (notional <= 0) throw new InvalidOperationException("ES_DAILY.NO_NOTIONAL_CAPACITY");
        var exposures = prepared.SelectMany(x => x.SizingAuthority.Limits)
            .Where(x => x.ScopeKind != CapacityScopeKind.Underlying || x.ScopeKey == underlying)
            .DistinctBy(x => (x.ScopeKind,x.ScopeKey,x.Measure,x.Unit))
            .Select(x => new CapacityExposure { ScopeKind = x.ScopeKind, ScopeKey = x.ScopeKey, Measure = x.Measure,
                Unit = x.Unit, MethodVersion = 1, Amount = x.Measure switch
                {
                    CapacityMeasure.SettlementCash => margin + fee + variation,
                    CapacityMeasure.Margin => margin, CapacityMeasure.GrossNotional => notional,
                    CapacityMeasure.LossCharge => loss, CapacityMeasure.PositionSlots or CapacityMeasure.GrossContracts => 1,
                    CapacityMeasure.Delta => 50, CapacityMeasure.Gamma or CapacityMeasure.Vega => 0,
                    _ => throw new InvalidOperationException("ES_DAILY.UNKNOWN_LIMIT")
                }}).ToArray();
        var envelope = new CapacityRequirements { Currency = "USD", MarginFunding = margin, MarginRequirement = margin,
            FeeReserve = fee, VariationReserve = variation, LossCharge = loss, GrossNotional = notional, GrossContracts = 1,
            PositionSlots = 1, AccountingMethodVersion = 1, Exposures = exposures };
        return envelope with { ContentHash = CapacityAdmissionModel.Hash(envelope) };
    }
}
