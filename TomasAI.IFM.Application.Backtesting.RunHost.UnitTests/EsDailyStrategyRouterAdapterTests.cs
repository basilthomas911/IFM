using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;
public sealed class EsDailyStrategyRouterAdapterTests
{
 static readonly Guid Owner=Guid.Parse("dc51073c-1253-4e56-86e4-09b0e214e699");
 static long Ns(string t)=>(DateTimeOffset.Parse("2026-11-09T"+t+"-05:00",System.Globalization.CultureInfo.InvariantCulture).UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
 static EsDailyField<T> F<T>(T v)where T:class=>EsDailyField<T>.Present(v);
 static EsDailyField<EsDailyNumber> N(long n)=>EsDailySnapshotCapture.Number(n,"nanoseconds");
 static EsDailyField<EsDailyNumber> D(double n)=>F(new EsDailyNumber(EsDailyNumericType.Float64,"points","Test",BitsHex:BitConverter.DoubleToUInt64Bits(n).ToString("x16")));
 internal static EsDailyInstrumentSession Session()=>new(){Contract=F("ES20261218"),ValueDate=F("2026-11-09"),IsTradingSession=F(new EsDailyFlag(true)),RthStartNs=N(Ns("09:30:00")),RthEndNs=N(Ns("16:00:00")),FlattenNs=N(Ns("15:45:00"))};
 internal static EsDailySnapshotCaptureTrigger Trigger(string time="09:30:00",long ordinal=2)=>new("RouterTests","run-one",Guid.NewGuid(),"epoch",ordinal,Ns(time),Ns(time),InstrumentFacts:F(Session()),SignalCreatedNs:Ns(time),GeneratedNs:Ns(time));
 static EsDailyStrategySnapshot Facts(EsDailySnapshotCaptureTrigger t,EsDailyStrategyCode s)
 {
  var bull=s is EsDailyStrategyCode.MorningBull or EsDailyStrategyCode.AfternoonBullFade;
  var wave=F(new EsDailyWaveFacts{ClockId=F(bull?"bull":"bear"),Direction=F(bull?"Up":"Down"),Dc=F(new EsDailyEventFact{SourceOrdinal=N(1)}),DcInRth=F(new EsDailyFlag(false))});
  return new(){Identity=EsDailyRuntimeCaptureOwner.FactsIdentity(t,s),InstrumentSession=F(Session()),Configuration=F(new EsDailyResolvedConfiguration{Enabled=F(new EsDailyFlag(true))}),DcIndicators=F(new EsDailyIndicatorFacts{Warm=F(new EsDailyFlag(true)),Valid=F(new EsDailyFlag(true)),Ema20=D(bull?102:100),Ema50=D(101),Ema200=D(bull?100:102)}),MorningBull=s==EsDailyStrategyCode.MorningBull?F(new EsDailyMorningBullPayload{Wave=wave}):new(),MorningBear=s==EsDailyStrategyCode.MorningBear?F(new EsDailyMorningBearPayload{Wave=wave}):new(),AfternoonBullFade=s==EsDailyStrategyCode.AfternoonBullFade?F(new EsDailyAfternoonBullFadePayload{Wave=wave}):new(),AfternoonBearExtension=s==EsDailyStrategyCode.AfternoonBearExtension?F(new EsDailyAfternoonBearExtensionPayload{Wave=wave}):new()};
 }
 internal static EsDailyTypedSnapshotInputs Inputs(EsDailySnapshotCaptureTrigger t,params EsDailyStrategyCode[] targets)=>new(new(t.SourceEpoch!,t.SourceOrdinal!.Value,t.KnowledgeCutNs!.Value,targets.ToImmutableDictionary(x=>x,x=>Facts(t,x))),[]){FinancialExecutionDisabled=true,EnabledStrategies=targets.Aggregate(EsDailyEnabledStrategies.None,(m,x)=>m|(EsDailyEnabledStrategies)(1<<(int)x))};
 internal static EsDailyWaveFinancialInput Financial(long rev=1)=>new(){PositionState=EsDailyWavePositionState.Flat,AdmissionState=EsDailyStrategyAdmissionState.Normal,FinancialRevision=17,AdmissionRevision=rev,TradingValueDate=new(2026,11,9),RuntimeId="run-one",Broker="Emulator",Account="paper",OwnerGeneration=Owner,Contract="ES20261218",SignedQuantity=0};
 [Theory][InlineData(EsDailyStrategyCode.MorningBull,"09:30:00")][InlineData(EsDailyStrategyCode.MorningBear,"09:30:00")][InlineData(EsDailyStrategyCode.AfternoonBullFade,"13:30:00")][InlineData(EsDailyStrategyCode.AfternoonBearExtension,"15:00:00")]
 public void Actual_target_is_selected_without_unrelated_target_facts(EsDailyStrategyCode s,string time){var t=Trigger(time);var r=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,Inputs(t,s)).Runtime;Assert.Equal(EsDailyRouteKind.Selected,r.Group.Routing!.Kind);Assert.Equal(s,r.Group.Routing.Strategy);Assert.Single(r.Group.Snapshots);Assert.All(r.Decisions,d=>Assert.Equal(s,d.Snapshot.Strategy));Assert.Equal("RD.ROUTER_SELECTED",r.Decisions[0].ReasonCode);}
 [Fact] public void Missing_financial_is_not_flat(){var t=Trigger();var r=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,Inputs(t,EsDailyStrategyCode.MorningBull) with{FinancialExecutionDisabled=false}).Runtime;Assert.Equal(EsDailyRouteKind.Error,r.Group.Routing!.Kind);Assert.Empty(r.Group.Snapshots);Assert.Empty(r.Decisions);}
 [Fact] public void Midday_none_has_no_snapshot_or_operator_decisions(){var t=Trigger("12:00:00");var r=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,Inputs(t)).Runtime;Assert.Equal(EsDailyRouteKind.None,r.Group.Routing!.Kind);Assert.Empty(r.Group.Snapshots);Assert.Empty(r.Decisions);}
 [Fact] public void Foreign_first_run_cannot_self_bind(){var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull) with{FinancialExecutionDisabled=false,WaveFinancialInput=Financial() with{RuntimeId="foreign"}};Assert.Equal(EsDailyRouteKind.Error,new EsDailyTypedWorkflowSession(()=>1).Route(t,i).Kind);}
 [Fact] public void Admission_revision_advances_while_ledger_revision_is_unchanged(){var s=new EsDailyTypedWorkflowSession(()=>1);var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull) with{FinancialExecutionDisabled=false,WaveFinancialInput=Financial()};Assert.True(s.Route(t,i).IsSelected);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,s.Route(t,i with{WaveFinancialInput=Financial(2) with{PositionState=EsDailyWavePositionState.OpeningPending,EsPendingOperationCount=1,OpeningOperationId=Guid.NewGuid()}}).Kind);Assert.True(s.Route(t,i with{WaveFinancialInput=Financial(3)}).IsSelected);}
 [Fact] public void Pending_needs_no_native_source_facts(){var t=Trigger();var i=new EsDailyTypedSnapshotInputs(null,[]){WaveFinancialInput=Financial() with{PositionState=EsDailyWavePositionState.OpeningPending,EsPendingOperationCount=1}};var request=EsDailyStrategyRoutingAdapter.BuildInput(t,i,Owner);Assert.Equal(EsDailyRouterFactState.Missing,request.Bull.State);Assert.Equal(EsDailyRouteKind.BlockedNoTrade,EsDailyStrategyRouter.Route(request).Kind);}
 [Fact] public void Wave_id_uses_original_epoch_clock_DCordinal(){var t=Trigger();var request=EsDailyStrategyRoutingAdapter.BuildInput(t,Inputs(t,EsDailyStrategyCode.MorningBull),Owner);Assert.Equal("epoch|bull|1",request.Bull.WaveId);Assert.False(request.Bull.DcInRegularSession);Assert.True(EsDailyStrategyRouter.Route(request).IsSelected);}
 [Fact] public void Management_has_only_actual_prefix_and_no_opening_proposal(){var t=Trigger("12:00:00");var i=Inputs(t,EsDailyStrategyCode.MorningBull) with{EnabledStrategies=EsDailyEnabledStrategies.None,FinancialExecutionDisabled=false,WaveFinancialInput=Financial() with{PositionState=EsDailyWavePositionState.Open,SignedQuantity=1,EsOpenPositionCount=1,OwnedStrategy=EsDailyStrategyCode.MorningBull,OwnerClockId="bull",OwnerWaveId="epoch|bull|1",OwnerPolicyVersion="policy-v1"}};var r=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,i).Runtime;Assert.Equal(EsDailyRoutePurpose.ManageExisting,r.Group.Routing!.Purpose);Assert.Single(r.Group.Snapshots);Assert.Equal(3,r.Decisions.Length);Assert.Equal("TS.MANAGE_EXISTING_NO_ACTION",r.Decisions[^1].ReasonCode);Assert.Null(r.Decisions[^1].Payload);}
 [Fact] public void Binary64_original_ordering_is_not_decimal_rounded(){var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull);var f=i.Source!.Targets[EsDailyStrategyCode.MorningBull];f=f with{DcIndicators=F(f.DcIndicators.Value! with{Ema20=D(Math.BitIncrement(100)),Ema50=D(100),Ema200=D(Math.BitDecrement(100))})};i=i with{Source=i.Source with{Targets=i.Source.Targets.SetItem(EsDailyStrategyCode.MorningBull,f)}};Assert.True(new EsDailyTypedWorkflowSession(()=>1).Route(t,i).IsSelected);}
 [Theory][InlineData("09:30:00",1)][InlineData("12:00:00",0)]
 public void Actual_financial_authority_refresh_accepts_selected_or_empty_subset(string time,int count)
 {var t=Trigger(time);var r=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,Inputs(t,EsDailyStrategyCode.MorningBull),refreshFinancialAuthority:true).Runtime;Assert.Equal(count,r.SnapshotCount);}
 [Fact] public void Mismatched_source_cut_cannot_route_using_a_later_wave()
 {var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull);i=i with{Source=i.Source! with{SourceOrdinal=3}};var r=new EsDailyTypedWorkflowSession(()=>1).Route(t,i);Assert.Equal(EsDailyRouteKind.Error,r.Kind);Assert.Equal("ROUTING_WAVE_UNAVAILABLE",r.Code);}
 [Fact] public void Recorded_source_datetime_and_financial_view_are_immutable()
 {var t=Trigger();var view=Financial();var input=Inputs(t,EsDailyStrategyCode.MorningBull) with{FinancialExecutionDisabled=false,WaveFinancialInput=view};var result=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,input).Runtime;Assert.Equal(t.OriginalTriggerId,result.Group.Trigger.OriginalTriggerId);Assert.Equal(t.SignalCreatedNs,result.Group.Trigger.SignalCreatedNs);Assert.Same(view,result.Group.Snapshots.Single().Facts.WaveFinancialInput);Assert.Null(result.Group.Snapshots.Single().Facts.SnapshotHash);}

 [Fact] public void Foreign_first_publication_does_not_poison_active_cache_binding()
 {var t=Trigger();var session=new EsDailyTypedWorkflowSession(()=>1);var i=Inputs(t,EsDailyStrategyCode.MorningBull) with{FinancialExecutionDisabled=false,WaveFinancialInput=Financial() with{RuntimeId="foreign",OwnerGeneration=Guid.NewGuid()}};Assert.Equal(EsDailyRouteKind.Error,session.Route(t,i).Kind);Assert.True(session.Route(t,i with{WaveFinancialInput=Financial()}).IsSelected);}

 [Fact] public void Missing_enabled_configuration_cannot_become_selected()
 {var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull);var f=i.Source!.Targets[EsDailyStrategyCode.MorningBull] with{Configuration=new()};i=i with{Source=i.Source with{Targets=i.Source.Targets.SetItem(EsDailyStrategyCode.MorningBull,f)}};var r=new EsDailyTypedWorkflowSession(()=>1).Route(t,i);Assert.Equal(EsDailyRouteKind.Error,r.Kind);Assert.Equal("CONFIGURATION_ENABLEMENT_UNAVAILABLE",r.Code);}
 [Theory][InlineData(true)][InlineData(false)]
 public void Foreign_or_future_configuration_cannot_hide_matching_strategy(bool foreign)
 {var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull);var disabled=new EsDailySnapshotAuxiliaryPublication(t.Namespace,foreign?"another-run":t.EvaluationScopeId,"ES20261218","2026-11-09","WrongConfiguration",foreign?t.EventNs!.Value:t.EventNs!.Value+1,0,ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>.Empty.Add(EsDailyStrategyCode.MorningBull,new(){Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(new(){Enabled=EsDailyField<EsDailyFlag>.Present(new(false))})}));i=i with{Publications=new[]{disabled}};Assert.Equal(EsDailyStrategyCode.MorningBull,new EsDailyTypedWorkflowSession(()=>1).Route(t,i).Strategy);}
 [Fact] public void Contract_date_only_envelope_preserves_retained_calendar_in_routing_and_snapshot()
 {var t=Trigger() with{InstrumentFacts=EsDailyField<EsDailyInstrumentSession>.Present(new(){Contract=EsDailyField<string>.Present("ES20261218"),ValueDate=EsDailyField<string>.Present("2026-11-09")})};var i=Inputs(t,EsDailyStrategyCode.MorningBull);var r=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,i).Runtime;Assert.True(r.Group.Routing!.IsSelected);Assert.Equal(EsDailyFieldStatus.Present,r.Group.Snapshots.Single().Facts.InstrumentSession.Value!.FlattenNs.Status);Assert.Contains("09:30:00.0000000 ET",r.Group.Routing.Description);Assert.Contains("[09:30, 11:00)",r.Group.Routing.Description);}

 [Fact] public void Conflicting_retained_contract_is_error_instead_of_silent_overlay()
 {var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull);t=t with{InstrumentFacts=EsDailyField<EsDailyInstrumentSession>.Present(Session() with{Contract=EsDailyField<string>.Present("ES20270319")})};var r=new EsDailyTypedWorkflowSession(()=>1).Route(t,i);Assert.Equal("SOURCE_SCOPE_CONFLICT",r.Code);Assert.Equal(EsDailyRouteKind.Error,r.Kind);Assert.Contains("ES20261218",r.Description);Assert.Contains("ES20270319",r.Description);}
 [Fact] public void Conflicting_retained_value_date_is_error_instead_of_silent_overlay()
 {var t=Trigger();var i=Inputs(t,EsDailyStrategyCode.MorningBull);var f=i.Source!.Targets[EsDailyStrategyCode.MorningBull];f=f with{InstrumentSession=EsDailyField<EsDailyInstrumentSession>.Present(f.InstrumentSession.Value! with{ValueDate=EsDailyField<string>.Present("2026-11-06")})};i=i with{Source=i.Source with{Targets=i.Source.Targets.SetItem(EsDailyStrategyCode.MorningBull,f)}};Assert.Equal("SOURCE_SCOPE_CONFLICT",new EsDailyTypedWorkflowSession(()=>1).Route(t,i).Code);}

 [Theory][InlineData("13:30:00")][InlineData("14:59:59.9999999")]
 public void Shared_afternoon_mask_reads_only_the_two_afternoon_clock_families(string time)
 {
  var t=Trigger(time);var input=Inputs(t,EsDailyStrategyCode.AfternoonBullFade,EsDailyStrategyCode.AfternoonBearExtension);var targets=input.Source!.Targets;
  var bull=targets[EsDailyStrategyCode.AfternoonBullFade];bull=bull with{AfternoonBullFade=F(bull.AfternoonBullFade.Value! with{Wave=F(bull.AfternoonBullFade.Value!.Wave.Value! with{ClockId=F("actual-afternoon-bull")})})};
  var bear=targets[EsDailyStrategyCode.AfternoonBearExtension];bear=bear with{AfternoonBearExtension=F(bear.AfternoonBearExtension.Value! with{Wave=F(bear.AfternoonBearExtension.Value!.Wave.Value! with{ClockId=F("actual-afternoon-bear")})})};
  targets=targets.SetItem(EsDailyStrategyCode.AfternoonBullFade,bull).SetItem(EsDailyStrategyCode.AfternoonBearExtension,bear);
  foreach(var pair in Inputs(t,EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear).Source!.Targets)targets=targets.Add(pair.Key,pair.Value with{DcIndicators=new()});
  input=input with{Source=input.Source with{Targets=targets}};var routed=EsDailyStrategyRoutingAdapter.BuildInput(t,input,Guid.NewGuid());
  Assert.Equal("actual-afternoon-bull",routed.Bull.ClockId);Assert.Equal("actual-afternoon-bear",routed.Bear.ClockId);
  var evaluated=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,input).Runtime;Assert.Equal("AMBIGUOUS_SELECTION",evaluated.Group.Routing!.Code);Assert.Empty(evaluated.Group.Snapshots);Assert.Empty(evaluated.Decisions);
 }
 [Theory][InlineData("13:30:00")][InlineData("14:59:59.9999999")][InlineData("15:00:00")]
 public void Bear_extension_is_selected_early_without_unrelated_morning_or_disabled_bull_data(string time)
 {
  var t=Trigger(time);var result=new EsDailyTypedWorkflowSession(()=>1).Evaluate(t,Inputs(t,EsDailyStrategyCode.AfternoonBearExtension)).Runtime;
  Assert.Equal(EsDailyStrategyCode.AfternoonBearExtension,result.Group.Routing!.Strategy);Assert.Single(result.Group.Snapshots);Assert.All(result.Decisions,d=>Assert.Equal(EsDailyStrategyCode.AfternoonBearExtension,d.Snapshot.Strategy));
 }

}
