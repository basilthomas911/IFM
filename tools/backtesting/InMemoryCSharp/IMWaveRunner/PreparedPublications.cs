using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.InMemoryCSharp;
public sealed record PreparedFeedPublication(long RawOrdinal,long EventNs,long AvailableNs,long Sequence,bool Healthy,string Generation);
public sealed record PreparedCohortPublication(long BarEndNs,long PublishedNs,long AvailableNs,long Sequence,double Atr14,double Ema20,double Ema50,double Ema200,string Id);
public sealed record PreparedPublicationDocument(string Schema,string Classification,string Meaning,string CaseSha256,string SourceSha256,string CalibrationSha256,string Contract,string Session,ImmutableArray<string> Families,EsDailyIndicatorFacts InitialCohort,ImmutableArray<PreparedFeedPublication> Feed,ImmutableArray<PreparedCohortPublication> Cohorts);
/// <summary>Explicit authored synthetic inputs, frozen before replay; no current-clock refresh.</summary>
public sealed partial class PreparedPublicationDataset
{
 public const string Version="IFM.InMemoryCSharp.PreparedPublications.v2";
 public PreparedPublicationDocument Document{get;}public string Sha256{get;}
 readonly ImmutableArray<EsDailyIndicatorFacts> cohorts;
 PreparedPublicationDataset(PreparedPublicationDocument document,string hash){Document=document;Sha256=hash;cohorts=document.Cohorts.Select((p,i)=>i==0?document.InitialCohort:Cohort(p)).ToImmutableArray();}
 static JsonSerializerOptions Options()=>new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=24};
}
