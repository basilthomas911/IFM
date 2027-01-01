using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Uses the ordinary all-frame data-preparation owner before the ordinary operational gate reads its projections.</summary>
public sealed class ReplayStoredIndicatorPreparation(Func<DateOnly,CancellationToken,Task<bool>> warmup,IIndicatorHealthReader reader,
    ReplayTimeProvider clock,ReplayCausalBarrier barrier,string contractId):IApplicationOperationalPreparation
{
    public object? WarmupOwner=>warmup.Target;
    public IIndicatorHealthReader HealthReader=>reader;
    public object? Receipt{get;private set;}
    public static readonly string[] RequiredNames=["ADX14/DI","ATR14/Baseline","MACD9/12/26","RSI13","RSI14","Bollinger20/Baseline","Bollinger EMA20 centerline"];
    public async Task PrepareAsync(ApplicationStartupContext context,CancellationToken token)
    {
        if(clock.ReplayFrameId is not{} frame)throw new InvalidOperationException("HARNESS.INDICATORS.ACTUAL_FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity,frame);
        if(!await warmup(context.ValueDate,token).ConfigureAwait(false))throw new InvalidOperationException("HARNESS.INDICATORS.NORMAL_ALL_FRAME_PREPARATION_FAILED");
        var frames=IndicatorHealthRegistry.IntradayFrames.Append(TimeFrameType.Daily).ToArray();
        var actual=await reader.ReadAsync(context.ValueDate,token).ConfigureAwait(false);
        var selected=new List<IndicatorHealthEntry>();
        foreach(var timeFrame in frames)
        foreach(var name in RequiredNames)
        {
            var value=actual.SingleOrDefault(row=>row.ContractId==contractId&&row.TimeFrame==timeFrame&&row.Indicator==name);
            if(value is not{Ready:true})throw new InvalidOperationException($"HARNESS.INDICATORS.PROJECTION_NOT_READY:{timeFrame}/{name}:{value?.Reason??"Missing readback"}");
            selected.Add(value);
        }
        Receipt=new{clock.Identity.RunId,clock.Identity.Generation,LogicalCutUtc=clock.GetUtcNow(),NormalWarmupOwner=WarmupOwner?.GetType().FullName,
            Frames=frames,ActualProjectionReadback=selected.ToArray()};
    }
}
