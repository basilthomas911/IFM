using System.Collections.Immutable;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

public sealed record EsDailyPreparationKey(string Scope, string Contract, DateOnly Session, string RecipeHash,
    string SourceLineage, string CalculatorIdentity, string HistoryFenceHash, string ReferenceHash);
public sealed record EsDailyPreparedHistoryTarget(EsDailyStrategyCode Target, string State,
    EsDailyGuardCutoffs? Guard, EsDailyPreparedH2? H2, string Reason);
public sealed record EsDailyPreparedH2(bool Qualified, int PriorSessions, int Resolved, int Failed,
    double? Severity, ImmutableArray<Guid> CompletionEvents, long MaximumSourceNs,bool? SourceSessionsComplete=null);
public sealed record EsDailyPreparedSession(DateOnly Date,string? SessionId,bool Eligible,bool? Complete,Guid CompletionEventId,
 long CompletionEventLogId,long CompletionStreamVersion,long SourceOrdinal,long CompletedThroughNs,
 int BullResolved,int BullFailed,int BearResolved,int BearFailed);
public sealed record EsDailyPreparedHistoryPublication(EsDailyPreparationKey Key, string HistoryBytesHash,
    ImmutableArray<DateOnly> GuardRoster, ImmutableArray<DateOnly> H2Roster,
    ImmutableArray<EsDailyPreparedHistoryTarget> Targets, long AvailableNs, long EffectiveFromNs,
    ImmutableArray<DateOnly> GuardEligibleRoster=default, int GuardSamples=0, int GuardDownsideSamples=0, long GuardMaximumSourceNs=0,string? GuardSourceHash=null,string? H2SourceHash=null,ImmutableArray<EsDailyPreparedSession> SourceSessions=default,bool? GuardSessionsComplete=null);

/// <summary>Bounded immutable feature cache; invoked by preparation owners only, never by signal capture/operators.</summary>
public sealed class EsDailySnapshotPreparation(int capacity)
{
    readonly object gate = new();
    readonly Dictionary<(EsDailyPreparationKey, string), EsDailyPreparedHistoryPublication> cache = new();
    readonly Queue<(EsDailyPreparationKey, string)> order = new();
    readonly Dictionary<(EsDailyPreparationKey, string), EsDailyGuardCutoffs> guards = new();
    readonly Queue<(EsDailyPreparationKey, string)> guardOrder = new();
    public int CalculationCount { get; private set; }
    public int GuardCalculationCount { get; private set; }

