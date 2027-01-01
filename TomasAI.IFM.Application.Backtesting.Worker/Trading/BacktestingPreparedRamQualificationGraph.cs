using TomasAI.IFM.Application.Backtesting.Trading;
using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Backend-only access to an actual normally initialized qualification allocation.
/// Contains no new order/capital/ledger edit or recovery-clearance API. Callers retain the original
/// owner until normal completion, or preserve it for physically fenced successor recovery.</summary>
public sealed class BacktestingPreparedRamQualificationGraph
{
    readonly Func<Type,object> resolve;
    internal BacktestingPreparedRamQualificationGraph(BacktestingResidentFinancialGraph graph,BacktestingResidentRunContext run,
        ReplayTimeProvider clock,ReplayBusinessScheduler scheduler,ReplayCausalWorkRegistry work,
        BacktestingEmulatorClock emulatorClock,EsDailyReplayExecutionBinding replay,
        BacktestingPreparedRamFinancialSourceOwner source,string mutableDirectory,
        BacktestingNormalFinancialSettings settings,IReadOnlyDictionary<string,string?> configuration,Func<Type,object> resolve)
    {Graph=graph;Run=run;Clock=clock;Scheduler=scheduler;Work=work;EmulatorClock=emulatorClock;Replay=replay;
     Source=source;MutableDirectory=mutableDirectory;Settings=settings;Configuration=configuration;this.resolve=resolve;}
    public BacktestingResidentFinancialGraph Graph{get;}
    public BacktestingResidentRunContext Run{get;}
    public ReplayTimeProvider Clock{get;}
    public ReplayBusinessScheduler Scheduler{get;}
    public ReplayCausalWorkRegistry Work{get;}
    public BacktestingEmulatorClock EmulatorClock{get;}
    public EsDailyReplayExecutionBinding Replay{get;}
    public BacktestingPreparedRamFinancialSourceOwner Source{get;}
    public string MutableDirectory{get;}
    public BacktestingNormalFinancialSettings Settings{get;}
    /// <summary>Private backend recipe includes actual credentials. Never log or expose through application API/UI.</summary>
    public IReadOnlyDictionary<string,string?> Configuration{get;}
    public T Get<T>()where T:class=>(T)resolve(typeof(T));
    public EsDailyPaperOwner Paper=>Get<EsDailyPaperOwner>();
    public ITradeBroker Broker=>Get<ITradeBroker>();
    public EmulatorLedger Ledger=>Get<EmulatorLedger>();
    public void BindSourceBoundary(Func<BacktestingPreparedRamQualificationGraph,long,CancellationToken,ValueTask> boundary)
    {ArgumentNullException.ThrowIfNull(boundary);Source.BindQualificationBoundary((ordinal,token)=>boundary(this,ordinal,token));}
}

public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
    public async ValueTask<BacktestingPreparedRamQualificationGraph> CreateRecoveryQualificationGraphAsync(
        BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run,BacktestingResidentFinancialSetup setup,
        BacktestingPreparedRamRecoverySetupAuthorization authorization,CancellationToken admission)
    {
        var graph=await CreateRecoveryQualificationSetupAsync(prepared,run,setup,authorization,admission).ConfigureAwait(false);
        return DescribeOwnedGraph(graph,run);
    }
    /// <summary>Normal financial admission remains mandatory; returns actual owners for backend evidence only.</summary>
    public async ValueTask<BacktestingPreparedRamQualificationGraph> CreateOwnedGraphAsync(
        BacktestingPreparedResidentContext prepared,BacktestingResidentRunContext run,BacktestingResidentFinancialSetup setup,CancellationToken admission)
        =>DescribeOwnedGraph(await CreateAsync(prepared,run,setup,admission).ConfigureAwait(false),run);
    BacktestingPreparedRamQualificationGraph DescribeOwnedGraph(BacktestingResidentFinancialGraph graph,BacktestingResidentRunContext run)
    {
        var state=graph.Owner as Allocation??throw new InvalidOperationException("Actual original allocation required.");
        var configuration=state.Get<IConfiguration>().AsEnumerable().Where(p=>p.Value is not null)
            .ToImmutableDictionary(p=>p.Key,p=>p.Value,StringComparer.OrdinalIgnoreCase);
        object Resolve(Type type)=>state.Graph!.Services.GetService(type)??state.Graph.Container.GetInstance(type);
        return new(graph,run,state.Clock!,state.Scheduler!,state.Work!,state.EmulatorClock!,state.Replay!,state.Source!,
            state.Directory!,input.FinancialSettings with{Account=state.Replay!.Account},configuration,Resolve);
    }
}
