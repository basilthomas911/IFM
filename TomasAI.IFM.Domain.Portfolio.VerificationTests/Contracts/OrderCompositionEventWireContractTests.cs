using System.Reflection;
using FluentAssertions;
using MessagePack;
using Newtonsoft.Json;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Framework.Serialization;

namespace TomasAI.IFM.Domain.Portfolio.VerificationTests.Contracts;

/// <summary>Freezes the published numeric schemas of Order Composition terminal events.</summary>
public sealed class OrderCompositionEventWireContractTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(703)]
    public void Candidate_assignment_uses_slot_35_and_round_trips_without_reordering_existing_fields(int? fundId)
    {
        var source = new PortfolioOrderCandidate { CompositionId = Guid.NewGuid(), AssignedFundId = fundId };
        var bytes = MessagePackSerializer.Serialize(source, MessagePackBinarySerializer.ContentOptions);
        var reader = new MessagePackReader(bytes);
        reader.ReadArrayHeader().Should().Be(36);
        typeof(PortfolioOrderCandidate).GetProperty(nameof(PortfolioOrderCandidate.AssignedFundId))!
            .GetCustomAttribute<KeyAttribute>()!.IntKey.Should().Be(35);
        var restored = MessagePackBinarySerializer.Shared.Deserialize<PortfolioOrderCandidate>(bytes)!;
        restored.CompositionId.Should().Be(source.CompositionId);
        restored.AssignedFundId.Should().Be(fundId);
    }

    [Fact]
    public void Candidate_without_the_appended_assignment_retains_unassigned_semantics()
    {
        var source = new PortfolioOrderCandidate { CompositionId = Guid.NewGuid(), SetupTrade = new() { FundId = 703, OrderId = 4401, TradeId = 4701 } };
        var bytes = MessagePackSerializer.Serialize(source, MessagePackBinarySerializer.ContentOptions);
        var reader = new MessagePackReader(bytes);
        reader.ReadArrayHeader().Should().Be(36);
        var start = (int)reader.Consumed;
        for (var i = 0; i < 35; i++) reader.Skip();
        var end = (int)reader.Consumed;
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(buffer);
        writer.WriteArrayHeader(35); writer.WriteRaw(bytes.AsSpan(start, end - start)); writer.Flush();
        var old = MessagePackBinarySerializer.Shared.Deserialize<PortfolioOrderCandidate>(buffer.WrittenSpan.ToArray())!;
        old.AssignedFundId.Should().BeNull();
        old.CompositionId.Should().Be(source.CompositionId);
        old.SetupTrade.Should().Be(source.SetupTrade);
        old.FuturesStopRisk.Should().BeNull();
    }

    [Fact]
    public void Candidate_without_stop_risk_slot_hydrates_legacy_json_and_binary_without_inventing_stop_authority()
    {
        var source = new PortfolioOrderCandidate { CompositionId=Guid.NewGuid(), AssignedFundId=703,
            FuturesStopRisk=new("ES.Daily.EntryStop.v1",15,50,2,25,0,Guid.NewGuid(),2,new('a',64)) };
        var bytes=MessagePackSerializer.Serialize(source,MessagePackBinarySerializer.ContentOptions);
        var reader=new MessagePackReader(bytes); reader.ReadArrayHeader().Should().Be(37);
        var start=(int)reader.Consumed; for(int index=0;index<36;index++)reader.Skip(); var end=(int)reader.Consumed;
        var buffer=new System.Buffers.ArrayBufferWriter<byte>(); var writer=new MessagePackWriter(buffer);
        writer.WriteArrayHeader(36);writer.WriteRaw(bytes.AsSpan(start,end-start));writer.Flush();
        var old=MessagePackBinarySerializer.Shared.Deserialize<PortfolioOrderCandidate>(buffer.WrittenSpan.ToArray())!;
        old.AssignedFundId.Should().Be(703); old.FuturesStopRisk.Should().BeNull();
        MessagePackSerializer.Serialize(old,MessagePackBinarySerializer.ContentOptions).Should().Equal(buffer.WrittenSpan.ToArray(),
            "rehydrating a historical candidate must retain its exact approval fingerprint bytes");
        var legacyJson=JsonConvert.SerializeObject(source);
        var json=Newtonsoft.Json.Linq.JObject.Parse(legacyJson);json.Remove(nameof(PortfolioOrderCandidate.FuturesStopRisk));
        JsonConvert.DeserializeObject<PortfolioOrderCandidate>(json.ToString())!.FuturesStopRisk.Should().BeNull();
        System.Text.Json.JsonSerializer.Deserialize<PortfolioOrderCandidate>(json.ToString())!.FuturesStopRisk.Should().BeNull();
        typeof(PortfolioOrderCandidate).GetProperty(nameof(PortfolioOrderCandidate.FuturesStopRisk))!
            .GetCustomAttribute<KeyAttribute>()!.IntKey.Should().Be(36);
    }

    [Fact]
    public void Funding_is_append_only_and_omitted_legacy_fields_preserve_exact_request_fingerprints()
    {
        var at=new DateTime(2026,11,4,14,33,0,DateTimeKind.Utc);
        var stop=new PortfolioFuturesStopRisk("ES.Daily.EntryStop.v1",15,50,2,25,0,Guid.NewGuid(),2,new('a',64));
        var legacy=new PortfolioOrderCandidate{CompositionId=Guid.NewGuid(),FuturesStopRisk=stop,AssignedFundId=701};
        var oldBytes=MessagePackSerializer.Serialize(legacy,MessagePackBinarySerializer.ContentOptions);
        var oldHash=TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialCanonicalHash.Compute(legacy);
        var funding=new PortfolioFuturesFunding(PortfolioFuturesFunding.Version,1,0,25000,25000,1,1000,stop.PolicyId,2,stop.PolicyHash,new('b',64),"controlled-account",
            new(){EvidenceId=Guid.NewGuid(),Version=1,ContentHash=new('c',64),Source="IBKR-Emulator/GrossContractMargin/v1",Environment="Emulator",ObservedAtUtc=at,ValidUntilUtc=at.AddSeconds(1)},"").Seal();
        funding.IsValid.Should().BeTrue();
        var current=legacy with{FuturesFunding=funding};
        var bytes=MessagePackSerializer.Serialize(current,MessagePackBinarySerializer.ContentOptions);
        var reader=new MessagePackReader(bytes);reader.ReadArrayHeader().Should().Be(38);
        var restored=MessagePackBinarySerializer.Shared.Deserialize<PortfolioOrderCandidate>(bytes)!;
        restored.FuturesFunding.Should().Be(funding);
        var currentJson=JsonConvert.SerializeObject(current);
        JsonConvert.DeserializeObject<PortfolioOrderCandidate>(currentJson)!.FuturesFunding.Should().Be(funding);
        System.Text.Json.JsonSerializer.Deserialize<PortfolioOrderCandidate>(System.Text.Json.JsonSerializer.Serialize(current))!.FuturesFunding.Should().Be(funding);
        var fundedCommand=new EvaluatePortfolioOrderCompositionCommand{Body=current};
        MessagePackBinarySerializer.Shared.Deserialize<EvaluatePortfolioOrderCompositionCommand>(MessagePackBinarySerializer.Shared.Serialize(fundedCommand))!.Body.FuturesFunding.Should().Be(funding);
        var hydrated=MessagePackBinarySerializer.Shared.Deserialize<PortfolioOrderCandidate>(oldBytes)!;
        hydrated.FuturesFunding.Should().BeNull();
        MessagePackSerializer.Serialize(hydrated,MessagePackBinarySerializer.ContentOptions).Should().Equal(oldBytes);
        TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialCanonicalHash.Compute(hydrated).Should().Be(oldHash);
        var json=Newtonsoft.Json.Linq.JObject.Parse(JsonConvert.SerializeObject(current));json.Remove(nameof(PortfolioOrderCandidate.FuturesFunding));
        JsonConvert.DeserializeObject<PortfolioOrderCandidate>(json.ToString())!.FuturesFunding.Should().BeNull();
        System.Text.Json.JsonSerializer.Deserialize<PortfolioOrderCandidate>(json.ToString())!.FuturesFunding.Should().BeNull();
        var typed=new EvaluatePortfolioOrderCompositionCommand{Body=hydrated};
        MessagePackBinarySerializer.Shared.Deserialize<EvaluatePortfolioOrderCompositionCommand>(MessagePackBinarySerializer.Shared.Serialize(typed))!.Body.FuturesFunding.Should().BeNull();
        typeof(PortfolioOrderCandidate).GetProperty(nameof(PortfolioOrderCandidate.FuturesFunding))!.GetCustomAttribute<KeyAttribute>()!.IntKey.Should().Be(37);
    }

    /// <summary>Gets each terminal event type and its published number of keys.</summary>
    public static TheoryData<Type, int> Contracts => new()
    {
        { typeof(PortfolioOrderCompositionCompletedEvent), 16 },
        { typeof(PortfolioOrderCompositionFailedEvent), 15 },
        { typeof(PortfolioCloseOrderCompositionCompletedEvent), 17 },
        { typeof(PortfolioCloseOrderCompositionFailedEvent), 15 },
    };

    /// <summary>Verifies the direct schema remains contiguous and survives the standard serializer.</summary>
    [Theory, MemberData(nameof(Contracts))]
    public void Terminal_events_preserve_numeric_keys_and_round_trip(Type type, int keyCount)
    {
        var attribute = type.GetCustomAttribute<MessagePackObjectAttribute>();
        attribute.Should().NotBeNull();
        attribute!.AllowPrivate.Should().BeTrue();
        type.GetProperties()
            .Select(property => property.GetCustomAttribute<KeyAttribute>())
            .OfType<KeyAttribute>()
            .Select(key => key.IntKey!.Value)
            .Order()
            .Should().Equal(Enumerable.Range(0, keyCount));
        var value = Activator.CreateInstance(type)!;
        typeof(OrderCompositionEventWireContractTests)
            .GetMethod(nameof(RoundTrip), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(type)
            .Invoke(null, [value]);
    }

    [Fact]
    public void Previous_close_event_array_remains_readable_with_no_invented_target_facts()
    {
        var source=new PortfolioCloseOrderCompositionCompletedEvent { Id=Guid.NewGuid(),SchemaVersion=1 };
        var bytes=MessagePackSerializer.Serialize(source,MessagePackBinarySerializer.ContentOptions);
        var reader=new MessagePackReader(bytes);reader.ReadArrayHeader().Should().Be(17);
        var start=(int)reader.Consumed;for(var i=0;i<16;i++) reader.Skip();var end=(int)reader.Consumed;
        var buffer=new System.Buffers.ArrayBufferWriter<byte>();var writer=new MessagePackWriter(buffer);
        writer.WriteArrayHeader(16);writer.WriteRaw(bytes.AsSpan(start,end-start));writer.Flush();
        var old=MessagePackBinarySerializer.Shared.Deserialize<PortfolioCloseOrderCompositionCompletedEvent>(buffer.WrittenSpan.ToArray());
        old.Id.Should().Be(source.Id);old.SchemaVersion.Should().Be(1);old.ProjectionFacts.Should().BeNull();
    }

    static void RoundTrip<T>(T value)
    {
        var bytes = MessagePackBinarySerializer.Shared.Serialize(value)!;
        var restored = MessagePackBinarySerializer.Shared.Deserialize<T>(bytes)!;
        var settings = new JsonSerializerSettings { DateTimeZoneHandling = DateTimeZoneHandling.Utc };
        JsonConvert.SerializeObject(restored, settings).Should()
            .Be(JsonConvert.SerializeObject(value, settings));
    }
}
