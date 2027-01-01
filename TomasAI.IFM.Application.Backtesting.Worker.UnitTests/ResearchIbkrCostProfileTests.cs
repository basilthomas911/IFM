using MessagePack;
using System.Buffers;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Application.TradeBroker.Mapping;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ResearchIbkrCostProfileTests
{
    [Theory][InlineData("2026-06-30","2.25","29.50")][InlineData("2026-07-01","2.24","29.48")][InlineData("2026-11-09","2.24","29.48")]
    public void Frozen_date_fee_and_roundtrip_cost_are_explicit(string date,string fee,string total)
    { Assert.Equal(decimal.Parse(fee,System.Globalization.CultureInfo.InvariantCulture),ResearchIbkrCostProfile.FeePerSide(DateOnly.Parse(date)));
      Assert.Equal(decimal.Parse(total,System.Globalization.CultureInfo.InvariantCulture),ResearchIbkrCostProfile.RoundTripCost(DateOnly.Parse(date))); }

    [Theory][InlineData(1)][InlineData(-1)]
    public void Separate_cost_keeps_quote_limits_and_actual_fill_prices_with_exact_cash_once(int direction)
    {
        var at=new DateTimeOffset(2026,11,9,14,30,0,TimeSpan.Zero);
        var time=new ReplayTimeProvider(at,new(Guid.NewGuid(),1));var clock=new BacktestingEmulatorClock(time);
        var settings=new BacktestingNormalFinancialSettings("RESEARCH",100000m,2.24m,TimeSpan.FromSeconds(2),
            EmulatorFuturesCashPolicies.IntradayEsVariationMargin,50000m,0,TimeSpan.Zero){
            ResearchCostProfileVersion=ResearchIbkrCostProfile.Version,ResearchSessionDate=new(2026,11,9)};
        var scenario=settings.BindResearchCosts(clock.CreateScenario(settings.Account,settings.InitialCapitalUsd,
            settings.CommissionPerContractSideUsd,settings.MaximumQuoteAge,settings.FuturesCashPolicy,settings.IntradayFuturesMarginPerContractUsd));
        var store=new InMemoryEmulatorLedgerStore();var ledger=new EmulatorLedger(scenario,clock,store);
        FrameworkOrderRequest Order(string id,int q,decimal price,bool closing)=>new("RESEARCH",id,Guid.NewGuid(),Guid.NewGuid(),
            FrameworkOrderShape.FuturesOutright,closing,[new(Guid.NewGuid(),"ES",q,null,null,null,50)],
            q*price,q*price,q*price,.25m,clock.UtcNow.AddMinutes(1),"approved","reference",50000,1000);
        EmulatorQuote Quote(decimal bid,decimal ask,long seq)=>new("ES",bid,ask,1,1,clock.UtcNow,1,seq,
            clock.IsolationScope+"/Databento/GLBX.MDP3/1/10252/controlled-research-cost-test");
        var openPrice=direction>0?6000.25m:6000m;var closePrice=direction>0?6001.25m:5999m;
        var opening=Order("open",direction,openPrice,false);ledger.Place(opening);
        Assert.Equal(1,ledger.PublishQuote(Quote(6000m,6000.25m,1)));
        Assert.Equal(99985.26m,ledger.Snapshot().CashBalance);
        time.AdvanceClockTo(at.AddSeconds(1));var close=Order("close",-direction,closePrice,true);ledger.Place(close);
        Assert.Equal(1,ledger.PublishQuote(direction>0?Quote(6001.25m,6001.50m,2):Quote(5998.75m,5999m,2)));
        var facts=ledger.Reconcile("open").Concat(ledger.Reconcile("close")).ToArray();
        var fees=facts.Where(f=>f.Kind==FrameworkObservationKind.Commission).ToArray();
        Assert.Equal(4.48m,fees.Sum(f=>f.Commission));Assert.Equal(25m,fees.Sum(f=>f.ModeledExecutionCostUsd));
        Assert.All(fees,f=>Assert.Equal(ResearchIbkrCostProfile.Version,f.ModeledExecutionCostProfile));
        Assert.Equal(openPrice,facts.Single(f=>f.Kind==FrameworkObservationKind.Execution&&f.BrokerOrderId=="open").Price);
        Assert.Equal(closePrice,facts.Single(f=>f.Kind==FrameworkObservationKind.Execution&&f.BrokerOrderId=="close").Price);
        Assert.Equal(100020.52m,ledger.Snapshot().CashBalance);Assert.Empty(ledger.Snapshot().Positions);
        var committed=ledger.Snapshot().CashBalance;ledger.Place(close);Assert.Equal(committed,ledger.Snapshot().CashBalance);
        Assert.Equal(committed,new EmulatorLedger(scenario,clock,store).Snapshot().CashBalance);
        Assert.Throws<InvalidDataException>(()=>new EmulatorLedger(scenario with{ResearchCostProfileVersion=null,ResearchSessionDate=null,ModeledExecutionCostPerContractSideUsd=0},clock,store));
        Assert.Throws<ArgumentException>(()=>new EmulatorLedger(scenario with{ReplaySlippageTicks=1},clock));
        var app=TradeBrokerMapper.ToApplication(fees[0]);Assert.Equal(2.24m,app.Commission);Assert.Equal(12.50m,app.ModeledExecutionCostUsd);
        Assert.Throws<InvalidDataException>(()=>(settings with{CommissionPerContractSideUsd=1m}).ValidateResearchCosts());
        Assert.Throws<InvalidDataException>(()=>settings.ValidateResearchCosts(new(2026,11,10)));
    }

    [Fact]
    public void Observation_identity_preserves_legacy_hash_but_changed_modeled_money_conflicts()
    {
        var fact=new TomasAI.IFM.Application.TradeBroker.Contracts.BrokerObservation{
            Kind=TomasAI.IFM.Application.TradeBroker.Contracts.BrokerObservationKind.Commission,
            ObservationId=Guid.NewGuid(),AccountAlias="RESEARCH",BrokerOrderId="order",Commission=2.24m};
        var method=typeof(TomasAI.IFM.Domain.Trade.Order.Broker.Realtime.BrokerOrderObservationBridge)
            .GetMethod("ContentHash",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
        string Hash(TomasAI.IFM.Application.TradeBroker.Contracts.BrokerObservation value)=>(string)method.Invoke(null,[value])!;
        var legacy=string.Join('|',fact.Kind,fact.AccountAlias,fact.BrokerOrderId,fact.OperationId,fact.ComponentId,
            fact.LegId,fact.ContractId,fact.ExternalExecutionId,fact.SignedQuantity,fact.Price,fact.Commission,
            fact.OrderRevision,fact.SourceEpoch,fact.SourceSequence,fact.OccurredAtUtc.Ticks,fact.Category,fact.Detail);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(legacy))),Hash(fact));
        var modeled=fact with{ModeledExecutionCostUsd=12.50m,ModeledExecutionCostProfile=ResearchIbkrCostProfile.Version};
        Assert.NotEqual(Hash(fact),Hash(modeled));Assert.NotEqual(Hash(modeled),Hash(modeled with{ModeledExecutionCostUsd=25m}));
    }

    [Fact]
    public void Normal_messagepack_observation_retains_separate_cost_and_old_arrays_default_to_zero()
    {
        var fact=new BrokerOrderObservationEvidence{ObservationId=Guid.NewGuid(),Kind=BrokerOrderObservationKind.Commission,
            Commission=2.24m,ModeledExecutionCostUsd=12.50m,ModeledExecutionCostProfile=ResearchIbkrCostProfile.Version};
        var bytes=MessagePackSerializer.Serialize(fact);var copy=MessagePackSerializer.Deserialize<BrokerOrderObservationEvidence>(bytes);
        Assert.Equal(fact,copy);
        var envelope=new BrokerOrderObservationReceivedEvent{Id=Guid.NewGuid(),Observation=fact};
        var normal=TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec.Shared;
        var roundtrip=normal.Deserialize<BrokerOrderObservationReceivedEvent>(1,normal.Serialize(envelope));
        Assert.Equal(12.50m,roundtrip.Observation.ModeledExecutionCostUsd);
        Assert.Equal(ResearchIbkrCostProfile.Version,roundtrip.Observation.ModeledExecutionCostProfile);
        var reader=new MessagePackReader(bytes);Assert.Equal(21,reader.ReadArrayHeader());var buffer=new ArrayBufferWriter<byte>();var writer=new MessagePackWriter(buffer);
        writer.WriteArrayHeader(19);for(var i=0;i<19;i++)writer.WriteRaw(reader.ReadRaw());writer.Flush();
        var old=MessagePackSerializer.Deserialize<BrokerOrderObservationEvidence>(buffer.WrittenMemory);
        Assert.Equal(0m,old.ModeledExecutionCostUsd);Assert.Null(old.ModeledExecutionCostProfile);
    }
}
