using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

public sealed class RamOriginalAccountingTransportTests
{
    static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance);
    static (CommandAuditPayload Payload,PostFundTransactionsCommand Command) Original()
    {
        var path=Path.Combine(AppContext.BaseDirectory,"Fixtures","retained-principal-opening-command-audit.v1.json");
        using var row=JsonDocument.Parse(File.ReadAllBytes(path));
        var payload=JsonSerializer.Deserialize<CommandAuditPayload>(row.RootElement.GetProperty("command_payload"))!;
        Assert.Equal("FBB0EBE6A42F6BF8FDB2FC3A88EC033F330A090EC73DB18E9A0C9DEF52818FD0",Convert.ToHexString(SHA256.HashData(payload.Bytes)));
        var command=(PostFundTransactionsCommand)new CommandAuditMessagePackCodec().Deserialize(typeof(PostFundTransactionsCommand),payload.Bytes,(short)payload.Format,payload.Version,payload.Origin);
        return(payload,command);
    }
    static int Fields(byte[] bytes){var reader=new MessagePackReader(bytes);return reader.ReadArrayHeader();}

    [Fact] public void ActualHistoricalCommandRetainsBothItsSemanticAndTransportIdentities()
    {
        var (payload,command)=Original();var codec=new CommandAuditMessagePackCodec();
        Assert.Equal("DB46E3FCD5EC1238615E55DFD07CA88361BCFADB7AC102B9887A54B16E61EE2F",command.InputSha256);
        Assert.Equal(command.InputSha256,FinancialCanonicalHash.Request(command));
        Assert.True(codec.Matches(command,payload.Sha256));Assert.Equal(payload.Bytes,codec.Serialize(command).Bytes);
        Assert.All(command.Body.Items,item=>Assert.Equal(19,Fields(MessagePackSerializer.Serialize(item,Options))));
    }
    [Fact] public void ANewPostingStillWritesTheCompleteCurrentContract()
    {
        var (_,command)=Original();var fresh=command.Body.Items[0] with{};
        Assert.Equal(21,Fields(MessagePackSerializer.Serialize(fresh,Options)));
        Assert.Null(fresh.PositionRealization);Assert.Null(fresh.ExecutionGrantId);
    }
    [Theory][InlineData("grant")][InlineData("realization")][InlineData("both")]
    public void AppendedFinancialFactsAreNeverDroppedToMatchOldBytes(string mode)
    {
        var (payload,command)=Original();var source=command.Body.Items[0];var grant=Guid.NewGuid();
        var changed=source with{ExecutionGrantId=mode is "grant" or "both"?grant:null,
            PositionRealization=mode is "realization" or "both"?new(401,15,1):null};
        var bytes=MessagePackSerializer.Serialize(changed,Options);Assert.Equal(21,Fields(bytes));
        var reloaded=MessagePackSerializer.Deserialize<LedgerPostingRequest>(bytes,Options);
        Assert.Equal(changed.ExecutionGrantId,reloaded.ExecutionGrantId);Assert.Equal(changed.PositionRealization,reloaded.PositionRealization);
        var next=command with{Body=command.Body with{Items=[changed,command.Body.Items[1]]}};
        Assert.NotEqual(command.InputSha256,FinancialCanonicalHash.Request(next));
        Assert.False(new CommandAuditMessagePackCodec().Matches(next,payload.Sha256));
    }
    [Fact] public void ChangedOriginalBusinessFieldsCannotPassEitherOriginalIdentity()
    {
        var (payload,command)=Original();var changed=command with{Body=command.Body with{Items=[command.Body.Items[0] with{Amount=1},command.Body.Items[1]]}};
        Assert.NotEqual(command.InputSha256,FinancialCanonicalHash.Request(changed));
        Assert.False(new CommandAuditMessagePackCodec().Matches(changed,payload.Sha256));
    }
    [Fact] public void UnknownFutureFieldsCannotSilentlyRoundTripAsTheCurrentContract()
    {
        var (_,command)=Original();var old=MessagePackSerializer.Serialize(command.Body.Items[0],Options);
        var reader=new MessagePackReader(old);var count=reader.ReadArrayHeader();var buffer=new ArrayBufferWriter<byte>();
        var writer=new MessagePackWriter(buffer);writer.WriteArrayHeader(22);
        for(var i=0;i<count;i++)writer.WriteRaw(reader.ReadRaw());
        for(var i=count;i<22;i++)writer.WriteNil();writer.Flush();
        var future=buffer.WrittenSpan.ToArray();var decoded=MessagePackSerializer.Deserialize<LedgerPostingRequest>(future,Options);
        var current=MessagePackSerializer.Serialize(decoded,Options);
        Assert.Equal(21,Fields(current));Assert.False(future.AsSpan().SequenceEqual(current));
    }
}
