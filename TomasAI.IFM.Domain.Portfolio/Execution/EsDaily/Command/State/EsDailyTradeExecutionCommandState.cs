using System.Collections.ObjectModel;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;

/// <summary>Single authoritative submission state; only Apply mutates its business values.</summary>
public sealed class EsDailyTradeExecutionCommandState : BaseEventSourceActorState<EsDailyTradeExecutionCommandState>
{
    public sealed record OpeningAdmissionView(long Revision, bool Armed, int PendingSubmissions, bool ExposureComplete, int SignedPosition);
    OpeningAdmissionView admissionView = new(0, false, 0, false, 0);
    public OpeningAdmissionView AdmissionView => Volatile.Read(ref admissionView);
    void PublishAdmissionView() => Volatile.Write(ref admissionView,
        new(Revision, Armed, holds.Count, Exposure?.CoverageComplete == true, Exposure?.SignedPosition ?? 0));
    readonly Dictionary<Guid, EsDailyExecutionHold> holds = [];
    readonly Dictionary<string, string> consumed = new(StringComparer.Ordinal);
    readonly ReadOnlyDictionary<Guid, EsDailyExecutionHold> holdsView;
    readonly ReadOnlyDictionary<string, string> consumedView;
    public EsDailyTradeExecutionCommandState()
    {
        holdsView = new(holds);
        consumedView = new(consumed);
    }
    public override ActorThreadId Id { get; set; } = default!;
    public long Revision { get; private set; }
    public Guid OwnerGeneration { get; private set; }
    public EsDailyExecutionGrant? Grant { get; private set; }
    public bool Armed { get; private set; }
    public long BrokerOwnerEpoch { get; private set; }
    public EsDailyExposureEvidence? Exposure { get; private set; }
    public IReadOnlyDictionary<Guid, EsDailyExecutionHold> Holds => holdsView;
    public IReadOnlyDictionary<string, string> Consumed => consumedView;

    public static string SourceStream(string lane) => new ActorSubject(ActorType.Command,
        ArmEsDailyExecutionCommand.Actor, ArmEsDailyExecutionCommand.Verb, lane).StreamId;

