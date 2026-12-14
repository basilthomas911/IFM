using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>Stable keyed-wire commitment to the candidate input; calculated Portfolio requirements are an output.</summary>
public static class EsDailyExecutionPayloadHash
{
    public static string Compute(EsDailyExecutionProposal proposal) => Convert.ToHexStringLower(SHA256.HashData(
        MessagePackSerializer.Serialize(proposal with { PayloadHash = string.Empty,
            Requirements = new CapacityRequirements(), IndependentlyDerivedRequirements = new CapacityRequirements(), CalculatedRiskEvidence = null })));
}
