using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Actual owning trim/latch boundaries with explicitly synthetic account/source fixtures.
/// Exact immutable public-run source classification is tested separately in CapturedCalibrationPhaseTests.</summary>
public sealed class EsDailyCalibrationPhaseBoundaryTests
{
    static readonly DateTime At = new(2026,11,4,18,30,0,DateTimeKind.Utc);
    static GenerateFuturesItiSignalCommand Source(int offset) => new()
    {
        ContractId="ES20261218",ValueDate=new(2026,11,4),Timestamp=At.AddSeconds(offset),
        CommandId=Guid.NewGuid(),InputsFrozen=true
    };
    static BrokerAccountSnapshot Flat => new("SYNTHETIC-PHASE-TEST","USD",50000,50000,true,true,1,At,[]);
    static IEsDailyCalibrationSourceClassifier Classifier(params GenerateFuturesItiSignalCommand[] calibration)
    {
        var classifier=Substitute.For<IEsDailyCalibrationSourceClassifier>();
        classifier.IsCalibration(Arg.Any<GenerateFuturesItiSignalCommand>()).Returns(call=>
            calibration.Any(source=>ReferenceEquals(source,call.Arg<GenerateFuturesItiSignalCommand>())));
        return classifier;
    }
    [Fact]
    public void Only_a_proven_initial_prefix_is_trimmed_and_business_source_identity_is_preserved()
    {
        var first=Source(-2);var second=Source(-1);var business=Source(0);
        var result=EsDailyNativeIntake.TrimCalibrationPrefix([first,second,business],Classifier(first,second),Flat,"ES20261218",false,0);
        Assert.Same(business,Assert.Single(result));
        Assert.Equal(At,business.Timestamp);
    }
    [Theory]
    [InlineData("UnknownAccount")][InlineData("Long")][InlineData("Short")][InlineData("FundedSession")][InlineData("AlreadyObserved")]
    public void Exposure_uncertainty_or_existing_session_cannot_discard_calibration(string state)
    {
        var calibration=Source(-1);var business=Source(0);GenerateFuturesItiSignalCommand[] original=[calibration,business];
        var account=state switch
        {
            "UnknownAccount"=>Flat with { Complete=false },
            "Long"=>Flat with { Positions=[new("ES20261218",1,6000)] },
            "Short"=>Flat with { Positions=[new("ES20261218",-1,6000)] },
            _=>Flat
        };
        var error=Assert.Throws<InvalidOperationException>(()=>EsDailyNativeIntake.TrimCalibrationPrefix(original,
            Classifier(calibration),account,"ES20261218",state=="FundedSession",state=="AlreadyObserved"?1:0));
        Assert.Equal("ES_DAILY.CALIBRATION_REQUIRES_POSITION_RECOVERY",error.Message);
        Assert.Same(calibration,original[0]);Assert.Same(business,original[1]);
    }
    [Fact]
    public void No_proof_retains_every_source_and_nonprefix_calibration_fails_closed()
    {
        var business=Source(0);var calibration=Source(-1);GenerateFuturesItiSignalCommand[] sources=[business,calibration];
        Assert.Same(sources,EsDailyNativeIntake.TrimCalibrationPrefix(sources,null,Flat,"ES20261218",false,0));
        Assert.Same(sources,EsDailyNativeIntake.TrimCalibrationPrefix(sources,Classifier(),Flat,"ES20261218",false,0));
        Assert.Throws<InvalidDataException>(()=>EsDailyNativeIntake.TrimCalibrationPrefix(sources,Classifier(calibration),Flat,"ES20261218",false,0));
    }
    [Fact]
    public void A_genuine_postcutoff_missing_cohort_still_latches_and_later_valid_data_cannot_clear_it()
    {
        var missing=Source(0);GenerateFuturesItiSignalCommand[] sources=[missing];
        Assert.Same(sources,EsDailyNativeIntake.TrimCalibrationPrefix(sources,Classifier(),Flat,"ES20261218",false,0));
        var ns=(At.Ticks-DateTime.UnixEpoch.Ticks)*100;
        var session=new EsDailySessionDefinition
        {
            Id=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","SyntheticBoundary.v1"),
            Activation=new() { RthOpenUtc=At.AddHours(-4),FlattenUtc=At.AddHours(2) }
        };
        var poisoned=EsDailySessionCalculation.ObserveUnavailable(session,new(1,ns,6000,1,new()));
        Assert.True(poisoned.SourceInputsIncomplete);
        var valid=new EsDailySourceFrame(2,ns+1_000_000_000,6000,1,new()
        {
            EmaEventId=Guid.NewGuid(),AtrEventId=Guid.NewGuid(),BarEndNs=ns,PublishedNs=ns,
            Ema20=6000,Ema50=5990,Ema200=5980,Atr14=10
        });
        var after=EsDailySessionCalculation.Observe(poisoned,valid,Substitute.For<IEsDailyNativeDetector>(),true);
        Assert.True(after.SourceInputsIncomplete);Assert.Equal(2,after.LastOrdinal);
        Assert.True(session.SourceInputsIncomplete==false); // Original immutable state was not repaired or rewritten.
    }
}
