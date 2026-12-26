using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;

public sealed class ProjectionTests
{
    static readonly EsDailyCanonicalLimits Limits=new(128,4194304,100000);
    static readonly string Root=Environment.GetEnvironmentVariable("IFM_IM_SOURCE_ROOT")??@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm";
    static byte[] Pinned(string path,string hash){var bytes=File.ReadAllBytes(path);Assert.Equal(hash,Convert.ToHexStringLower(SHA256.HashData(bytes)));return bytes;}
    static ImmutableArray<EsDailyStrategySnapshot> Snapshots()
    {
        using var c=JsonDocument.Parse(Pinned(@"D:\IFM\Backtesting\B3-Candidate-Components\morning-bull-exp050-profit-v1\final-case-v1\case.json","013efef376304c9d6859e0d2ba3ecd1da557863cdbc39b10751a9dce6d7cb8cd"));
        return c.RootElement.GetProperty("snapshots").EnumerateArray().Select(e=>JsonSerializer.Deserialize<EsDailyStrategySnapshot>(e,EsDailySnapshotJson.CreateOptions())!).ToImmutableArray();
    }
    static ResearchPreparationRecipe Recipe()=>JsonSerializer.Deserialize<ResearchPreparationRecipe>(Pinned(Path.Combine(Root,".artifacts/sp15/normal-preparation-input-component-v1/data/nov4-application-recipe.json"),"f385b00d58699309c0ad5846aea6783d2613ade8efb99964356c230c4f3388fe"),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
    static EsDailyBoundFundingRecipe Funding()
    {
        const string hash="08eba585c5b453b79291b7381761d4a17fcbcce2eb3eb4db5fda7ffe793c12c7";
        var bytes=Pinned(Path.Combine(Root,"tools/backtesting/recipes/es-daily/funding/v1/minimum25000-required50000.candidate.json"),hash);using var doc=JsonDocument.Parse(bytes);
        return EsDailyFundingRecipeContract.Bind(bytes,hash,doc.RootElement.GetProperty("publicationReference").GetString()!,Limits);
    }
    static DateTime At(ImmutableArray<EsDailyStrategySnapshot> snapshots)=>DateTime.UnixEpoch.AddTicks(long.Parse(snapshots[0].ObservationCut.Value!.KnowledgeCutNs.Value!.ExactText!)/100).AddSeconds(-1);
    [Fact]public async Task Actual_normal_factories_produce_all_codeowned_bindings_for_current_package()
    {
        var original=Snapshots();var at=At(original);var result=await PreparedPolicyProjection.CreateFromRecipeAsync(original,Recipe(),Funding(),at,at.AddMinutes(10),Guid.NewGuid(),Limits);
        Assert.Equal("SyntheticControlled",result.Classification);Assert.False(result.SuppliesFinancialAuthority);Assert.Equal(4,result.Bindings.Count);
        foreach(var s in result.Bindings.Values)
        {
            Assert.Equal(EsDailySnapshotWire.Hash(s,Limits),s.SnapshotHash);var recipe=EsDailyProtectionConstructionRecipeCodec.Read(s.Extensions[EsDailyProtectionConstructionRecipeCodec.ExtensionKey],EsDailyProtectionConstructionRecipeCodec.Limits);
            Assert.Equal(typeof(EsDailySnapshotCompositionPolicy).Assembly.ManifestModule.ModuleVersionId,recipe.ImplementationMvid);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(EsDailySnapshotCompositionPolicy).Assembly.Location))),recipe.ImplementationSha256);
            Assert.Contains("ES.Daily.ResolvedCohortPolicy.v1",s.Extensions.Keys);Assert.Contains("ES.Daily.ResolvedRoundingPolicy.v1",s.Extensions.Keys);
            Assert.NotEqual(original.Single(o=>o.Identity.StrategyCode==s.Identity.StrategyCode).Configuration.Value!.ContentSha256.Value,s.Configuration.Value!.ContentSha256.Value);
        }
        Assert.Equal("013efef376304c9d6859e0d2ba3ecd1da557863cdbc39b10751a9dce6d7cb8cd",Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(@"D:\IFM\Backtesting\B3-Candidate-Components\morning-bull-exp050-profit-v1\final-case-v1\case.json"))));
        var sink=new Sink();var deadline=DateTimeOffset.UtcNow.AddSeconds(5);using var selection=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>deadline,Limits,8,100);
        var workflow=new EsDailySnapshotWorkflow(sink,()=>1,Limits,"UTC",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(Limits));
        var n=new EsDailyNumber(EsDailyNumericType.Int64,"ns","IM.Test",ExactText:"1");var mapping=new EsDailyClockMapping("Identity","1","UTC","UTC","UTC",n,n,n,n);
        await Task.WhenAll(result.Bindings.Values.Select(s=>workflow.EvaluateAsync(new(new("EvaluateEsDailyStrategySnapshotCommand"),s,new(),mapping,s.Identity.EvaluationId)).AsTask()));
        Assert.Equal(20,sink.Results.Count);var bull=sink.Results.Where(r=>r.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).OrderBy(r=>r.Operator).ToArray();
        Assert.True(bull.Take(4).Select(r=>r.BusinessDecision).SequenceEqual(new EsDailyBusinessDecision?[]{EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Eligible,EsDailyBusinessDecision.Selected,EsDailyBusinessDecision.Composed}),string.Join(" | ",bull.Select(r=>$"{r.Operator}:{r.ReasonCode}:{r.Explanation}")));
        // The original preparation recipe names OwnedPreparationOnly. It cannot silently acquire the V33 paper account's authority.
        Assert.Equal("RM.INPUT_UNAVAILABLE",bull.Last().ReasonCode);Assert.Contains("Financial.PublishedPortfolioFundAccountScope",bull.Last().Explanation);
    }
    [Fact]public async Task Normal_graph_reconstruction_refuses_captured_risk_mismatch()
    {
        var s=Snapshots();var at=At(s);var recipe=Recipe();recipe=recipe with{StopRiskPolicy=recipe.StopRiskPolicy with{PerTradeRiskFraction=.04m}};
        var error=await Assert.ThrowsAsync<InvalidDataException>(()=>PreparedPolicyProjection.CreateFromRecipeAsync(s,recipe,Funding(),at,at.AddMinutes(10),Guid.NewGuid(),Limits));Assert.Equal("IM.POLICY.DECLARED_RISK_DIFFERS_FROM_CAPTURE",error.Message);
    }
    [Fact]public async Task Session_mismatch_and_unbounded_preparation_are_rejected()
    {
        var s=Snapshots();var at=At(s);await Assert.ThrowsAsync<InvalidDataException>(()=>PreparedPolicyProjection.CreateFromRecipeAsync(s,Recipe(),Funding(),at,at.AddDays(2),Guid.NewGuid(),Limits));
        var wrong=s.SetItem(0,s[0] with{InstrumentSession=s[0].InstrumentSession with{Value=s[0].InstrumentSession.Value! with{Contract=EsDailyField<string>.Present("ES20270319")}}});
        await Assert.ThrowsAsync<InvalidDataException>(()=>PreparedPolicyProjection.CreateFromRecipeAsync(wrong,Recipe(),Funding(),at,at.AddMinutes(10),Guid.NewGuid(),Limits));
    }
    sealed class Sink:IEsDailySnapshotDecisionSink
    {public ConcurrentQueue<EsDailyOperatorResult> Results=[];public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult result,CancellationToken token){Results.Enqueue(result);return ValueTask.CompletedTask;}}
}
