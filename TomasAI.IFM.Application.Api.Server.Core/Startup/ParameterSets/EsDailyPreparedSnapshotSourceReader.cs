using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Independent memory-only views. Native absence is never replaced by a fabricated source key.</summary>
public sealed class EsDailyPreparedSnapshotSourceReader(EsDailyRetainedSnapshotSourceReader native,
 EsDailySnapshotPreparationMemory preparation,EsDailySnapshotFinancialMemory financial,EsDailySnapshotMarketMemory? market=null,
 TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.MarketConditionCalendarFactsCache? calendar=null,
 TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyCanonicalLimits? limits=null) : IEsDailySnapshotSourceViewReader
{
 public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>native.Read(trigger);
 public ImmutableArray<EsDailySnapshotAuxiliaryPublication> ReadAuxiliary(EsDailySnapshotCaptureTrigger trigger)
 {
  var contract=trigger.InstrumentFacts?.Value?.Contract.Value;
  var session=trigger.InstrumentFacts?.Value?.ValueDate.Value;
  if(string.IsNullOrEmpty(contract)||!DateOnly.TryParseExact(session,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))return [];
  preparation.Schedule(contract,date);
  var request=new EsDailyFinancialPublicationRequest(trigger.Namespace,trigger.EvaluationScopeId,contract,date);financial.Schedule(request);
  if(trigger.KnowledgeCutNs is not {} cut)return [];
  var publications=preparation.ReadRetained(contract,date,cut);
  var output=ImmutableArray.CreateBuilder<EsDailySnapshotAuxiliaryPublication>();
  foreach(var publication in publications)output.AddRange(EsDailySnapshotPreparationProjection.CreateIndependent(publication,trigger));
  if(financial.Read(request,cut) is {} financialPublication)output.Add(financialPublication);
  if(market?.Read(trigger,contract,date,cut) is {} marketPublication)output.Add(marketPublication);
  if(calendar is not null&&limits is not null&&EsDailySnapshotCalendarPublication.Read(calendar,trigger,contract,date,output,limits) is {} calendarPublication)output.Add(calendarPublication);
  return output.ToImmutable();
 }
}
