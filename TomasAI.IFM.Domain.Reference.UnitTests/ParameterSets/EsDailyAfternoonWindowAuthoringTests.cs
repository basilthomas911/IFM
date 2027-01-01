using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;

public sealed class EsDailyAfternoonWindowAuthoringTests
{
    static bool Valid(EsDailyStrategyParameterSet value) => new EsDailyParameterModel(ParameterSchemaRegistry.EsDailyStrategyComponent)
        .ValidateTyped(ParameterSetValue.From(value with { ParameterSetId = Guid.NewGuid(), Version = 1 }), 1).Length == 0;

    [Fact]
    public void Current_authoring_has_one_continuous_bear_window_and_keeps_other_strategy_geometry()
    {
        var bear = EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.AfternoonBearExtension);
        Assert.Equal(new[] { new EsDailyWindow(810, 945) }, bear.EntryWindows);
        Assert.True(Valid(bear));
        Assert.Equal(945, bear.FlattenMinute);
        Assert.Equal(765, bear.ShortenedFlattenMinute);
        Assert.Equal(15m, bear.BearishThreshold);
        Assert.Equal(.25m, bear.EntryFraction);
        Assert.Equal(1m, bear.TrailFraction);
        Assert.Equal(new[] { new EsDailyWindow(810, 900) }, EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.AfternoonBullFade).EntryWindows);
        Assert.Equal(new[] { new EsDailyWindow(570, 660) }, EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBull).EntryWindows);
        var morningBear = EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.MorningBear);
        Assert.Equal(new[] { new EsDailyWindow(570, 660) }, morningBear.EntryWindows);
        Assert.Equal(.5m, morningBear.EntryFraction);
        Assert.NotNull(morningBear.MorningBear);
        Assert.True(Valid(morningBear));
    }

    [Fact]
    public void Explicit_historical_split_is_valid_without_normalizing_its_published_bytes()
    {
        var historical = EsDailyStrategyParameterSet.CreateHistoricalSplit(EsDailyStrategyKind.AfternoonBearExtension) with { FlattenMinute = 955 };
        Assert.Equal(new[] { new EsDailyWindow(810, 900), new EsDailyWindow(900, 945) }, historical.EntryWindows);
        Assert.True(Valid(historical));
        var copy = MessagePack.MessagePackSerializer.Deserialize<EsDailyStrategyParameterSet>(MessagePack.MessagePackSerializer.Serialize(historical));
        Assert.Equal(historical.EntryWindows, copy.EntryWindows);
        Assert.Equal(955, copy.FlattenMinute);
        Assert.NotEqual(EsDailyStrategyParameterSet.CurrentEntryWindowProfileVersion, EsDailyStrategyParameterSet.HistoricalSplitEntryWindowProfileVersion);
    }

    [Theory]
    [InlineData(810, 900)]
    [InlineData(900, 945)]
    [InlineData(810, 946)]
    [InlineData(809, 945)]
    public void Truncated_or_shifted_bear_windows_are_not_adopted(int start, int end)
        => Assert.False(Valid(EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.AfternoonBearExtension) with { EntryWindows = [new(start, end)] }));

    [Fact]
    public void Duplicate_windows_and_continuous_bear_window_on_bull_fade_are_rejected()
    {
        Assert.False(Valid(EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.AfternoonBearExtension) with { EntryWindows = [new(810, 945), new(810, 945)] }));
        Assert.False(Valid(EsDailyStrategyParameterSet.Create(EsDailyStrategyKind.AfternoonBullFade) with { EntryWindows = [new(810, 945)] }));
    }
}
