using Ifm.InMemoryCSharp;
using System.Collections.Immutable;
using System.Text.Json;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

public sealed class ObserverTests
{
    static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
    sealed class Sink:IEsDailySnapshotDecisionSink
    {
        public List<EsDailyOperatorResult> Results=[];
        public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken token){lock(Results)Results.Add(r);return ValueTask.CompletedTask;}
    }
    sealed class Observer(Sink sink,EsDailyOperator? throwStage=null,bool after=false):IEsDailySnapshotWorkflowObserver
    {
        public readonly List<(EsDailyOperator Stage,bool After)> Reached=[];
        public ValueTask BeforeAsync(EsDailyStrategySnapshot s,EsDailyOperator stage,CancellationToken token)
        {Reached.Add((stage,false));if(stage==throwStage&&!after)throw new InvalidOperationException("before-injected");return ValueTask.CompletedTask;}
        public ValueTask AfterAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken token)
        {Assert.Same(r,sink.Results.Last());Reached.Add((r.Operator,true));if(r.Operator==throwStage&&after)throw new InvalidOperationException("after-injected");return ValueTask.CompletedTask;}
    }
    static EvaluateEsDailyStrategySnapshotCommand Command()
    {
        var s=EsDailySnapshotCapture.Capture(new("IM.Observer","isolated",Guid.NewGuid(),EventNs:1,KnowledgeCutNs:1),null,Limits).First();
        var n=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","IM.Observer",ExactText:"1");
        return new(new("EvaluateEsDailyStrategySnapshotCommand"),s,new(),new("Identity","1","UTC","UTC","UTC",n,n,n,n),s.Identity.EvaluationId);
    }
    static EsDailySnapshotWorkflow Create(Sink sink,IEsDailySnapshotWorkflowObserver? observer)=>new(sink,()=>1,Limits,"UTC",null,null,null,null,null,observer);
    [Fact]public async Task All_five_normal_stages_emit_genuine_before_after_after_actual_recording()
    {
        var sink=new Sink();var observer=new Observer(sink);var workflow=Create(sink,observer);await workflow.EvaluateAsync(Command());
        Assert.Equal(5,sink.Results.Count);Assert.Equal(10,observer.Reached.Count);
        foreach(var stage in Enum.GetValues<EsDailyOperator>()){Assert.Contains((stage,false),observer.Reached);Assert.Contains((stage,true),observer.Reached);}
        Assert.Equal(0,workflow.ObserverFailureCount);Assert.Equal(0,workflow.AuditFailureCount);
    }
    [Theory][InlineData(EsDailyOperator.RegimeDiscovery)][InlineData(EsDailyOperator.MarketCondition)][InlineData(EsDailyOperator.TradeSelection)][InlineData(EsDailyOperator.OrderComposition)][InlineData(EsDailyOperator.RiskManagement)]
    public async Task Before_failure_is_actual_technical_result_for_each_operator_and_never_green(EsDailyOperator stage)
    {
        var sink=new Sink();var observer=new Observer(sink,stage);var workflow=Create(sink,observer);await workflow.EvaluateAsync(Command());
        Assert.Equal(5,sink.Results.Count);var failed=sink.Results.Single(r=>r.Operator==stage);Assert.Equal(EsDailyExecutionStatus.Failed,failed.ExecutionStatus);Assert.Equal("PIPELINE.TECHNICAL_FAILURE",failed.ReasonCode);
        Assert.Equal("Before",Assert.Single(workflow.ObserverFailures).Boundary);Assert.Equal(10,observer.Reached.Count);
    }
    [Theory][InlineData(EsDailyOperator.RegimeDiscovery)][InlineData(EsDailyOperator.MarketCondition)][InlineData(EsDailyOperator.TradeSelection)][InlineData(EsDailyOperator.OrderComposition)][InlineData(EsDailyOperator.RiskManagement)]
    public async Task After_failure_retains_actual_record_and_causal_links_and_is_separate_incident(EsDailyOperator stage)
    {
        var sink=new Sink();var observer=new Observer(sink,stage,true);var workflow=Create(sink,observer);await workflow.EvaluateAsync(Command());
        Assert.Equal(5,sink.Results.Count);var actual=sink.Results.Single(r=>r.Operator==stage);Assert.NotEqual(EsDailyExecutionStatus.Failed,actual.ExecutionStatus);
        var incident=Assert.Single(workflow.ObserverFailures);Assert.Equal(stage,incident.Operator);Assert.Equal("After",incident.Boundary);Assert.Equal(1,workflow.ObserverFailureCount);
        Assert.All(sink.Results.Where(r=>r.Operator>stage),r=>{Assert.Equal(EsDailyBusinessDecision.BlockedByUpstream,r.BusinessDecision);Assert.Equal("PIPELINE.OBSERVER_FAILURE",r.ReasonCode);Assert.Contains(r.PreviousResults,p=>p.DecisionId==actual.DecisionId);});
    }
    [Fact]public async Task Old_constructor_and_null_observer_have_same_actual_decisions()
    {
        var command=Command();var a=new Sink();var b=new Sink();var old=new EsDailySnapshotWorkflow(a,()=>1,Limits,"UTC");var explicitNull=Create(b,null);await old.EvaluateAsync(command);await explicitNull.EvaluateAsync(command);
        Assert.Equal(a.Results.Select(r=>(r.Operator,r.ExecutionStatus,r.BusinessDecision,r.ReasonCode)),b.Results.Select(r=>(r.Operator,r.ExecutionStatus,r.BusinessDecision,r.ReasonCode)));
        Assert.Contains(typeof(EsDailySnapshotWorkflow).GetConstructors(),c=>c.GetParameters().Length==9);
    }
    sealed class ScriptObserver(FaultScriptDispatcher dispatcher):IEsDailySnapshotWorkflowObserver
    {
        public ValueTask BeforeAsync(EsDailyStrategySnapshot s,EsDailyOperator stage,CancellationToken token)
        {dispatcher.Hit(new(FaultBoundaryPoint.Operator,FaultBoundaryTiming.Before,1,(FaultOperator)(int)stage,FaultTarget.MorningBull));return ValueTask.CompletedTask;}
        public ValueTask AfterAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken token)
        {dispatcher.Hit(new(FaultBoundaryPoint.Operator,FaultBoundaryTiming.After,1,(FaultOperator)(int)r.Operator,FaultTarget.MorningBull));return ValueTask.CompletedTask;}
    }
    [Fact]public async Task Portable_unknown_fault_fires_in_actual_regime_and_is_observed_as_technical_failure()
    {
        var dispatcher=new FaultScriptDispatcher(new(FaultScript.Version,[new("regime.unexpected",new(FaultBoundaryPoint.Operator,FaultBoundaryTiming.Before,1,1,FaultOperator.RegimeDiscovery,FaultTarget.MorningBull),FaultAction.UnexpectedException,FaultObservedOutcome.TechnicalFailure)]));
        var sink=new Sink();var workflow=Create(sink,new ScriptObserver(dispatcher));await workflow.EvaluateAsync(Command());
        var actual=sink.Results.Single(r=>r.Operator==EsDailyOperator.RegimeDiscovery);Assert.Equal(EsDailyExecutionStatus.Failed,actual.ExecutionStatus);
        dispatcher.Observe("regime.unexpected",FaultObservedOutcome.TechnicalFailure,"ActualWorkflow.RegimeDiscovery.Failed");Assert.Equal(FaultVerdict.Matched,dispatcher.Evidence().Single().Verdict);
    }
    sealed class Handoff:IEsDailySnapshotPostDecisionHandoff
    {public int Calls;public ValueTask DispatchAsync(EsDailyStrategySnapshot s,ImmutableArray<EsDailyOperatorResult> results,CancellationToken token){Interlocked.Increment(ref Calls);return ValueTask.CompletedTask;}}
    sealed class RiskAfterFailure:IEsDailySnapshotWorkflowObserver
    {
        public ValueTask BeforeAsync(EsDailyStrategySnapshot s,EsDailyOperator stage,CancellationToken token)=>ValueTask.CompletedTask;
        public ValueTask AfterAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult result,CancellationToken token)
        {if(s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&result.Operator==EsDailyOperator.RiskManagement)throw new InvalidOperationException("after-risk-recording");return ValueTask.CompletedTask;}
    }
    [Fact]public async Task Actual_approved_risk_record_survives_after_failure_while_financial_handoff_is_fenced()
    {
        var root=Environment.GetEnvironmentVariable("IFM_IM_FIXTURE_ROOT")??@"D:\IFM\Backtesting\B3-Candidate-Components";
        using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"morning-bull-exp050-profit-v1","final-case-v1","case.json")));
        var original=doc.RootElement.GetProperty("snapshots").EnumerateArray().Select(e=>JsonSerializer.Deserialize<EsDailyStrategySnapshot>(e,EsDailySnapshotJson.CreateOptions())!).ToImmutableArray();
        var sourceRoot=Environment.GetEnvironmentVariable("IFM_IM_SOURCE_ROOT")??@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm";
        var recipe=JsonSerializer.Deserialize<ResearchPreparationRecipe>(File.ReadAllBytes(Path.Combine(sourceRoot,".artifacts/sp15/normal-preparation-input-component-v1/data/nov4-application-recipe.json")),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        // Explicit synthetic account selection matches the existing case's captured account; no financial host starts.
        recipe=recipe with{AccountAlias="IFM-BACKTEST-ESDAILY-QUALIFICATION"};
        var fundingBytes=File.ReadAllBytes(Path.Combine(sourceRoot,"tools/backtesting/recipes/es-daily/funding/v1/minimum25000-required50000.candidate.json"));using var fundingDoc=JsonDocument.Parse(fundingBytes);
        var funding=EsDailyFundingRecipeContract.Bind(fundingBytes,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fundingBytes)),fundingDoc.RootElement.GetProperty("publicationReference").GetString()!,Limits);
        var at=DateTime.UnixEpoch.AddTicks(long.Parse(original[0].ObservationCut.Value!.KnowledgeCutNs.Value!.ExactText!)/100).AddSeconds(-1);
        var projection=await PreparedPolicyProjection.CreateFromRecipeAsync(original,recipe,funding,at,at.AddMinutes(10),Guid.NewGuid(),Limits);
        var snapshots=projection.Bindings.Values.ToArray();
        var mapping=JsonSerializer.Deserialize<EsDailyClockMapping>(doc.RootElement.GetProperty("clock"),EsDailySnapshotJson.CreateOptions())!;
        var sink=new Sink();var handoff=new Handoff();var deadline=DateTimeOffset.UtcNow.AddSeconds(5);
        using var selection=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>deadline,Limits,8,100);
        var workflow=new EsDailySnapshotWorkflow(sink,()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()*1000000,Limits,"UTC",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(Limits),handoff,new RiskAfterFailure());
        await Task.WhenAll(snapshots.Select(s=>workflow.EvaluateAsync(new(new("EvaluateEsDailyStrategySnapshotCommand"),s,new(),mapping,s.Identity.EvaluationId)).AsTask()));
        Assert.Equal(20,sink.Results.Count);var actual=sink.Results.Single(r=>r.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&r.Operator==EsDailyOperator.RiskManagement);
        Assert.True(actual.BusinessDecision==EsDailyBusinessDecision.RiskApproved,string.Join(" | ",sink.Results.Where(r=>r.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).Select(r=>$"{r.Operator}:{r.BusinessDecision}:{r.ReasonCode}:{r.Explanation}")));Assert.Equal(EsDailyExecutionStatus.Evaluated,actual.ExecutionStatus);Assert.Equal(0,handoff.Calls);Assert.Single(workflow.ObserverFailures);
    }
}
