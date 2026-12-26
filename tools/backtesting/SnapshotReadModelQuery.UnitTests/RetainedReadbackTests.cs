using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotReadModelQuery;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotReadModelQuery.UnitTests;
public sealed class RetainedReadbackTests
{
    [Fact]public void GenuineRetainedFourTargetReadModelsPresentTwentyExactDecisionsWithoutFinancialSuccess()
    {
        // This is an offline compatibility read of a previously accepted, retired nonfinancial run.
        // No controller/worker/strategy/DB is invoked and no expected business tuple is fed into a runtime.
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"actual-evaluations.json"));
        Assert.Equal(1_111_564,bytes.Length);
        Assert.Equal("fea9344a1cb3a08d0992893dab3b12d41939d1e0964fb687aef32ae3334bd71a",Convert.ToHexStringLower(SHA256.HashData(bytes)));
        using var doc=JsonDocument.Parse(bytes);var views=new List<SnapshotEvaluationView>();
        foreach(var evaluation in doc.RootElement.EnumerateArray())
        {
            Assert.True(evaluation.GetProperty("snapshotProjected").GetBoolean());
            Assert.Equal(5,evaluation.GetProperty("operatorsProjected").GetInt32());
            Assert.True(evaluation.GetProperty("finalizationProjected").GetBoolean());
            var results=evaluation.GetProperty("operators").EnumerateArray().Select(e=>e.Deserialize<EsDailyOperatorResult>(Fixture.Json)!).ToArray();
            var parent=new EsDailySignalAuditRow(evaluation.GetProperty("evaluationId").GetString()!,evaluation.GetProperty("snapshotHash").GetString()!,
                evaluation.GetProperty("snapshot").GetRawText(),Fixture.Links(results),evaluation.GetProperty("actualRecordingState").GetString()!,
                evaluation.GetProperty("finalization").GetRawText(),null);
            var view=new SnapshotReadModelMapper(Fixture.Limits,Fixture.Bounds).Map(parent,results.Select(Fixture.Stored).ToArray());views.Add(view);
            Assert.Equal(5,view.Operators.Length);Assert.True(view.Recording.FiveOperatorRowsObserved);Assert.True(view.Recording.FinalizationObserved);
            for(var i=0;i<5;i++)Assert.Equal(JsonSerializer.Serialize(results[i],Fixture.Json),JsonSerializer.Serialize(view.Operators[i].ActualResult,Fixture.Json));
            Assert.Equal("NotObserved",view.Financial.ObservationState);Assert.Empty(view.Financial.ActualFinancialReceipts);
            Assert.Equal(evaluation.GetProperty("snapshot").GetProperty("observationCut").GetProperty("value").GetProperty("signalCreatedNs").GetRawText(),
                JsonSerializer.Serialize(view.OriginalTime.SignalCreatedNs,Fixture.Json));
        }
        Assert.Equal(4,views.Count);Assert.Equal(4,views.Select(v=>v.Identity.StrategyCode).Distinct().Count());
        Assert.True(Assert.Single(views,v=>v.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).RiskApproved);
        Assert.All(views.Where(v=>v.Identity.StrategyCode!=EsDailyStrategyCode.MorningBull),v=>Assert.False(v.RiskApproved));
    }
}
