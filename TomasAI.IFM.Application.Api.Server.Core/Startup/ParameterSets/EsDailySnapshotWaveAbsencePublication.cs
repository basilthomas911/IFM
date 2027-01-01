using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Certifies known absence only from the owning exact original complete-prefix source view. No wave or eligibility decision is created.</summary>
public static class EsDailySnapshotWaveAbsencePublication
{
 public const string Contract="ES.Daily.CertifiedNativeWaveAbsence.v1";
 public static EsDailySnapshotSourceView Apply(EsDailySnapshotSourceView view,EsDailyRetainedSourceFacts facts,bool originalPrefixComplete,EsDailySnapshotCaptureTrigger trigger)
 {
  var ordinal=facts.Frame.OriginalSourceOrdinal;if(!originalPrefixComplete||ordinal is not>0||facts.SourceEpoch==Guid.Empty||facts.AvailableNs<=0||trigger.SourceEpoch!=facts.SourceEpoch.ToString("D")||trigger.SourceOrdinal!=ordinal||trigger.EventNs!=facts.Frame.EventNs||trigger.KnowledgeCutNs is not{} cut||facts.AvailableNs>cut||view.SourceEpoch!=trigger.SourceEpoch||view.SourceOrdinal!=ordinal||view.AvailableNs!=facts.AvailableNs)return view;
  var receipt=new EsDailySourceReceipt{SourceId=EsDailySnapshotCapture.Text(Contract),SourceVersion=EsDailySnapshotCapture.Text(Contract),SourceEpoch=EsDailySnapshotCapture.Text(facts.SourceEpoch.ToString("D")),SourceOrdinal=EsDailySnapshotCapture.Number(ordinal.Value,"recordOrdinal"),KnownThroughOrdinal=EsDailySnapshotCapture.Number(ordinal.Value,"recordOrdinal"),EventNs=EsDailySnapshotCapture.Number(facts.Frame.EventNs,"nanoseconds"),KnownThroughNs=EsDailySnapshotCapture.Number(facts.Frame.EventNs,"nanoseconds"),AvailableNs=EsDailySnapshotCapture.Number(facts.AvailableNs,"nanoseconds"),ClockDomain=EsDailySnapshotCapture.Text(trigger.ClockDomain??"UTC")};
  var absent=new EsDailyField<EsDailyWaveFacts>{Status=EsDailyFieldStatus.NotObserved,KnownThroughWatermark=receipt,Reason="The exact complete original source prefix contains no native directional-change wave through this source ordinal/event time."};
  var targets=view.Targets.ToImmutableDictionary(p=>p.Key,p=>{var s=p.Value;return p.Key switch{
   EsDailyStrategyCode.MorningBull when facts.BullWave is null&&s.MorningBull.Value is{} mb=>s with{SnapshotHash=null,MorningBull=s.MorningBull with{Value=mb with{Wave=absent}}},
   EsDailyStrategyCode.MorningBear when facts.BearWave is null&&s.MorningBear.Value is{} me=>s with{SnapshotHash=null,MorningBear=s.MorningBear with{Value=me with{Wave=absent}}},
   EsDailyStrategyCode.AfternoonBullFade when facts.BullWave is null&&s.AfternoonBullFade.Value is{} ab=>s with{SnapshotHash=null,AfternoonBullFade=s.AfternoonBullFade with{Value=ab with{Wave=absent}}},
   EsDailyStrategyCode.AfternoonBearExtension when facts.BearWave is null&&s.AfternoonBearExtension.Value is{} ae=>s with{SnapshotHash=null,AfternoonBearExtension=s.AfternoonBearExtension with{Value=ae with{Wave=absent}}},_=>s};});return view with{Targets=targets};
 }
}
