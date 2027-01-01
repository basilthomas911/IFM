using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using Xunit;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingPreparedCapacityTests
{
    static BacktestingPreparedRangeDefinition FullSession() => new(Guid.NewGuid(), 1, "full RTH", new(2025, 12, 23), new(2025, 12, 23), "original-full-rth", 2,
        BacktestingPreparedConfigurationValidation.Strategies.Select(s => new BacktestingPreparedStrategySettings(s, true,
            new("America/New_York", new(9, 30), new(11, 0)), [])).ToImmutableArray(),
        new(BacktestingPreparedLimits.MaximumSupportedPreparedBytes, 188929));

    [Fact]
    public void Full_rth_count_is_supported_without_widening_old_profile_defaults()
    {
        BacktestingPreparedConfigurationValidation.Definition(FullSession());
        Assert.Equal(67108864, new BacktestingPreparedLimits().MaximumPreparedBytes);
    }

    [Fact]
    public void Input_limits_remain_finite_and_legacy_expanded_rows_remain_bounded()
    {
        var d = FullSession();
        Assert.Throws<BacktestingControlFailure>(() => BacktestingPreparedConfigurationValidation.Definition(d with { Limits = d.Limits with { MaximumPreparedBytes = BacktestingPreparedLimits.MaximumSupportedPreparedBytes + 1 } }));
        Assert.Throws<BacktestingControlFailure>(() => BacktestingPreparedConfigurationValidation.Definition(d with { Limits = d.Limits with { MaximumReplayRows = 1000001 } }));
        Assert.Throws<BacktestingControlFailure>(() => BacktestingPreparedConfigurationValidation.Definition(d with { PayloadContractVersion = 1, Limits = d.Limits with { MaximumReplayRows = 4097 } }));
    }

    [Fact]
    public void Explicit_installer_recognizes_only_the_old_or_current_validated_payload_rule()
    {
        Assert.True(BacktestingPreparedStoreSchema.RequiresCapacityUpgrade("CHECK (((octet_length(payload) >= 1) AND (octet_length(payload) <= 67108864)))", true));
        Assert.False(BacktestingPreparedStoreSchema.RequiresCapacityUpgrade("CHECK (((octet_length(payload) >= 1) AND (octet_length(payload) <= 134217728)))", true));
    }

    [Theory]
    [InlineData("CHECK (octet_length(payload) >= 0 AND octet_length(payload) <= 67108864)", true)]
    [InlineData("CHECK (octet_length(payload) >= 1 AND octet_length(payload) <= 268435456)", true)]
    [InlineData("CHECK (octet_length(other_payload) >= 1 AND octet_length(other_payload) <= 67108864)", true)]
    [InlineData("CHECK (octet_length(payload) >= 1 AND octet_length(payload) <= 67108864)", false)]
    public void Unknown_or_unvalidated_schema_is_never_silently_replaced(string definition, bool validated)
        => Assert.Throws<InvalidDataException>(() => BacktestingPreparedStoreSchema.RequiresCapacityUpgrade(definition, validated));

    static BacktestingPreparedEsBarSource Bars(int count)
        => new(new("original-full-rth", new string('a',64), "normal-15s", true, "declared"),
            Enumerable.Range(1,count).Select(i=>new BacktestingPreparedEsBar(i*15_000_000_000L,i*15_000_000_000L,6000m,6001,5999)).ToImmutableArray());

    [Theory]
    [InlineData(3001)]
    [InlineData(4096)]
    public void Full_session_with_six_hour_prefix_retains_normal_fifteen_second_bars(int count)
        => BacktestingPreparedConfigurationValidation.DisplayBarHistory(Bars(count),new string('a',64));

    [Fact]
    public void Display_history_bound_does_not_relax_provenance_or_time_order()
    {
        Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedConfigurationValidation.DisplayBarHistory(Bars(4097),new string('a',64)));
        Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedConfigurationValidation.DisplayBarHistory(Bars(3001),new string('b',64)));
        var bars=Bars(3001);var invalid=bars with{Bars=bars.Bars.SetItem(1,bars.Bars[1] with{BarDateNs=1})};
        Assert.Throws<BacktestingControlFailure>(()=>BacktestingPreparedConfigurationValidation.DisplayBarHistory(invalid,new string('a',64)));
    }
}
