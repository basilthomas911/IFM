using MessagePack;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Exact original frozen sources from the failed-to-trade synthetic BullFade public run.
/// No actors/database/native replay; assertions call the actual run-owned classifier.</summary>
public sealed class CapturedCalibrationPhaseTests
{
    static readonly Guid Run = Guid.Parse("0fd74183-d5f3-409e-5f82-7250224bc7c8");
    static readonly DateTimeOffset Business = new DateTimeOffset(2026,11,4,17,55,0,TimeSpan.Zero).AddMilliseconds(100);
    [MessagePackObject] public sealed record Inner([property:Key(0)] GenerateFuturesItiSignalCommand Command);
    [MessagePackObject] public sealed record Outer([property:Key(0)] Inner Source,[property:Key(1)] string OriginWire);
    internal static GenerateFuturesItiSignalCommand Decode(string value)
    {
        var envelope=MessagePackSerializer.Deserialize<Outer>(Convert.FromBase64String(value));
        MessageOrigins.Restore(envelope.Source.Command,MessageOriginBinary.Deserialize(envelope.OriginWire));
        return envelope.Source.Command;
    }
    sealed class Fixture : IDisposable
    {
        internal readonly ReplayTimeProvider Clock = new(Business,new(Run,1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalBarrier.Work Root;
        internal readonly IDisposable Scope;
        internal readonly ReplayCalibrationSourceAdmission Admission;
        internal Fixture()
        {
            Barrier=new(Clock.Identity);Root=Barrier.BeginFrame(Clock.Identity,1);
            Scope=Clock.EnterReplayFrame(Run,Clock.WorkerGenerationId,Root.FrameId);
            Admission=new(Clock,Barrier);
            Assert.Equal(Guid.Parse("37ea4ce4-49ab-8f16-90d9-4f0af7c68132"),Clock.WorkerGenerationId);
        }
        internal void Register(GenerateFuturesItiSignalCommand source) => Admission.Register(Root,source.ContractId,source.ValueDate,
            source.SourceCursor!,new(source.SourceCursor!.ReceivedAtUtc),Business);
        public void Dispose(){Admission.Dispose();Scope.Dispose();Root.CompleteAfterDurableEffectsRegistered();}
    }
    [Fact]
    public void Original_first_two_are_initialization_only_but_genuine_third_is_not()
    {
        using var f=new Fixture();var first=Decode(Input1);var second=Decode(Input2);var third=Decode(Input3);
        Assert.Equal("MORNING.COMPLETED_EMA_NOT_CAUSAL",first.MorningObservation!.UnavailableReason);
        Assert.Equal(Guid.Empty,first.MorningObservation.EmaObservationId);
        Assert.Equal(Guid.Empty,second.MorningObservation!.EmaObservationId);
        Assert.NotEqual(Guid.Empty,third.MorningObservation!.EmaObservationId);
        f.Register(first);f.Register(second);
        Assert.True(f.Admission.IsCalibration(first));Assert.True(f.Admission.IsCalibration(second));
        Assert.False(f.Admission.IsCalibration(third));
        Assert.True(first.Timestamp<Business.UtcDateTime);Assert.True(second.Timestamp<Business.UtcDateTime);
        Assert.True(third.Timestamp>=Business.UtcDateTime);
        Assert.Equal(first.SourceCursor!.Ordinal+2,third.SourceCursor!.Ordinal);
    }
    [Theory]
    [InlineData("Run")][InlineData("Epoch")][InlineData("Frame")][InlineData("Domain")][InlineData("Contract")][InlineData("Receive")]
    public void Foreign_or_changed_exact_source_is_never_classified_as_calibration(string mutation)
    {
        using var f=new Fixture();var first=Decode(Input1);f.Register(first);var original=MessageOrigins.Get(first)!;
        var changed=first with { SourceCursor=mutation=="Epoch"?first.SourceCursor! with { Epoch=Guid.NewGuid() }:
            mutation=="Receive"?first.SourceCursor! with { ReceivedAtUtc=first.SourceCursor!.ReceivedAtUtc.AddTicks(1) }:first.SourceCursor,
            ContractId=mutation=="Contract"?"NQ20261218":first.ContractId };
        MessageOrigins.Restore(changed,new(original.OriginatedAtUtc,mutation=="Domain"?"foreign":original.ClockDomainId,
            mutation=="Run"?Guid.NewGuid():original.RunId,original.Generation,original.CausationId,
            mutation=="Frame"?Guid.NewGuid():original.ReplayFrameId,original.ReplayMessageId));
        Assert.False(f.Admission.IsCalibration(changed));Assert.True(f.Admission.IsCalibration(first));
    }
    [Fact]
    public void Delayed_exchange_time_on_a_later_business_root_is_not_trimmed()
    {
        using var f=new Fixture();var first=Decode(Input1);f.Register(first);var original=MessageOrigins.Get(first)!;
        var delayed=first with { };MessageOrigins.Restore(delayed,new(Business.AddSeconds(1),original.ClockDomainId,
            original.RunId,original.Generation,original.CausationId,Guid.NewGuid(),Guid.NewGuid()));
        Assert.True(delayed.Timestamp<Business.UtcDateTime);Assert.False(f.Admission.IsCalibration(delayed));
    }
    [Fact]
    public void Postcutoff_missing_EMA_cannot_be_registered_as_initialization()
    {
        using var f=new Fixture();var third=Decode(Input3);var missing=third with { MorningObservation=third.MorningObservation! with { EmaObservationId=Guid.Empty } };
        Assert.False(f.Admission.IsCalibration(missing));
        Assert.Throws<InvalidDataException>(()=>f.Register(missing));
    }
    const string Input1 = "kpbcABfZJDYyYjgwNGM1LWM4NGMtN2M1MC01OTFjLWVlYzI2NThiNzM4ZJQCt0Z1dHVyZXNJdGlTaWduYWxDb21tYW5kuEdlbmVyYXRlRnV0dXJlc0l0aVNpZ25hbLlFUzIwMjYxMjE4LjIwMjYxMTA0LkRhaWx5wpOqRVMyMDI2MTIxOM4AC0pTAc1OKwCqRVMyMDI2MTIxOM4AC0pTAdb/autxdMtAt3AAAAAAAMsAAAAAAAAAAM4AC0pTlapFUzIwMjYxMjE4y0AEAAAAAAAA1v9q63E41v9q63F0AMOYqUdMQlguTURQMwHNKAzZJDM3ZWE0Y2U0LTQ5YWItOGYxNi05MGQ5LTRmMGFmN2M2ODEzMgHNBHDW/2rrcXTX/wAAD6Bq63F0w8DDwtkkMDAwMDAwMDAtMDAwMC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAwnNkkNjlhZTM0NzMtOTA2ZS00ZDc3LTgzM2QtYjljMjFhY2E2Mjgwzxjk6SXDTYgACsDAwMDA2SQwMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0wMDAwMDAwMDAwMDDZIE1PUk5JTkcuQ09NUExFVEVEX0VNQV9OT1RfQ0FVU0FMw8PAzwjfOpy+13RA2S5iYWNrdGVzdGluZy8wZmQ3NDE4M2Q1ZjM0MDllNWY4MjcyNTAyMjRiYzdjOC8x2SQwZmQ3NDE4My1kNWYzLTQwOWUtNWY4Mi03MjUwMjI0YmM3YzjZJDM3ZWE0Y2U0LTQ5YWItOGYxNi05MGQ5LTRmMGFmN2M2ODEzMtkkNjlhZTM0NzMtOTA2ZS00ZDc3LTgzM2QtYjljMjFhY2E2Mjgw2bxTVTFQQTBCMDE3NmNPdDhJTGdBZlltRmphM1JsYzNScGJtY3ZNR1prTnpReE9ETmtOV1l6TkRBNVpUVm1PREkzTWpVd01qSTBZbU0zWXpndk1ZTkIxdy96MVo1QVg0SnlVQ0pMeDhqa1RPbzNxMGtXajVEWlR3cjN4b0V5Y3pTdWFXNlFkMDJEUGJuQ0dzcGlnRVRnLzhOT3NqMkRobStKbjlQR1Y5MWt6NHBLMXdkUlQ3TU9uNGNQMGcwQg==";
    const string Input2 = "kpbcABfZJGZhMmNlNTRhLTg3Y2MtYmE2NC04N2IyLWJmNGM2N2Q1ZGJmYZQCt0Z1dHVyZXNJdGlTaWduYWxDb21tYW5kuEdlbmVyYXRlRnV0dXJlc0l0aVNpZ25hbLlFUzIwMjYxMjE4LjIwMjYxMTA0LkRhaWx5wpOqRVMyMDI2MTIxOM4AC0pTAc1OKwCqRVMyMDI2MTIxOM4AC0pTAdf/BMS0AGrrcXTLQLdwAAAAAADLAAAAAAAAAADOAAtKU5WqRVMyMDI2MTIxOMtABAAAAAAAANb/autxONb/autxdADDmKlHTEJYLk1EUDMBzSgM2SQzN2VhNGNlNC00OWFiLThmMTYtOTBkOS00ZjBhZjdjNjgxMzICzQRx1/8ExLQAautxdNf/BMTDoGrrcXTDwMPC2SQwMDAwMDAwMC0wMDAwLTAwMDAtMDAwMC0wMDAwMDAwMDAwMDCc2SRjMDU2MTMxZS0zYzhlLTQyNGMtODU2OS1hNTMyN2I4NTE4MzjPGOTpJcR+tQAKwMDAwMDZJDAwMDAwMDAwLTAwMDAtMDAwMC0wMDAwLTAwMDAwMDAwMDAwMNkgTU9STklORy5DT01QTEVURURfRU1BX05PVF9DQVVTQUzDw8DPCN86nL7XdEDZLmJhY2t0ZXN0aW5nLzBmZDc0MTgzZDVmMzQwOWU1ZjgyNzI1MDIyNGJjN2M4LzHZJDBmZDc0MTgzLWQ1ZjMtNDA5ZS01ZjgyLTcyNTAyMjRiYzdjONkkMzdlYTRjZTQtNDlhYi04ZjE2LTkwZDktNGYwYWY3YzY4MTMy2SRjMDU2MTMxZS0zYzhlLTQyNGMtODU2OS1hNTMyN2I4NTE4MzjZvFNVMVBBMEIwMTc2Y090OElMZ0FmWW1GamEzUmxjM1JwYm1jdk1HWmtOelF4T0ROa05XWXpOREE1WlRWbU9ESTNNalV3TWpJMFltTTNZemd2TVlOQjF3L3oxWjVBWDRKeVVDSkx4OGprVE9vM3Ewa1dqNURaVHdyM3hvRXlIaE5Xd0k0OFRFS0ZhYVV5ZTRVWU9FVGcvOE5Pc2oyRGhtK0puOVBHVjkyaGQ3NnBmb3BIUmFkanFIaDdrWVUz";
    const string Input3 = "kpbcABfZJDc1ZmJiODY0LThjNzYtY2QyMi1iMDhjLWQyNTk4OTBhZTRjZJQCt0Z1dHVyZXNJdGlTaWduYWxDb21tYW5kuEdlbmVyYXRlRnV0dXJlc0l0aVNpZ25hbLlFUzIwMjYxMjE4LjIwMjYxMTA0LkRhaWx5wpOqRVMyMDI2MTIxOM4AC0pTAc1OKwCqRVMyMDI2MTIxOM4AC0pTAdb/autxdctAt3AAAAAAAMsAAAAAAAAAAM4AC0pTlapFUzIwMjYxMjE4y0AEAAAAAAAA1v9q63E41v9q63F0AMOYqUdMQlguTURQMwHNKAzZJDM3ZWE0Y2U0LTQ5YWItOGYxNi05MGQ5LTRmMGFmN2M2ODEzMgPNBHLW/2rrcXXX/wAAD6Bq63F1w8DDwtkkMDAwMDAwMDAtMDAwMC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAwnNkkYTVhYTc4OGYtOWRiMS00MDJlLTliZWQtMjcyYzBkNDY4ZDE1zxjk6SX+6FIACtb/autxdNb/autxdL41OTk3LjEyNDk5OTk5OTU5MjIzNjEwNzQ1MTUxODi+NTk5My4zNzQ2NTg2NDg3ODk3NTU2MzQ5MDA5NTQ3vjU5NzQuMjIyMTc1MzY4ODUzNTM4MjgxMjczNTM1ONkkMTFmM2RjY2ItM2E4Ni1hYWY0LTQxZWYtZjdiMzFiYjlmNWE5wMPDwM8I3zqcv2DIitkuYmFja3Rlc3RpbmcvMGZkNzQxODNkNWYzNDA5ZTVmODI3MjUwMjI0YmM3YzgvMdkkMGZkNzQxODMtZDVmMy00MDllLTVmODItNzI1MDIyNGJjN2M42SQzN2VhNGNlNC00OWFiLThmMTYtOTBkOS00ZjBhZjdjNjgxMzLZJGE1YWE3ODhmLTlkYjEtNDAyZS05YmVkLTI3MmMwZDQ2OGQxNdm8U1UxUEE0cklZTCtjT3Q4SUxnQWZZbUZqYTNSbGMzUnBibWN2TUdaa056UXhPRE5rTldZek5EQTVaVFZtT0RJM01qVXdNakkwWW1NM1l6Z3ZNWU5CMXcvejFaNUFYNEp5VUNKTHg4amtUT28zcTBrV2o1RFpUd3IzeG9FeWozaXFwYkdkTGtDYjdTY3NEVWFORlJBa0t0MHZGTnFKdlFYMWs0NzNPR2VnRVJSMXVtZWtTcTRicTJiTmk4bEU=";
}