    public EsDailyPreparedHistoryPublication Prepare(EsDailyPreparationKey key, EsDailyHistoryDefinition history,
        ImmutableArray<DateOnly> guardRoster, ImmutableArray<DateOnly> h2Roster, long availableNs, long effectiveFromNs)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        // Freeze owning checkpoint once before any calculation; later caller mutation cannot alter publication.
        var bytes = MessagePackSerializer.Serialize(history);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var frozen = MessagePackSerializer.Deserialize<EsDailyHistoryDefinition>(bytes);
        lock (gate)
        {
            var identity = (key, hash);
            if (cache.TryGetValue(identity, out var existing))
            {
                if (!existing.GuardRoster.SequenceEqual(guardRoster) || !existing.H2Roster.SequenceEqual(h2Roster))
                    throw new InvalidOperationException("ES_DAILY.PREPARATION_ROSTER_IDENTITY_CONFLICT");
                return existing;
            }
            if (key.SourceLineage != frozen.Id.SourceLineage)
                throw new InvalidOperationException("ES_DAILY.PREPARATION_SOURCE_LINEAGE_CONFLICT");
            CalculationCount++;
            var sourceSessions=frozen.Sessions.Select(session=>{
                var complete=frozen.Id.IsValid&&session.SourceLineage==frozen.Id.SourceLineage&&!string.IsNullOrWhiteSpace(session.Contract)&&session.CompletionEventId!=Guid.Empty&&session.CompletionEventLogId>0&&session.CompletionStreamVersion>0&&session.SourceOrdinal>0&&session.CompletedThroughNs>0;
                var id=complete?new EsDailySessionEntityId(frozen.Id.ScopeId,session.Date,session.Contract,session.SourceLineage).Format():null;
                int Resolved(EsDailyHistoryClock clock,int direction)=>session.Waves.Count(w=>w.Clock==clock&&w.Direction==direction&&w.Resolved);
                int Failed(EsDailyHistoryClock clock,int direction)=>session.Waves.Count(w=>w.Clock==clock&&w.Direction==direction&&w.Resolved&&!w.ReachedExtension);
                return new EsDailyPreparedSession(session.Date,id,session.Eligible,complete?true:null,session.CompletionEventId,session.CompletionEventLogId,session.CompletionStreamVersion,session.SourceOrdinal,session.CompletedThroughNs,Resolved(EsDailyHistoryClock.Bull,1),Failed(EsDailyHistoryClock.Bull,1),Resolved(EsDailyHistoryClock.Bear,-1),Failed(EsDailyHistoryClock.Bear,-1));
            }).ToImmutableArray();
            bool Complete(IReadOnlyList<DateOnly> dates)=>dates.All(date=>sourceSessions.Any(s=>s.Date==date&&s.Complete==true));
            var guardSource=new EsDailyHistoryDefinition(frozen.Id,0,frozen.Sessions.Where(s=>guardRoster.Contains(s.Date)).ToArray(),[]);
            var guardSourceHash=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((guardSource,guardRoster.ToArray()))));
            var h2Source=new EsDailyHistoryDefinition(frozen.Id,0,frozen.Sessions.Where(s=>h2Roster.Contains(s.Date)).Select(s=>s with{MorningRows=[]}).ToArray(),[]);
            var h2SourceHash=Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((h2Source,h2Roster.ToArray()))));
            var targets = ImmutableArray.CreateBuilder<EsDailyPreparedHistoryTarget>(4);
            foreach (var target in Enum.GetValues<EsDailyStrategyCode>())
            {
                if (target == EsDailyStrategyCode.MorningBear)
                { targets.Add(new(target, "NotRequired", null, null, "Morning Bear has no guard or H2 requirement.")); continue; }
                EsDailyPreparedH2? h2Result = null;
                EsDailyGuardCutoffs? guardResult = null;
                var reasons = new List<string>();
                try
                {
                    var h2 = EsDailyHistoryCalculations.FailureContext(frozen, key.Session, h2Roster,
                        target == EsDailyStrategyCode.AfternoonBearExtension ? EsDailyHistoryClock.Bear : EsDailyHistoryClock.Bull,
                        target == EsDailyStrategyCode.AfternoonBearExtension ? -1 : 1);
                    h2Result = new(h2.Qualified, h2.PriorSessions, h2.Resolved, h2.Failed, h2.Severity,
                        h2.CompletionEvents.ToImmutableArray(), h2.MaximumSourceNs,Complete(h2Roster));
                    if(!Complete(h2Roster))reasons.Add("ES_DAILY.H2_COMMITTED_SESSION_RECEIPTS_UNAVAILABLE");
                }
                catch (Exception error) when (error is InvalidOperationException or ArgumentException)
                { reasons.Add(error.Message); }
                if (target == EsDailyStrategyCode.MorningBull)
                {
                    try
                    {
                        var month = new DateOnly(key.Session.Year, key.Session.Month, 1);
                        var guardInput = new EsDailyHistoryDefinition(frozen.Id, 0, frozen.Sessions.Where(s => guardRoster.Contains(s.Date)).ToArray(), []);
                        var guardHash = Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize((guardInput, guardRoster.ToArray()))));
                        var guardIdentity = (key with { Session = month, HistoryFenceHash = guardHash }, guardHash);
                        if (!guards.TryGetValue(guardIdentity, out guardResult))
                        {
                            guardResult = EsDailyHistoryCalculations.Guard(frozen, month, guardRoster);
                            GuardCalculationCount++;
                            guards.Add(guardIdentity, guardResult); guardOrder.Enqueue(guardIdentity);
                            while (guards.Count > capacity) guards.Remove(guardOrder.Dequeue());
                        }
                    }
                    catch (Exception error) when (error is InvalidOperationException or ArgumentException)
                    { reasons.Add(error.Message); }
                    if(!Complete(guardRoster))reasons.Add("ES_DAILY.GUARD_COMMITTED_SESSION_RECEIPTS_UNAVAILABLE");
                }
                targets.Add(new(target, reasons.Count == 0 ? "Ready" : "Incomplete", guardResult, h2Result,
                    reasons.Count == 0 ? "Prepared from exact committed history; H2 qualification is explicit." : string.Join("; ", reasons)));
            }
            var guardSessions = frozen.Sessions.Where(s => guardRoster.Contains(s.Date) && s.Eligible).ToArray();
            var guardRows = guardSessions.SelectMany(s => s.MorningRows).ToArray();
            var result = new EsDailyPreparedHistoryPublication(key, hash, guardRoster, h2Roster,
                targets.ToImmutable(), availableNs, effectiveFromNs, guardSessions.Select(s=>s.Date).ToImmutableArray(), guardRows.Length,
                guardRows.Count(r=>r.First15DownsideT.HasValue), guardSessions.Select(s=>s.CompletedThroughNs).DefaultIfEmpty().Max(),guardSourceHash,h2SourceHash,sourceSessions,Complete(guardRoster));
            cache.Add(identity, result); order.Enqueue(identity);
            while (cache.Count > capacity) cache.Remove(order.Dequeue());
            return result;
        }
    }
}
