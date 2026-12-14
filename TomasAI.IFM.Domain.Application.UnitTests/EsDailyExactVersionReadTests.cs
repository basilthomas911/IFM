using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyExactVersionReadTests
{
    [Theory]
    [InlineData(ParameterVersionStatus.Draft)]
    [InlineData(ParameterVersionStatus.Published)]
    [InlineData(ParameterVersionStatus.Retired)]
    public async Task Fresh_version_read_preserves_lifecycle_for_existing_bundle_validator(ParameterVersionStatus status)
    {
        var api = Substitute.For<IParameterSetsApi>(); var value = Value(status);
        var scope=EsDailyParameterScopeModel.Create("IFM",101,701);
        var assignment=Assignment(scope,value.Reference);
        api.AssignedEsDailyBundleAsync(scope,default).Returns(new ServiceOk<AssignedEsDailyPublicationBundle>(new(assignment,value,[])));
        var actual=await Coordinator(api).ReadAssignedBundleAsync(scope,default);
        Assert.Same(value,actual.Root);
        await api.Received(1).AssignedEsDailyBundleAsync(scope,default);
        Assert.DoesNotContain(api.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(IParameterSetsApi.StateAsync));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("hash")]
    [InlineData("component")]
    [InlineData("owner")]
    public async Task Failed_or_mismatched_owner_response_does_not_fall_back_to_history(string failure)
    {
        var api = Substitute.For<IParameterSetsApi>(); var value = Value(ParameterVersionStatus.Published);
        var returned = failure switch
        {
            "missing" => null,
            "hash" => value with { Reference = value.Reference with { PayloadSha256 = new('f', 64) } },
            "component" => value with { Reference = value.Reference with { ComponentCode = "foreign" } },
            _ => value
        };
        var scope=EsDailyParameterScopeModel.Create("IFM",101,701);
        api.AssignedEsDailyBundleAsync(scope,default).Returns(new ServiceOk<AssignedEsDailyPublicationBundle>(new(Assignment(scope,value.Reference),returned,[],
            failure=="owner"?AssignedEsDailyBundleFailure.ParameterOwnerUnavailable:AssignedEsDailyBundleFailure.None)));
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>Coordinator(api).ReadAssignedBundleAsync(scope,default));
        Assert.Equal(failure=="owner"?"ES_DAILY.PARAMETER_OWNER_UNAVAILABLE":"ES_DAILY.EXACT_PUBLICATION_MISSING",error.Message);
        Assert.DoesNotContain(api.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(IParameterSetsApi.StateAsync));
    }

    static EsDailySessionCoordinator Coordinator(IParameterSetsApi api)
    {
        var source = Substitute.For<IEventSourceActorDbContext>();
        return new(api, Substitute.For<IActorService>(), new(source), Substitute.For<IMarketSessionCalendar>(),
            TimeProvider.System, Substitute.For<IActorSupervisor>(), new(source, Substitute.For<IDbContextFactory>()));
    }
    static ParameterAssignmentRevision Assignment(ParameterAssignmentScope scope,ParameterVersionRef reference)
        =>new(EsDailyParameterScopeModel.AssignmentId(scope),scope,1,reference,true,default,DateTime.UnixEpoch,"test");
    static ParameterSetVersion Value(ParameterVersionStatus status)
    {
        var parameters = new FuturesItiSignalParameterModel().CreateTypedDraft(Guid.NewGuid());
        return new(new(parameters.SetId, parameters.Version, parameters.ComponentCode, ParameterValueCodec.Hash(parameters)),
            "Exact", "", parameters.SchemaVersion, status, "", DateTime.UnixEpoch, "test") { Parameters = parameters };
    }
}
