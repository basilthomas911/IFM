using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSaveTests
{
 static readonly DateOnly Day=new(2026,11,4);
 static BacktestingStartInput Input()=>new(Guid.NewGuid(),Day,Day,100000,new('a',64),new('b',64));
 static BacktestingResidentPreparedBinding Binding()=>new(Guid.NewGuid(),1,new("Save unit fixture",new('a',64),new('b',64),Day,Day),["MorningBull"],100);
 static BacktestingResidentRunResult Result()=>new(BacktestingResidentOutcome.Completed,"Controlled result-save fixture",JsonSerializer.SerializeToElement(new{scope="UnitOnly"}));
 sealed class Runner(Func<BacktestingResidentRunContext,CancellationToken,Task<BacktestingResidentRunResult>> run):IBacktestingResidentRunner
 {public int Calls;public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext c,CancellationToken t){Calls++;return run(c,t);}}
 sealed class Store:IBacktestingResidentResultStore
 {
  public bool FailFirst=true;public int Calls;public readonly List<BacktestingResidentSaveSnapshot> Captured=[];public readonly List<byte[]> Encoded=[];
  public Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot s,CancellationToken t)
  {Calls++;Captured.Add(s);Encoded.Add(JsonSerializer.SerializeToUtf8Bytes(s));if(t.IsCancellationRequested)throw new InvalidOperationException("Save must not inherit cancelled replay token");if(FailFirst&&Calls==1)throw new IOException("controlled failure");return Task.FromResult(new BacktestingResidentSavedArtifact(new('c',64),Encoded[^1].Length,new('c',64)));}
 }
 static async Task<(BacktestingRunReceipt Run,BacktestingStartInput Input)> Execute(BacktestingResidentSession session,Runner runner,string outcome)
 {
  session.Bind(Binding(),runner);var input=Input();var run=session.Start(input);
  if(outcome=="Cancelled"){while(session.Status().ActiveRun is null)await Task.Delay(1);await session.StopAsync(new(run.RunId,run.Generation,session.Run(run.RunId).Revision,Guid.NewGuid()));}
  await session.Completion;return(run,input);
 }
}
public sealed partial class BacktestingResidentSaveTests
{
 sealed class Scope(TomasAI.IFM.Application.Backtesting.Control.IBacktestingResidentResultStore store):IAsyncDisposable
 {
  public TomasAI.IFM.Application.Backtesting.Control.BacktestingResidentSession Session{get;}=new(TimeProvider.System,[store]);
  public async ValueTask DisposeAsync(){using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));await Session.StopAndJoinAsync(timeout.Token);await Session.DisposeAsync();}
 }
}
