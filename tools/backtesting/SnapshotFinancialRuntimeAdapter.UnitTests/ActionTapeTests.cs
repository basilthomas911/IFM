using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialRuntimeAdapter;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed partial class ActionTapeTests
{
 const long Available=1793802780000001000;
 static ImmutableArray<EsDailyStrategySnapshot> Inputs(){var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!Directory.Exists(Path.Combine(root.FullName,"tools/backtesting/fixtures")))root=root.Parent;using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root!.FullName,"tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json")));return JsonSerializer.Deserialize<ImmutableArray<EsDailyStrategySnapshot>>(doc.RootElement.GetProperty("snapshots").GetRawText(),EsDailySnapshotJson.CreateOptions());}
 static FinancialOwnedSubject Subject()=>new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"declared-source","1","1","paper","ES20261218");
 static WorkerPinnedFile Pin(string name)=>new("C:/declared-data/"+name,1,new('a',64));
 static FinancialSnapshotActionTape Tape(FinancialOwnedSubject subject,ImmutableArray<EsDailyStrategySnapshot> input)=>new(1,"FinancialSnapshotActionTape.v1","SyntheticControlled",subject,Pin("input.json"),Pin("source.dbn"),[new(Guid.NewGuid(),1407,Available,0,input[0].Identity.GroupId,"ExplicitSnapshotCaseAction")]);
 static FinancialSnapshotActionPlan Validate(FinancialSnapshotActionTape t,ImmutableArray<EsDailyStrategySnapshot> s)=>FinancialSnapshotActionPlan.Validate(t,t.Subject,Pin("input.json"),Pin("source.dbn"),1710,s);
 [Fact]public void Four_strategy_inputs_emit_only_at_the_exact_source_cut(){var s=Inputs();var p=Validate(Tape(Subject(),s),s);Assert.Empty(p.AtActuallyAppliedSource(1406,Available-1));Assert.Equal(4,p.AtActuallyAppliedSource(1407,Available)[0].Snapshots.Length);Assert.Throws<InvalidDataException>(()=>p.AtActuallyAppliedSource(1407,Available+1));Assert.Same(s[0],p.Actions[0].Snapshots.Single(x=>x.Identity.StrategyCode==s[0].Identity.StrategyCode));}
 [Fact]public void Missing_strategy_evidence_is_preserved_for_operator_decisions(){var s=Inputs().Select(x=>x with{MorningBull=new(){Status=EsDailyFieldStatus.SourceFault,Reason="Declared unavailable source"}}).ToImmutableArray();var p=Validate(Tape(Subject(),s),s);Assert.All(p.Actions[0].Snapshots,x=>Assert.Equal(EsDailyFieldStatus.SourceFault,x.MorningBull.Status));}
 [Fact]public void Explicit_action_cannot_claim_native_iti_event(){var s=Inputs();var t=Tape(Subject(),s);Assert.Throws<InvalidDataException>(()=>Validate(t with{Actions=[t.Actions[0] with{TriggerKind="GenuineNativeIti"}]},s));}
}
