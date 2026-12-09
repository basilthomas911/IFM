using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using Xunit;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.OrderComposition;

public sealed class PortfolioEntryApprovalFingerprintTests
{
    [Fact]
    public void Stop_risk_is_bound_to_approval_but_absent_optional_evidence_preserves_legacy_bytes()
    {
        var legacy = new PortfolioEntryApproval { Request = new() { Body = new() { AssignedFundId=703 } } }.Seal();
        var roundtrip = MessagePackSerializer.Deserialize<PortfolioEntryApproval>(MessagePackSerializer.Serialize(legacy));
        Assert.True(roundtrip.HasValidFingerprint());
        Assert.Null(roundtrip.Request.Body.FuturesStopRisk);
        Assert.Equal(MessagePackSerializer.Serialize(legacy),MessagePackSerializer.Serialize(roundtrip));
        var stop = new PortfolioFuturesStopRisk("ES.Daily.EntryStop.v1",15,50,2,25,0,Guid.NewGuid(),2,new('a',64));
        var changed=legacy with { Request=legacy.Request with { Body=legacy.Request.Body with { FuturesStopRisk=stop } } };
        Assert.False(changed.HasValidFingerprint());
        var sealedCurrent=changed.Seal();
        Assert.True(MessagePackSerializer.Deserialize<PortfolioEntryApproval>(MessagePackSerializer.Serialize(sealedCurrent)).HasValidFingerprint());
    }
    [Fact]
    public void Changing_assigned_fund_invalidates_the_request_hash_and_prepared_approval()
    {
        var request = new EvaluatePortfolioOrderCompositionCommand { Body = new() { AssignedFundId = 703 } };
        request = request with { InputSha256 = FinancialCanonicalHash.Request(request) };
        var approval = new PortfolioEntryApproval { Request = request }.Seal();
        var changed = request with { Body = request.Body with { AssignedFundId = 704 } };
        Assert.NotEqual(request.InputSha256, FinancialCanonicalHash.Request(changed));
        Assert.False((approval with { Request = changed }).HasValidFingerprint());
        var unassigned = request with { Body = request.Body with { AssignedFundId = null } };
        Assert.NotEqual(request.InputSha256, FinancialCanonicalHash.Request(unassigned));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(70000)]
    [InlineData(300000)]
    public void Streaming_preserves_the_exact_v1_digest_across_buffer_boundaries(int size)
    {
        var value = new PortfolioEntryApproval
        {
            DecisionSessionId = Guid.Parse("c7d62214-e727-4c6b-8874-8fad39441936"),
            ProducedAtUtc = new(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc),
            ValidUntilUtc = new(2026, 11, 20, 15, 0, 2, DateTimeKind.Utc),
            Funds = [new(1, false, new string('x', size), null)]
        };
        using var old = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        old.AppendData("IFM.PortfolioEntryApproval.v1\0"u8);
        old.AppendData(MessagePackSerializer.Serialize(value));
        var expected = Convert.ToHexString(old.GetHashAndReset());

        var sealedValue = value.Seal();

        Assert.Equal(expected, sealedValue.PayloadSha256);
        Assert.True(sealedValue.HasValidFingerprint());
        Assert.True(MessagePackSerializer.Deserialize<PortfolioEntryApproval>(MessagePackSerializer.Serialize(sealedValue)).HasValidFingerprint());
    }

    [Fact]
    public void Oversized_evidence_still_has_a_hard_bound()
    {
        var value = new PortfolioEntryApproval { Funds = [new(1, false, new string('x', 1024 * 1024 + 1), null)] };
        var error = Assert.ThrowsAny<Exception>(() => value.Seal());
        Assert.Contains("ENTRY.APPROVAL.TOO_LARGE", error.ToString());
    }
}
