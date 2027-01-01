using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

namespace Ifm.SnapshotFinancialNormalRoot;

/// <summary>Controlled source facts and runtime configuration have separate owners.
/// Only the contemporaneous financial publication supplies financial authority.</summary>
public static class FinancialPreparedSnapshotCapture
{
 public static ImmutableArray<EsDailyStrategySnapshot> Capture(EsDailySnapshotCaptureTrigger trigger,
  EsDailySnapshotSourceView? sourceView,ImmutableArray<EsDailySnapshotAuxiliaryPublication> prepared,
  IEnumerable<EsDailyAuthorizedSnapshotProjection> runtimeConfigurations,
  EsDailySnapshotAuxiliaryPublication actualFinancial,EsDailyCanonicalLimits limits)
 {
  var preparedInputs=Prepare(trigger,sourceView,prepared,runtimeConfigurations,actualFinancial);
  return EsDailySnapshotCapture.Capture(trigger,preparedInputs.Source,limits,preparedInputs.Publications);
 }
 public sealed record Inputs(EsDailySnapshotSourceView? Source,IReadOnlyList<EsDailySnapshotAuxiliaryPublication> Publications);
 public static Inputs Prepare(EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? sourceView,ImmutableArray<EsDailySnapshotAuxiliaryPublication> prepared,IEnumerable<EsDailyAuthorizedSnapshotProjection> runtimeConfigurations,EsDailySnapshotAuxiliaryPublication actualFinancial)
 {
  var key=EsDailyCapturedRiskAuthorityCodec.ExtensionKey;
  var publications=prepared.Select(p=>p with{Targets=p.Targets.ToImmutableDictionary(t=>t.Key,t=>t.Value with{Extensions=t.Value.Extensions.Remove(key)})}).ToList();
  if(sourceView is not null)sourceView=sourceView with{Targets=sourceView.Targets.ToImmutableDictionary(t=>t.Key,t=>t.Value with{
   Extensions=t.Value.Extensions.Remove(key),FinancialObservation=new(){Status=EsDailyFieldStatus.NotCaptured,
    Reason="Current financial inputs are captured in ES.Daily.CapturedRiskSizingAuthority.v1; supplied legacy financial diagnostics are not reused."}})};
  foreach(var configuration in runtimeConfigurations)
   foreach(var publication in EsDailySnapshotPreparationProjection.CreateIndependent(configuration,trigger))
   {
    // Configuration-only exports have no committed guard/H2 history. Their Missing
    // history markers must not overwrite independently supplied source preparation.
    var targets=publication.Targets.ToImmutableDictionary(t=>t.Key,t=>new EsDailySnapshotAuxiliaryTarget{
     Configuration=t.Value.Configuration,Catalog=t.Value.Catalog,Extensions=t.Value.Extensions.Remove(key)});
    if(targets.Values.Any(t=>t.Configuration is not null||t.Catalog is not null||!t.Extensions.IsEmpty))
     publications.Add(publication with{Targets=targets});
   }
  publications.Add(actualFinancial);
  return new(sourceView,publications);
 }
}
