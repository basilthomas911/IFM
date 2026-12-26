using System.Collections.Immutable;
using Ifm.SnapshotFinancialNormalRoot;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
public sealed class FinancialOpeningBindingTests
{
 sealed class NeverEvaluated:IEsDailySnapshotDecisionSink{public int Calls;public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token){Calls++;throw new InvalidOperationException("Binding-only component never evaluates");}}
 static SnapshotRuntimeProfileBinding Profile(FinancialFrameLeaseTests.Fixture f,bool financial)
 {var m=new SnapshotRuntimeProfileManifest(1,"ControlledBinding_NoReadiness",EsDailyProfile.ApplicationLifecycle,new("Controlled_NotRead",1,f.Owner.Profile.Sha256),new('a',64),new("Controlled",true,true,false,"NotExecuted",[]),new("Controlled",4,1048576),new(100,4,4),ImmutableDictionary<string,string>.Empty);return new(m,f.Owner.Profile,new(m.ProfileId,true,financial),new('b',64));}
 [Theory][InlineData(false)][InlineData(true)]public async Task Actual_normal_shared_factory_resolves_real_selection_and_closed_handoff_without_execution(bool financial)
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var services=new ServiceCollection();var sink=new NeverEvaluated();services.AddSingleton<IEsDailySnapshotDecisionSink>(sink);services.AddSingleton(new EsDailyCanonicalLimits(64,1048576,32768));FinancialRootOpeningServices.Install(services,Profile(f,financial),f.Owner);services.AddEsDailySnapshotWorkflow();await using var provider=services.BuildServiceProvider();var actual=provider.GetRequiredService<IEsDailySnapshotCommandConsumer>();Assert.IsType<EsDailySnapshotWorkflow>(actual);Assert.NotNull(provider.GetRequiredService<IEsDailySnapshotSelectionBinding>());var closed=provider.GetRequiredService<FinancialRootOpeningServices>();Assert.Same(closed.Handoff,provider.GetRequiredService<IEsDailySnapshotPostDecisionHandoff>());Assert.Empty(closed.Read());Assert.Equal(0,sink.Calls);
  var dispatch=typeof(EsDailySnapshotOpeningHandoff).GetField("dispatch",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(closed.Handoff);if(financial)Assert.NotNull(dispatch);else Assert.Null(dispatch);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>closed.AcquireAsync(null!,default).AsTask());Assert.Equal(0,sink.Calls);
 }
 [Fact]public async Task Selection_and_handoff_reject_foreign_original_budget_before_retaining_any_service()
 {await using var f=new FinancialFrameLeaseTests.Fixture();var profile=Profile(f,false) with{Resources=f.Owner.Profile with{Sha256=new('c',64)}};var services=new ServiceCollection();FinancialRootOpeningServices.Install(services,profile,f.Owner);await using var provider=services.BuildServiceProvider();Assert.Throws<InvalidDataException>(()=>provider.GetRequiredService<FinancialRootOpeningServices>());}
}
