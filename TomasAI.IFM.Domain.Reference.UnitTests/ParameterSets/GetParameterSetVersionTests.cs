using MessagePack;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;

public sealed class GetParameterSetVersionTests
{
    [Theory]
    [InlineData(ParameterVersionStatus.Draft)]
    [InlineData(ParameterVersionStatus.Published)]
    [InlineData(ParameterVersionStatus.Retired)]
    public async Task Actor_receive_preserves_exact_bytes_including_current_lifecycle(ParameterVersionStatus status)
    {
        var (context, store) = Context();
        var value = Version(status);
        store.GetParameterSetVersionAsync(value.Reference.SetId, value.Reference.Version, default).Returns(value);
        var query = Wire(value.Reference);
        await ParameterStartupQueryTests.ReceiveAsync(context, query);
        await context.Received(1).ReplyAsync(query.Subject.ThreadId, query.Subject.Verb,
            Arg.Is<ServiceResult<ParameterSetVersion?>>(reply => reply.Success && reply.Value == value));
        await store.Received(1).GetParameterSetVersionAsync(value.Reference.SetId, value.Reference.Version, default);
        Assert.DoesNotContain(store.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(IConfigurationDbReadContext.GetParameterSetSnapshotAsync));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("hash")]
    [InlineData("component")]
    [InlineData("version")]
    public async Task Missing_or_foreign_full_reference_is_not_substituted(string mismatch)
    {
        var (context, store) = Context();
        var value = Version(ParameterVersionStatus.Published);
        var requested = mismatch switch
        {
            "hash" => value.Reference with { PayloadSha256 = new('f', 64) },
            "component" => value.Reference with { ComponentCode = "other" },
            "version" => value.Reference with { Version = 999 },
            _ => value.Reference
        };
        store.GetParameterSetVersionAsync(requested.SetId, requested.Version, default)
            .Returns(mismatch == "missing" ? null : value);
        Assert.Null(await Wire(requested).ExecuteAsync(context, context.Logger, default));
    }

    [Fact]
    public async Task Every_call_observes_current_metadata_even_when_reference_and_payload_stay_identical()
    {
        var (context, store) = Context();
        var published = Version(ParameterVersionStatus.Published);
        var retired = published with { Status = ParameterVersionStatus.Retired, RetiredAtUtc = published.CreatedAtUtc.AddDays(2), CatalogRevision = 7 };
        store.GetParameterSetVersionAsync(published.Reference.SetId, 1, default).Returns(published, retired);
        var query = Wire(published.Reference);
        Assert.Equal(published, await query.ExecuteAsync(context, context.Logger, default));
        Assert.Equal(retired, await query.ExecuteAsync(context, context.Logger, default));
        await store.Received(2).GetParameterSetVersionAsync(published.Reference.SetId, 1, default);
    }

    [Fact]
    public async Task Requested_projection_corruption_propagates_without_success_reply()
    {
        var (context, store) = Context();
        var value = Version(ParameterVersionStatus.Published);
        store.GetParameterSetVersionAsync(value.Reference.SetId, 1, default)
            .Returns(Task.FromException<ParameterSetVersion?>(new InvalidDataException("PARAM.PROJECTION_CONTENT_MISMATCH")));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Wire(value.Reference).ExecuteAsync(context, context.Logger, default).AsTask());
        Assert.Equal("PARAM.PROJECTION_CONTENT_MISMATCH", error.Message);
        Assert.DoesNotContain(context.ReceivedCalls(), call => call.GetMethodInfo().Name == "ReplyAsync");
    }

    [Fact]
    public async Task Read_policy_and_cancellation_are_checked_before_storage()
    {
        var (context, store) = Context();
        var query = Wire(Version(ParameterVersionStatus.Published).Reference);
        using var stop = new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.ExecuteAsync(context, context.Logger, stop.Token).AsTask());
        Assert.Empty(store.ReceivedCalls());
        context.AccessPolicy.When(policy => policy.Demand(ParameterCapability.Read)).Do(_ => throw new UnauthorizedAccessException());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => query.ExecuteAsync(context, context.Logger, default).AsTask());
        Assert.Empty(store.ReceivedCalls());
    }

    static GetParameterSetVersionQuery Wire(ParameterVersionRef reference) => MessagePackSerializer.Deserialize<GetParameterSetVersionQuery>(
        MessagePackSerializer.Serialize(new GetParameterSetVersionQuery { Reference = reference,
            Subject = new(ActorType.Query, GetParameterSetVersionQuery.Actor, GetParameterSetVersionQuery.Verb, ActorEntityId.Default.Format()) }));

    static (IParameterSetQueryContext Context, IConfigurationDbContext Store) Context()
    {
        var context = Substitute.For<IParameterSetQueryContext>(); var store = Substitute.For<IConfigurationDbContext>();
        context.ConfigurationDb.Returns(store);
        context.AccessPolicy.Returns(Substitute.For<IParameterAccessPolicy>());
        context.Logger.Returns(Substitute.For<ILogger<ParameterSetQueryActor>>());
        return (context, store);
    }

    static ParameterSetVersion Version(ParameterVersionStatus status)
    {
        var id = Guid.NewGuid(); var value = new FuturesItiSignalParameterModel().CreateTypedDraft(id);
        return new(new(id, 1, value.ComponentCode, ParameterValueCodec.Hash(value)), "Current name", "Current description", value.SchemaVersion,
            status, "", new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), "test",
            PublishedAtUtc: status == ParameterVersionStatus.Draft ? null : new(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc),
            RetiredAtUtc: status == ParameterVersionStatus.Retired ? new(2026, 11, 3, 0, 0, 0, DateTimeKind.Utc) : null,
            CatalogRevision: 5) { Parameters = value };
    }
}
