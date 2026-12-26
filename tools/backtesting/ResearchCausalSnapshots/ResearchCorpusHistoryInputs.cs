using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
namespace Ifm.ResearchCausalSnapshots;
public sealed record ResearchSessionPriorHistory(ResearchFrozenGuardProjection Guard,EsDailyFailureContext BullH2,EsDailyFailureContext BearH2,EsDailyHistorySession[] PriorH2Sessions);
public sealed class ResearchCorpusHistoryInputs
{
 readonly ResearchArchivedFeatureSession[] sessions;readonly ResearchPinnedInput folds;readonly DateOnly firstRaw;readonly string hash;
 public ResearchCorpusHistoryInputs(ResearchPinnedInput originalSourceHistoryProjection,ResearchPinnedInput originalFrozenFolds,DateOnly firstRawSession){sessions=JsonSerializer.Deserialize<ResearchArchivedFeatureSession[]>(ResearchCorpusScope.ReadPinned(originalSourceHistoryProjection,67_108_864))??throw new InvalidDataException("RESEARCH.HISTORY.SOURCE_PROJECTION_REQUIRED");if(sessions.Length is<1 or>1000||sessions.Select(s=>s.Summary.Date).Distinct().Count()!=sessions.Length||sessions.Min(s=>s.Summary.Date)!=firstRawSession)throw new InvalidDataException("RESEARCH.HISTORY.EXACT_SOURCE_SCOPE_REQUIRED");folds=originalFrozenFolds;firstRaw=firstRawSession;hash=originalSourceHistoryProjection.Sha256;}
 public ResearchSessionPriorHistory ForSession(DateOnly date,string contract,long firstSourceNs){if(!sessions.Any(s=>s.Summary.Date==date&&s.Summary.Contract==contract))throw new InvalidDataException("RESEARCH.HISTORY.EXACT_TARGET_SESSION_CONTRACT_REQUIRED");var prior=sessions.Where(s=>s.Summary.Date<date&&s.Summary.Eligible).OrderByDescending(s=>s.Summary.Date).Take(5).Select(s=>s.Summary).OrderBy(s=>s.Date).ToArray();if(prior.Any(s=>s.CompletedThroughNs>=firstSourceNs))throw new InvalidDataException("RESEARCH.HISTORY.FUTURE_PRIOR_SOURCE");var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(hash+"/"+date)).AsSpan(0,16));var state=new EsDailyHistoryDefinition(new(id,"RawWithInitialBarCalibration.v1"),0,prior,[]);var roster=prior.Select(s=>s.Date).ToArray();var bull=EsDailyHistoryCalculations.FailureContext(state,date,roster,EsDailyHistoryClock.Bull,1);var bear=EsDailyHistoryCalculations.FailureContext(state,date,roster,EsDailyHistoryClock.Bear,-1);var guard=ResearchFrozenGuardCalibration.Read(new(1,"Ticks","Bull",new(date.Year,date.Month,1),firstRaw,firstSourceNs,firstSourceNs-1,folds));return new(guard,bull,bear,prior);}
}
