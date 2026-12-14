using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;

public sealed class EsDailyPublishedBundleTests
{
    static readonly DateTime At = new(2026, 11, 2, 14, 0, 0, DateTimeKind.Utc);
    static ParameterSetVersion Published(ParameterSetValue value) => new(
        new(value.SetId, value.Version, value.ComponentCode, ParameterValueCodec.Hash(value)), "Fixture", "Isolated", 1,
        ParameterVersionStatus.Published, "", At.AddDays(-1), "test", At.AddDays(-1)) { Parameters = value };

    static (ParameterSetVersion Root, ParameterSetVersion[] Children) Bundle(bool four = false)
    {
        var strategies = (four ? Enum.GetValues<EsDailyStrategyKind>() : EsDailyPolicyIds.LegacyKinds).Select(kind => Published(ParameterSetValue.From(EsDailyStrategyParameterSet.Create(kind) with
        {
            ParameterSetId = Guid.NewGuid(), Version = 1, Kind = kind,
            EntryWindows = kind switch
            {
                EsDailyStrategyKind.MorningBull or EsDailyStrategyKind.MorningBear => [new(570, 660)],
                EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)],
                _ => [new(810, 900), new(900, 945)]
            }
        }))).ToArray();
        var filter = Published(ParameterSetValue.From(new EsDailyFailureFilterParameterSet { ParameterSetId = Guid.NewGuid(), Version = 1 }));
        var guard = Published(ParameterSetValue.From(new EsDailyMorningGuardParameterSet
        {
            ParameterSetId = Guid.NewGuid(), Version = 1, ForecastMonth = new(2026, 11, 1),
            HistoryStart = new(2026, 5, 1), HistoryEndExclusive = new(2026, 11, 1), HistoryFenceHash = new('a', 64),
            CalculationEventId = Guid.NewGuid(), HistoryWaves = 20, Signal15Samples = 19,
            MaximumEvidenceNs = 1793404800000000000, AtrQ40 = .6, EfficiencyQ40 = .1, VwapQ80 = .5, RthReturnQ80 = 1, DownsideQ60 = .15
        }));
        var root = Published(ParameterSetValue.From(new EsDailyPortfolioParameterSet
        {
            ParameterSetId = Guid.NewGuid(), Version = 1, Enabled = true, AccountAlias = "IsolatedES", FundId = 101, PortfolioId = 7,
            Strategies = strategies.Select(x => x.Reference).ToArray(), Filter = filter.Reference, Guard = guard.Reference
        }));
        return (root, strategies.Concat([filter, guard]).ToArray());
    }

    [Fact]
    public void Exact_graph_is_detached_and_contains_each_of_the_three_strategy_kinds()
    {
        var (root, children) = Bundle();
        var snapshot = EsDailyPublishedBundle.Validate(root, children.Reverse().ToArray(), new(2026, 11, 2), At);
        Assert.Equal(6, snapshot.Length);
        var supplied = ((EsDailyPortfolioParameterValue)root.Parameters!).Value;
        supplied.Strategies[0] = supplied.Strategies[1];
        var detached = ((EsDailyPortfolioParameterValue)snapshot[0].Parameters!).Value;
        Assert.NotEqual(detached.Strategies[0], detached.Strategies[1]);
    }


    [Fact]
    public void Four_strategy_publication_contains_exact_researched_bearish_policy()
    {
        var (root, children) = Bundle(true);
        var snapshot = EsDailyPublishedBundle.Validate(root, children, new(2026, 11, 2), At);
        Assert.Equal(7, snapshot.Length);
        var bear = Assert.Single(snapshot.Select(x => x.Parameters).OfType<EsDailyStrategyParameterValue>(),
            x => x.Value.Kind == EsDailyStrategyKind.MorningBear).Value;
        Assert.Equal(.5m, bear.EntryFraction);
        Assert.Equal(10m, bear.MorningBear!.MinimumSignalAtr);
        Assert.Equal(2000m, bear.MorningBear.TrailingDrawdownUsd);
    }

    [Theory]
    [InlineData(9, 2000)]
    [InlineData(10, 3000)]
    public void New_bearish_policy_rejects_unresearched_ATR_or_cash_drawdown(decimal atr, decimal drawdown)
    {
        var policy = EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBear) with
        {
            ParameterSetId = Guid.NewGuid(), Version = 1,
            MorningBear = new(atr, drawdown)
        };
        Assert.Contains(new EsDailyParameterModel(ParameterSchemaRegistry.EsDailyStrategyComponent)
            .Validate(System.Text.Json.JsonSerializer.Serialize(policy), 1), x => x.Path == "MorningBear");
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("retired")]
    [InlineData("future publication")]
    [InlineData("payload changed")]
    [InlineData("missing")]
    [InlineData("extra")]
    [InlineData("wrong month")]
    [InlineData("disabled")]
    public void Activation_rejects_incomplete_stale_or_changed_dependencies(string failure)
    {
        var (root, children) = Bundle(); var date = new DateOnly(2026, 11, 2);
        switch (failure)
        {
            case "draft": children[0] = children[0] with { Status = ParameterVersionStatus.Draft }; break;
            case "retired": children[0] = children[0] with { RetiredAtUtc = At }; break;
            case "future publication": children[0] = children[0] with { PublishedAtUtc = At.AddSeconds(1) }; break;
            case "payload changed": children[0] = children[0] with { Parameters = ParameterSetValue.From(((EsDailyStrategyParameterValue)children[0].Parameters!).Value with { TrailFraction = .5m }) }; break;
            case "missing": children = children.Skip(1).ToArray(); break;
            case "extra": children = children.Append(children[0]).ToArray(); break;
            case "wrong month": date = new(2026, 12, 1); break;
            case "disabled": root = Published(ParameterSetValue.From(((EsDailyPortfolioParameterValue)root.Parameters!).Value with { Enabled = false })); break;
        }
        Assert.Throws<InvalidOperationException>(() => EsDailyPublishedBundle.Validate(root, children, date, At));
    }
}

