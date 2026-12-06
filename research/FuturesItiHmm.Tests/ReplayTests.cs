using TomasAI.IFM.Research.FuturesItiHmm.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class ReplayTests
{
    const long Start = 1_800_000_000_000_000_000;
    static ResearchBar Bar(int i, int minutes = 1, decimal close = 100, decimal high = 101, decimal low = 99)
        => new(Start + i * minutes * MarketReplay.Minute, Start + (i + 1) * minutes * MarketReplay.Minute,
            close, high, low, close, Start + (i + 1) * minutes * MarketReplay.Minute + 1_000_000_000L);

    [Fact] public void AdxReadyAt28AndAdjacentChangeAt29()
    {
        var adx = new OhlcAdx();
        for (int i = 0; i < 29; i++)
        {
            var result = adx.Apply(Bar(i, close: 100 + i, high: 101 + i, low: 99 + i));
            Assert.Equal(i >= 27, result.Adx.HasValue); Assert.Equal(i >= 28, result.Change.HasValue);
            if (i >= 27) Assert.Equal(100m, result.Adx);
        }
    }
    [Fact] public void AdxDmTiesAndZeroRangesAreMeasuredZeros()
    {
        var adx = new OhlcAdx();
        for (int i = 0; i < 29; i++)
        {
            var result = adx.Apply(Bar(i, high: 100 + i, low: 100 - i));
            Assert.Equal(0, result.PlusDi); Assert.Equal(0, result.MinusDi);
        }
        Assert.Equal(0m, adx.Current!.Adx); Assert.Equal(0m, adx.Current.Change);
        var zero = new OhlcAdx(); for (int i = 0; i < 29; i++) zero.Apply(Bar(i, high: 100, low: 100));
        Assert.Equal(0m, zero.Current!.Adx);
    }
    [Fact] public void AdxRejectsMissingBarsAndLegacyDurations()
    {
        var adx = new OhlcAdx(); adx.Apply(Bar(0));
        Assert.Throws<ArgumentException>(() => adx.Apply(Bar(2)));
        Assert.Throws<ArgumentException>(() => new OhlcAdx().Apply(Bar(0, 5)));
        Assert.Throws<ArgumentException>(() => new OhlcAdx().Apply(Bar(0) with { Complete = false }));
    }
    [Fact] public void EmaAtrReadinessAndAvailabilityUseSourceCalculations()
    {
        var indicators = new QualifiedIndicators("ES20261218");
        for (int i = 0; i < 200; i++) indicators.Enqueue(Bar(i, 5, 100 + i, 101 + i, 99 + i), 5);
        var pre = indicators.At(Bar(12, 5).AvailableNs, Bar(12, 5).EndNs, 0); Assert.Null(pre.Atr);
        var atr = indicators.At(Bar(13, 5).AvailableNs, Bar(13, 5).EndNs, 0); Assert.Equal(2m, atr.Atr);
        var before = indicators.At(Bar(199, 5).EndNs, Bar(198, 5).EndNs, 0); Assert.Null(before.Ema200);
        var ready = indicators.At(Bar(199, 5).AvailableNs, Bar(199, 5).EndNs, 0);
        Assert.Equal(199.5m, ready.Ema200); Assert.Equal(2m, ready.Atr);
        var stale = indicators.At(Bar(200, 5).AvailableNs, Bar(200, 5).EndNs, 0); Assert.Null(stale.Atr);
    }
    [Theory]
    [InlineData(1, true)] [InlineData(-1, true)] [InlineData(1, false)] [InlineData(-1, false)]
    public void DocumentedWavePathsUseActualDetectorAndStop(int sign, bool success)
    {
        decimal[] prices = sign > 0 ? [5808,5811,5809,5812,5814,5816,5816.25m] : [5808,5805,5807,5804,5802,5800,5799.75m,5798.25m];
        if (!success) prices = sign > 0 ? [5808,5811,5809,5812,5814,5812,5810] : [5808,5805,5807,5804,5802,5804,5806];
        var date = new DateOnly(2026, 11, 27); var atr = new DailyItiAtrThreshold("ES20261218", 8,
            QualifiedIndicators.Utc(Start), QualifiedIndicators.Utc(Start), 1);
        ResearchDetector.Advance("ES20261218", date, Start, 5816, atr, null, out var state);
        if (sign > 0) { ResearchDetector.Advance("ES20261218", date, Start, 5800, atr, state, out var down); state = down; }
        ResearchDetector.Advance("ES20261218", date, Start, 5808, atr, state, out var dc); state = dc;
        var episode = new ResearchEpisode("ES20261218", $"fixture-{sign}", sign, 5808, 8, Start, Start + MarketReplay.Minute, atr);
        decimal previousStop = sign > 0 ? 5800 : 5816;
        for (int i = 0; i < prices.Length; i++)
        {
            var ns = Start + i * 1_000_000_000L;
            var emitted = ResearchDetector.Advance("ES20261218", date, ns, prices[i], atr, state, out var result);
            if (emitted) state = result;
            var stop = episode.Advance(ns, prices[i], emitted ? result.IntrinsicTimeMode : null,
                emitted ? (result.IntrinsicTimeTrend == IntrinsicTimeTrendType.UpTrend ? 1 : -1) : null,
                emitted ? result.BandLevel : null);
            Assert.True(sign * (stop.Stop - previousStop) >= 0); previousStop = stop.Stop;
            if (i == 3) Assert.True(stop.Tightened);
            if (sign < 0 && success && prices[i] == 5799.75m)
                Assert.Equal(IntrinsicTimeModeType.TrendOvershootExtended, state.IntrinsicTimeMode);
            if (sign > 0 && success && prices[i] == 5816) Assert.NotEqual(IntrinsicTimeModeType.TrendOvershootExtended, state.IntrinsicTimeMode);
            if (episode.Resolution is not null) break;
        }
        Assert.Equal(success ? 1 : 0, episode.Resolution!.Label);
        Assert.Equal(success ? "FirstExtension" : "StopFirst", episode.Resolution.Reason);
    }
    [Fact] public void StopCanResolveWithoutDetectorEventAndAuditOffGrid()
    {
        var atr = new DailyItiAtrThreshold("ES20261218", 8.1, QualifiedIndicators.Utc(Start), QualifiedIndicators.Utc(Start), 1);
        var e = new ResearchEpisode("ES20261218", "offgrid", 1, 5808, 8.1m, Start, Start + MarketReplay.Minute, atr);
        Assert.Equal(5799.9m, e.Advance(Start, 5808).Stop); Assert.Equal(5799.75m, e.Stop!.TickTrigger);
        e.Advance(Start + 100, 5799.75m); Assert.Equal(0, e.Resolution!.Label);
    }
    [Fact] public void CutoffExpiresBeforeTickAndCensoringHasNoBinaryLabel()
    {
        var atr = new DailyItiAtrThreshold("ES20261218", 8, QualifiedIndicators.Utc(Start), QualifiedIndicators.Utc(Start), 1);
        var e = new ResearchEpisode("ES20261218", "cutoff", 1, 5808, 8, Start, Start + MarketReplay.Minute, atr);
        e.Advance(Start, 5808); e.Advance(Start + MarketReplay.Minute, 5900, IntrinsicTimeModeType.TrendOvershootExtended, 1, 20);
        Assert.Equal("SessionCutoff", e.Resolution!.Reason); Assert.Equal(0, e.Resolution.Label);
        var c = new ResearchEpisode("ES20261218", "gap", -1, 5808, 8, Start, Start + MarketReplay.Minute, atr);
        c.Censor(Start + 100, "ContractRoll"); Assert.Null(c.Resolution!.Label);
    }
    [Fact] public void ProjectionUsesIndependentClonesAndMirroredFirstExtensions()
    {
        var atr = new DailyItiAtrThreshold("ES20261218", 8, QualifiedIndicators.Utc(Start), QualifiedIndicators.Utc(Start), 1);
        var date = new DateOnly(2026, 11, 27);
        foreach (var sign in new[] { 1, -1 })
        {
            ResearchDetector.Advance("ES20261218", date, Start, 5816, atr, null, out var seed);
            if (sign > 0) { ResearchDetector.Advance("ES20261218", date, Start, 5800, atr, seed, out var down); seed = down; }
            ResearchDetector.Advance("ES20261218", date, Start, 5808, atr, seed, out var dc);
            ResearchDetector.Advance("ES20261218", date, Start, sign > 0 ? 5816 : 5800, atr, dc, out var state);
            var original = state with { };
            Assert.Equal(sign > 0 ? 5816.25m : 5799.75m, ResearchDetector.Project(state, Start, sign > 0 ? 5816 : 5800));
            Assert.Equal(original, state);
        }
    }
    [Fact] public void VariedOhlcAdxMatchesIndependentDecimalReference()
    {
        // Independent Python decimal reference, 28-digit precision; close=100+(7*i mod 11), high=close+2, low=close-1.
        var a=new OhlcAdx();
        for(int i=0;i<40;i++)
        {
            decimal close=100+(7*i)%11;var v=a.Apply(Bar(i,close:close,high:close+2,low:close-1));
            if(i==27)Assert.InRange(Math.Abs((double)v.Adx!.Value-5.414642531644423252466573287),0,1e-10);
            if(i==28)Assert.InRange(Math.Abs((double)v.Change!.Value-.175709652034431108787127564),0,1e-10);
            if(i==39){Assert.InRange(Math.Abs((double)v.PlusDi-42.00701477957174462089296476),0,1e-10);
                Assert.InRange(Math.Abs((double)v.MinusDi-36.79278479815477696136723621),0,1e-10);
                Assert.InRange(Math.Abs((double)v.Adx!.Value-4.810320502396017403941281758),0,1e-10);}
        }
    }
    [Fact] public void FutureBarsCannotChangePastFeaturesAndMissingIntervalsRewarm()
    {
        var a=new QualifiedIndicators("ES20261218");var b=new QualifiedIndicators("ES20261218");
        for(int i=0;i<201;i++)
        {a.Enqueue(Bar(i,5),5);b.Enqueue(i==200?Bar(i,5,500,501,499):Bar(i,5),5);}
        var cutoff=Bar(199,5).AvailableNs;
        Assert.Equal(a.At(cutoff,Bar(199,5).EndNs,0),b.At(cutoff,Bar(199,5).EndNs,0));
        Assert.NotEqual(a.At(Bar(200,5).AvailableNs,Bar(200,5).EndNs,0),b.At(Bar(200,5).AvailableNs,Bar(200,5).EndNs,0));
        a.Enqueue(Bar(202,5),5);Assert.Null(a.At(Bar(202,5).AvailableNs,Bar(202,5).EndNs,0).Ema200);
        var adx=new OhlcAdx();for(int i=0;i<29;i++)adx.Apply(Bar(i));
        Assert.NotNull(adx.Apply(Bar(31),verifiedScheduledBreak:true).Change);
    }
    [Fact] public void AtrFreezeAndInvalidLineageDoNotUseFallback()
    {
        var at=QualifiedIndicators.Utc(Start);
        var atr=new DailyItiAtrThreshold("ES20261218",8,at,at,1);
        var episode=new ResearchEpisode("ES20261218","freeze",1,5808,8,Start,Start+MarketReplay.Minute,atr);
        episode.Advance(Start,5808);episode.Advance(Start+100,5812);
        Assert.Equal(8,episode.Threshold);Assert.Equal(5808,episode.Stop!.Stop);
        Assert.Throws<ArgumentException>(()=>episode.Advance(Start,5813));
        Assert.Throws<ArgumentException>(()=>new ResearchEpisode("ES20261218","wrong",1,5808,8,Start,Start+MarketReplay.Minute,atr with{ContractId="MES20261218"}));
        Assert.Throws<ArgumentException>(()=>new ResearchEpisode("ES20261218","stale",1,5808,8,Start,Start+MarketReplay.Minute,atr with{ObservedAtUtc=at.AddSeconds(-631)}));
        Assert.Throws<ArgumentException>(()=>new ResearchEpisode("ES20261218","future",1,5808,8,Start,Start+MarketReplay.Minute,atr with{CalculatedAtUtc=at.AddSeconds(1)}));
    }
    [Fact]public void OriginalRowsPreserveIdenticalTradesAndRejectReversedOrUnsupportedRecords()
    {
        var path=Path.Combine(Path.GetTempPath(),$"hmm-ticks-{Guid.NewGuid():N}.csv");
        const string header="event_ns,receive_ns,sequence,price,size,instrument,publisher,flags,action\n";
        try
        {
            File.WriteAllText(path,header+"1000,1100,1,5808.00,1,10252,1,0,84\n1000,1100,1,5808.00,1,10252,1,0,84\n");
            var ticks=MarketReplay.ReadTicks(path).ToArray();Assert.Equal(2,ticks.Length);Assert.Equal(1,ticks[0].SourceRow);Assert.Equal(2,ticks[1].SourceRow);
            File.WriteAllText(path,header+"1001,1100,1,5808.00,1,10252,1,0,84\n1000,1100,1,5808.00,1,10252,1,0,84\n");
            Assert.Throws<InvalidDataException>(()=>MarketReplay.ReadTicks(path).ToArray());
            File.WriteAllText(path,header+"1000,1100,1,5808.00,1,10252,1,128,84\n");
            Assert.Throws<InvalidDataException>(()=>MarketReplay.ReadTicks(path).ToArray());
        }
        finally{File.Delete(path);}
    }
    [Fact]public void FirstReadyAdxCanClassifyContextBeforeAdjacentChangeIsReady()
    {
        var s=new IndicatorSnapshot(8,30,20,10,new(28,40,10,25,null),0,0,0);
        Assert.Equal(0,MarketContext.Classify(s));Assert.False(s.FullReady);
        Assert.Equal(1,MarketContext.Classify(s with{Ema20=10,Ema200=30,Adx=new(29,10,40,25,0)}));
        Assert.Equal(2,MarketContext.Classify(s with{Adx=new(29,0,0,0,0)}));
        Assert.Equal(3,MarketContext.Classify(s with{Adx=new(29,10,10,22,0)}));
        Assert.Equal(4,MarketContext.Classify(s with{Ema200=null}));
    }
    [Fact]public void ScheduledMaintenanceAndWeekendCarryHistoryWhileMissingMinutesDoNot()
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        long N(int day,int h,int minute=0)=>(TimeZoneInfo.ConvertTimeToUtc(new DateTime(2025,11,day,h,minute,0),zone).Ticks-DateTime.UnixEpoch.Ticks)*100;
        Assert.True(MarketReplay.NormalScheduledBreak(N(3,17),N(3,18)));
        Assert.True(MarketReplay.NormalScheduledBreak(N(7,17),N(9,18)));
        Assert.False(MarketReplay.NormalScheduledBreak(N(3,17),N(4,18)));
        Assert.False(MarketReplay.NormalScheduledBreak(N(3,10),N(3,10,1)));
        Assert.False(MarketReplay.NormalScheduledBreak(N(8,17),N(8,18)));
    }
}
