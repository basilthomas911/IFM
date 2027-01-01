using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

[MessagePackObject]
public sealed record ReplayAssessmentProfileInput([property:Key(0)] MarketConditionAssessmentParameterSet Parameters,
    [property:Key(1)] string PayloadSha256,[property:Key(2)] DateTime EffectiveFromUtc,
    [property:Key(3)] DateTime? ExclusiveEndUtc,[property:Key(4)] string Description,[property:Key(5)] string CreatedBy);

/// <summary>One authored market profile, with the same three horizons and normal canonical hashes used by Development.</summary>
public sealed class ReplayAssessmentProfileArchive
{
    readonly byte[] bytes;
    static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);
    public string Sha256{get;}
    public ReplayAssessmentProfileArchive(ReadOnlySpan<byte> input,string expectedSha256)
    {
        if(input.Length is <1 or >4*1024*1024)throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.ARCHIVE_BOUND");
        bytes=input.ToArray();Sha256=Convert.ToHexStringLower(SHA256.HashData(bytes));
        if(Sha256!=expectedSha256)throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.ARCHIVE_HASH");
        _=Read();
    }
    public ReplayAssessmentProfileInput[] Read()
    {
        var inputs=MessagePackSerializer.Deserialize<ReplayAssessmentProfileInput[]>(bytes,Options);
        if(inputs is null||inputs.Length!=3||inputs.Any(input=>input?.Parameters is null)
            ||!inputs.Select(input=>input.Parameters.TargetHorizon).Order().SequenceEqual(new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly}.Order())
            ||inputs.Select(input=>input.Parameters.ParameterSetId).Distinct().Count()!=3
            ||inputs.Select(input=>input.Parameters.MarketProfileId).Distinct(StringComparer.Ordinal).Count()!=1)
            throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.THREE_NORMAL_HORIZONS_REQUIRED");
        foreach(var input in inputs)
        {
            input.Parameters.Validate();
            if(input.Parameters.InstrumentRoot!="ES"||input.EffectiveFromUtc.Kind!=DateTimeKind.Utc||input.EffectiveFromUtc==default
                ||input.ExclusiveEndUtc is {} end&&(end.Kind!=DateTimeKind.Utc||end<=input.EffectiveFromUtc)
                ||string.IsNullOrWhiteSpace(input.CreatedBy)||MarketConditionAssessmentHash.Parameters(input.Parameters)!=input.PayloadSha256)
                throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.PINNED_NORMAL_PROFILE_INVALID");
        }
        return inputs;
    }
    public void RequireAvailable(ReplayTimeProvider clock)
    {
        var now=clock.GetUtcNow().UtcDateTime;
        if(Read().Any(input=>input.EffectiveFromUtc>now||input.ExclusiveEndUtc is {} end&&now>=end))
            throw new ReplayNoCoverageException("AssessmentProfilePublicationAvailability");
    }
    public void RequireCoverage(DateTimeOffset startUtc,DateTimeOffset exclusiveEndUtc,ReplayRegimeProfileArchive regimes)
    {
        if(startUtc.Offset!=TimeSpan.Zero||exclusiveEndUtc.Offset!=TimeSpan.Zero||exclusiveEndUtc<=startUtc)
            throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.INVALID_REPLAY_RANGE");
        var published=regimes.Read();
        foreach(var input in Read())
        {
            if(input.EffectiveFromUtc>startUtc.UtcDateTime||input.ExclusiveEndUtc is {} end&&exclusiveEndUtc.UtcDateTime>end)
                throw new ReplayNoCoverageException("AssessmentPublicationChangeInsideReplayRange");
            var regime=published.Single(p=>p.Parameters.TargetHorizon==input.Parameters.TargetHorizon);
            if(regime.EffectiveFromUtc>startUtc.UtcDateTime||regime.Parameters.ParameterSetId!=input.Parameters.HorizonProfile.RegimeProfileId
                ||regime.Parameters.Version!=input.Parameters.HorizonProfile.RegimeProfileVersion)
                throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.REGIME_BINDING_MISMATCH");
        }
    }
    public static async Task<ReplayAssessmentProfileArchive> LoadAsync(ReplayLocalFile input,ReplayTimeProvider clock,CancellationToken token)
    {
        if(input.Bytes is <1 or >4*1024*1024)throw new InvalidDataException("REPLAY.ASSESSMENT_PROFILES.ARCHIVE_BOUND");
        await using var verified=await VerifiedReplayArchive.OpenAsync(input.Path,input.Bytes,input.Sha256,token).ConfigureAwait(false);
        var bytes=new byte[checked((int)input.Bytes)];await verified.Input.ReadExactlyAsync(bytes,token).ConfigureAwait(false);
        var archive=new ReplayAssessmentProfileArchive(bytes,input.Sha256);archive.RequireAvailable(clock);return archive;
    }
    public static byte[] Write(ReplayAssessmentProfileInput[] profiles)=>MessagePackSerializer.Serialize(profiles,Options);
}
