using System.Security.Cryptography;
using System.Buffers;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>Stable keyed-wire commitment to the candidate input; calculated Portfolio requirements are an output.</summary>
public static class EsDailyExecutionPayloadHash
{
    public static string Compute(EsDailyExecutionProposal proposal)
    {
        var bytes=MessagePackSerializer.Serialize(proposal with { PayloadHash = string.Empty,
            Requirements = new CapacityRequirements(), IndependentlyDerivedRequirements = new CapacityRequirements(), CalculatedRiskEvidence = null });
        if(proposal.ExitEvidence is not null)return Convert.ToHexStringLower(SHA256.HashData(bytes));
        // Existing commitments used the original 22 keyed fields. A missing optional
        // close annotation must not invalidate already committed proposals on readback.
        var reader=new MessagePackReader(bytes);
        if(reader.ReadArrayHeader()!=23)throw new InvalidDataException("Unknown execution proposal wire layout.");
        var buffer=new ArrayBufferWriter<byte>(bytes.Length);var writer=new MessagePackWriter(buffer);
        writer.WriteArrayHeader(22);
        for(var field=0;field<22;field++)
        {
            var start=checked((int)reader.Consumed);reader.Skip();
            writer.WriteRaw(bytes.AsSpan(start,checked((int)reader.Consumed)-start));
        }
        if(!reader.TryReadNil()||!reader.End)throw new InvalidDataException("Unexpected legacy proposal extension.");
        writer.Flush();return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }
}