    /// <summary>Used off-path by the committed source writer, never against a concurrently executing actor.</summary>
    public EsDailyTradeExecutionCheckpointEvent CaptureCheckpoint(string stream, DateTime now) => new()
    {
        Subject = new(ActorType.Event, "EsDailyTradeExecutionCommand", nameof(EsDailyTradeExecutionCheckpointEvent), Grant?.Lane ?? stream),
        Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), AggregateId = stream, ReceivedOn = now,
        SourceRevision = Revision, OwnerGeneration = OwnerGeneration, Grant = Grant, Armed = Armed,
        BrokerOwnerEpoch = BrokerOwnerEpoch, Exposure = Exposure, Holds = holds.Values.ToArray(),
        Consumed = new(consumed, StringComparer.Ordinal)
    };

    /// <summary>Strict keyed recovery: gaps, foreign owners and invalid transitions must never be silently skipped.</summary>
    public void RestoreCommitted(string stream, EsDailyTradeExecutionCheckpointEvent? checkpoint,
        IEnumerable<EsDailyTradeExecutionChangedEvent> tail, long head)
    {
        if (Revision != 0 || Events.Count != 0 || head < 0)
            throw new InvalidOperationException("Recovery requires an empty owner state and a committed head.");
        if (checkpoint is not null)
        {
            if (checkpoint.AggregateId != stream || checkpoint.SourceRevision <= 0 || checkpoint.SourceRevision > head ||
                checkpoint.OwnerGeneration == Guid.Empty || checkpoint.Grant is not { } grant ||
                SourceStream(grant.Lane) != stream || grant.OwnerGeneration != checkpoint.OwnerGeneration ||
                checkpoint.BrokerOwnerEpoch < 0 || checkpoint.BrokerOwnerEpoch == 0 &&
                    (checkpoint.Armed || checkpoint.Holds.Length != 0 || checkpoint.Exposure is not null || checkpoint.Consumed.Count != 0) ||
                checkpoint.Holds.Select(x => x.IntentId).Distinct().Count() != checkpoint.Holds.Length ||
                checkpoint.Holds.Any(x => !checkpoint.Consumed.TryGetValue(x.ConsumptionKey, out var hash) || hash != x.PayloadHash) ||
                checkpoint.Consumed.Count > grant.MaximumConsumedIntents)
                throw new InvalidDataException("Invalid ES/Daily committed checkpoint.");
            Revision = checkpoint.SourceRevision;
            OwnerGeneration = checkpoint.OwnerGeneration;
            Grant = grant;
            Armed = checkpoint.Armed;
            BrokerOwnerEpoch = checkpoint.BrokerOwnerEpoch;
            Exposure = checkpoint.Exposure;
            foreach (var hold in checkpoint.Holds) holds.Add(hold.IntentId, hold);
            foreach (var item in checkpoint.Consumed) consumed.Add(item.Key, item.Value);
        }
        foreach (var change in tail)
            if (change.AggregateId != stream || change.Id == Guid.Empty || !Apply((IEvent)change))
                throw new InvalidDataException("ES/Daily source has a gap, invalid transition or foreign owner.");
        if (Revision != head) throw new InvalidDataException("ES/Daily source does not cover its committed head.");
        RestoreCommittedStreamVersion(head);
        PublishAdmissionView();
    }

    protected override bool Apply(IEvent domainEvent)
    {
        if (domainEvent is not EsDailyTradeExecutionChangedEvent change || change.CommandId == Guid.Empty ||
            change.Revision != Revision + 1 || change.OwnerGeneration == Guid.Empty) return false;
        if (change.Transition is not (EsDailyExecutionTransition.Armed or EsDailyExecutionTransition.RecoveryAdopted or EsDailyExecutionTransition.GrantPrepared) && change.OwnerGeneration != OwnerGeneration) return false;
        switch (change.Transition)
        {
            case EsDailyExecutionTransition.GrantPrepared:
                if (change.Grant is not { CommittedEventId: > 0 } next || next.OwnerGeneration != change.OwnerGeneration ||
                    holds.Count != 0 || Exposure is { SignedPosition: not 0 } ||
                    Grant is { } previous && !TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyExecutionModel
                        .CanReplaceGrant(previous, next, change.Retirement, BrokerOwnerEpoch)) return false;
                Grant = next; OwnerGeneration = next.OwnerGeneration; Armed = false; Exposure = null;
                consumed.Clear();
                break;
            case EsDailyExecutionTransition.RecoveryAdopted:
                if (change.Recovery is not { } recovery || recovery.Grant.OwnerGeneration != change.OwnerGeneration ||
                    recovery.BrokerOwnerEpoch <= BrokerOwnerEpoch || Grant is not null && Grant.GrantId != recovery.Grant.GrantId)
                    return false;
                Grant = recovery.Grant;
                OwnerGeneration = change.OwnerGeneration;
                BrokerOwnerEpoch = recovery.BrokerOwnerEpoch;
                Exposure = recovery.Exposure;
                holds.Clear();
                foreach (var item in recovery.Intents)
                {
                    consumed.TryAdd(item.ConsumptionKey, item.PayloadHash);
                    if (item.PendingHold is { } pending) holds.Add(pending.IntentId, pending);
                }
                Armed = false;
                break;
            case EsDailyExecutionTransition.Armed:
                if (change.Grant is null || change.Grant.OwnerGeneration != change.OwnerGeneration ||
                    Grant is not null && TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialCanonicalHash.Compute(Grant) !=
                        TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialCanonicalHash.Compute(change.Grant) ||
                    change.BrokerOwnerEpoch < BrokerOwnerEpoch || holds.Count != 0) return false;
                Grant = change.Grant;
                OwnerGeneration = change.OwnerGeneration;
                BrokerOwnerEpoch = change.BrokerOwnerEpoch;
                Armed = true;
                break;
            case EsDailyExecutionTransition.Reserved:
                if (change.Hold is not { OrderId: > 0, TradeId: > 0 } hold || !Armed && !hold.IsClosing ||
                    holds.ContainsKey(hold.IntentId) || consumed.ContainsKey(hold.ConsumptionKey)) return false;
                holds.Add(hold.IntentId, hold);
                consumed.Add(hold.ConsumptionKey, hold.PayloadHash);
                break;
            case EsDailyExecutionTransition.Accepted:
            case EsDailyExecutionTransition.Unresolved:
                if (!holds.TryGetValue(change.IntentId, out var current)) return false;
                holds[change.IntentId] = current with { Disposition = change.Transition == EsDailyExecutionTransition.Accepted
                    ? EsDailySubmissionDisposition.Accepted : EsDailySubmissionDisposition.Unresolved };
                if (change.Transition == EsDailyExecutionTransition.Unresolved) Armed = false;
                break;
            case EsDailyExecutionTransition.Refused:
            case EsDailyExecutionTransition.Aborted:
                if (!holds.ContainsKey(change.IntentId)) return false;
                holds.Remove(change.IntentId);
                break;
            case EsDailyExecutionTransition.ExposureAdopted:
                if (change.Exposure is not { CoverageComplete: true } evidence || evidence.BrokerOwnerEpoch != BrokerOwnerEpoch ||
                    !TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyExposureAdvance.IsValid(Exposure, evidence)) return false;
                foreach (var id in evidence.CoveredSubmissionIds) holds.Remove(id);
                BrokerOwnerEpoch = evidence.BrokerOwnerEpoch;
                Exposure = evidence;
                break;
            case EsDailyExecutionTransition.Disarmed:
                Armed = false;
                break;
            default: return false;
        }
        Revision = change.Revision;
        PublishAdmissionView();
        return true;
    }
}

