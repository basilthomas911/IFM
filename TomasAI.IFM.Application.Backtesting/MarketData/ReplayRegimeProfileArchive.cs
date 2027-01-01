using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

[MessagePackObject]
public sealed record ReplayRegimeProfileInput([property:Key(0)] RegimeDiscoveryParameterSet Parameters,
    [property:Key(1)] string PayloadSha256,[property:Key(2)] DateTime EffectiveFromUtc,
    [property:Key(3)] string Description,[property:Key(4)] string CreatedBy);

/// <summary>Authenticated data for the ordinary Development profile fallback. Never installs a prepared cache or a startup generation.</summary>
public sealed class ReplayRegimeProfileArchive
{
    readonly byte[] bytes;
    static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);
    public string Sha256{get;}
    public ReplayRegimeProfileArchive(ReadOnlySpan<byte> input,string expectedSha256)
    {
        if(input.Length is <1 or >4*1024*1024)throw new InvalidDataException("REPLAY.REGIME_PROFILES.ARCHIVE_BOUND");
        bytes=input.ToArray();Sha256=Convert.ToHexStringLower(SHA256.HashData(bytes));
        if(Sha256!=expectedSha256)throw new InvalidDataException("REPLAY.REGIME_PROFILES.ARCHIVE_HASH");
        _=Read();
    }
    public ReplayRegimeProfileInput[] Read()
    {
        var inputs=MessagePackSerializer.Deserialize<ReplayRegimeProfileInput[]>(bytes,Options);
        if(inputs is null||inputs.Length!=3||inputs.Any(input=>input?.Parameters is null)
            ||!inputs.Select(input=>input.Parameters.TargetHorizon).Order().SequenceEqual(new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly}.Order())
            ||inputs.Select(input=>input.Parameters.ParameterSetId).Distinct().Count()!=3)
            throw new InvalidDataException("REPLAY.REGIME_PROFILES.THREE_NORMAL_HORIZONS_REQUIRED");
        foreach(var input in inputs)
            if(input.EffectiveFromUtc.Kind!=DateTimeKind.Utc||input.EffectiveFromUtc==default||string.IsNullOrWhiteSpace(input.CreatedBy)
                ||new RegimeDiscoveryParameterSetValidationRules().Execute(input.Parameters).Length!=0
                ||!string.Equals(RegimeDiscoveryParameterPayload.ComputeSha256(input.Parameters),input.PayloadSha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("REPLAY.REGIME_PROFILES.PINNED_NORMAL_PROFILE_INVALID");
        return inputs;
    }
    public void RequireAvailable(ReplayTimeProvider clock)
    {
        if(Read().Any(input=>input.EffectiveFromUtc>clock.GetUtcNow().UtcDateTime))
            throw new ReplayNoCoverageException("RegimeProfilePublicationAvailability");
    }
    public static async Task<ReplayRegimeProfileArchive> LoadAsync(ReplayLocalFile input, ReplayTimeProvider clock, CancellationToken token)
    {
        if(input.Bytes is <1 or >4*1024*1024)throw new InvalidDataException("REPLAY.REGIME_PROFILES.ARCHIVE_BOUND");
        await using var verified=await VerifiedReplayArchive.OpenAsync(input.Path,input.Bytes,input.Sha256,token).ConfigureAwait(false);
        var bytes=new byte[checked((int)input.Bytes)];
        await verified.Input.ReadExactlyAsync(bytes,token).ConfigureAwait(false);
        var archive=new ReplayRegimeProfileArchive(bytes,input.Sha256);
        archive.RequireAvailable(clock);
        return archive;
    }
    public static byte[] Write(ReplayRegimeProfileInput[] profiles)=>MessagePackSerializer.Serialize(profiles,Options);
}
