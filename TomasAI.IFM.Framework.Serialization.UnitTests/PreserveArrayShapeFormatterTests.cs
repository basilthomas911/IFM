using MessagePack;
using Xunit;

namespace TomasAI.IFM.Framework.Serialization.UnitTests;

public sealed class PreserveArrayShapeFormatterTests
{
    [MessagePackObject]
    public sealed record Original([property: Key(0)] int Value);

    [MessagePackObject]
    public sealed record OriginalText([property: Key(0)] string Value);

    [MessagePackObject]
    [MessagePackFormatter(typeof(PreserveArrayShapeFormatter<CurrentText>))]
    public sealed record CurrentText([property: Key(0)] string Value, [property: Key(1)] string? Recovery);

    [MessagePackObject]
    [MessagePackFormatter(typeof(PreserveArrayShapeFormatter<Current>))]
    public sealed record Current
    {
        [Key(0)] public int Value { get; init; }
        [Key(1)] public string? Recovery { get; init; }
    }

    [Fact]
    public void Decoded_short_array_retains_its_bytes_without_retaining_a_payload_copy()
    {
        var original = MessagePackSerializer.Serialize(new Original(17));
        var decoded = MessagePackSerializer.Deserialize<Current>(original);
        Assert.Equal(17, decoded.Value);
        Assert.Null(decoded.Recovery);
        Assert.Equal(original, MessagePackSerializer.Serialize(decoded));
    }

    [Fact]
    public void New_objects_use_the_complete_shape_even_when_the_appended_value_is_null()
    {
        var bytes = MessagePackSerializer.Serialize(new Current { Value = 17 });
        var reader = new MessagePackReader(bytes);
        Assert.Equal(2, reader.ReadArrayHeader());
        Assert.Equal(bytes, MessagePackSerializer.Serialize(MessagePackSerializer.Deserialize<Current>(bytes)));
    }

    [Fact]
    public void Record_copies_and_recovery_changes_are_not_hidden_by_legacy_metadata()
    {
        var original = MessagePackSerializer.Serialize(new Original(17));
        var decoded = MessagePackSerializer.Deserialize<Current>(original);
        var changed = decoded with { Value = 19, Recovery = "recover" };
        var bytes = MessagePackSerializer.Serialize(changed);
        Assert.NotEqual(original, bytes);
        Assert.Equal(changed, MessagePackSerializer.Deserialize<Current>(bytes));
        var reader = new MessagePackReader(bytes);
        Assert.Equal(2, reader.ReadArrayHeader());
    }

    [Fact]
    public void Populating_a_legacy_instance_never_discards_the_new_field()
    {
        var decoded = MessagePackSerializer.Deserialize<Current>(MessagePackSerializer.Serialize(new Original(17)));
        typeof(Current).GetProperty(nameof(Current.Recovery))!.SetValue(decoded, "recover");
        var bytes = MessagePackSerializer.Serialize(decoded);
        Assert.Equal("recover", MessagePackSerializer.Deserialize<Current>(bytes).Recovery);
        var reader = new MessagePackReader(bytes);
        Assert.Equal(2, reader.ReadArrayHeader());
    }

    [Fact]
    public void Null_contract_round_trips()
    {
        var bytes = MessagePackSerializer.Serialize<Current?>(null);
        Assert.Null(MessagePackSerializer.Deserialize<Current?>(bytes));
    }

    [Fact]
    public void Legacy_shape_retention_respects_the_callers_old_spec_string_encoding()
    {
        var options = MessagePackSerializerOptions.Standard.WithOldSpec(true);
        var original = MessagePackSerializer.Serialize(new OriginalText(new string('x', 40)), options);
        var decoded = MessagePackSerializer.Deserialize<CurrentText>(original, options);
        Assert.Equal(original, MessagePackSerializer.Serialize(decoded, options));
    }
}
