using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
public sealed class DirectDispatchTests
{
 static ImmutableArray<EsDailyStrategySnapshot> Inputs(){var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!Directory.Exists(Path.Combine(root.FullName,"tools/backtesting/fixtures")))root=root.Parent;using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root!.FullName,"tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json")));return JsonSerializer.Deserialize<ImmutableArray<EsDailyStrategySnapshot>>(doc.RootElement.GetProperty("snapshots").GetRawText(),EsDailySnapshotJson.CreateOptions());}
 sealed class Consumer:IEsDailySnapshotCommandConsumer
 {
  public readonly List<EvaluateEsDailyStrategySnapshotCommand> Seen=[];
  public Func<EvaluateEsDailyStrategySnapshotCommand,ValueTask>? Action;
  public ValueTask EvaluateAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token=default){Seen.Add(command);return Action?.Invoke(command)??ValueTask.CompletedTask;}
 }
 static EsDailyClockMapping Mapping(){EsDailyNumber N(string x,string u)=>new(EsDailyNumericType.Int64,u,"ControlledComponent",ExactText:x);return new("ControlledIdentity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio"));}
 static Task<FinancialInMemoryDispatchReceipt> Run(ImmutableArray<EsDailyStrategySnapshot> s,Consumer c,CancellationToken ct=default)=>FinancialInMemoryGroupDispatch.EvaluateAsync(s,Mapping(),"direct-component",new(128,2097152,10000),c,ct);
 [Fact] public async Task Missing_business_data_enters_all_four_without_native_ack_or_disk_contract(){var s=Inputs().Select(x=>x with{MorningBull=new(){Status=EsDailyFieldStatus.NotCaptured,Reason="Unavailable at trigger"}}).ToImmutableArray();var c=new Consumer();var output=await Run(s,c);Assert.Equal(4,output.Targets.Length);Assert.Equal(4,c.Seen.Count);for(int i=0;i<4;i++)Assert.Same(s[i],c.Seen[i].Snapshot);Assert.All(c.Seen,x=>Assert.Equal(EsDailyFieldStatus.NotCaptured,x.Snapshot.MorningBull.Status));Assert.True(output.PhysicalElapsed>=TimeSpan.Zero);Assert.True(output.ProcessAllocatedBytesDelta>=0);}
 [Fact] public async Task All_peers_start_before_waiting_for_selection(){var c=new Consumer();var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);c.Action=_=>{if(c.Seen.Count==4)gate.SetResult();return new(gate.Task);};await Run(Inputs(),c).WaitAsync(TimeSpan.FromSeconds(2));Assert.Equal(4,c.Seen.Count);}
 [Fact] public async Task Synchronous_consumer_failure_does_not_prevent_peer_reporting(){var c=new Consumer();c.Action=_=>c.Seen.Count==1?throw new InvalidOperationException("consumer failure"):ValueTask.CompletedTask;await Assert.ThrowsAsync<InvalidOperationException>(()=>Run(Inputs(),c));Assert.Equal(4,c.Seen.Count);}
 [Fact] public async Task Cancellation_prevents_dispatch(){var c=new Consumer();using var ct=new CancellationTokenSource();ct.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Run(Inputs(),c,ct.Token));Assert.Empty(c.Seen);}
 [Fact] public async Task Conflicting_group_is_technical_error_before_dispatch(){var s=Inputs();var c=new Consumer();s=s.SetItem(3,s[3] with{Identity=s[3].Identity with{GroupId="different"}});await Assert.ThrowsAsync<InvalidDataException>(()=>Run(s,c));Assert.Empty(c.Seen);}
 [Fact] public async Task Wire_bound_failure_admits_no_partial_group(){var c=new Consumer();await Assert.ThrowsAsync<InvalidDataException>(()=>FinancialInMemoryGroupDispatch.EvaluateAsync(Inputs(),Mapping(),"bounded",new(128,1,10000),c));Assert.Empty(c.Seen);}
}
