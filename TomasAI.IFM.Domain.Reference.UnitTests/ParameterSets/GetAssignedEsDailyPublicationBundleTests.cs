using MessagePack;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;
public sealed class GetAssignedEsDailyPublicationBundleTests
{
    [Fact]
    public async Task Actual_actor_wire_preserves_original_order_and_current_metadata_with_two_bounded_reads()
    {
        var f=new Fixture();var query=MessagePackSerializer.Deserialize<GetAssignedEsDailyPublicationBundleQuery>(MessagePackSerializer.Serialize(f.Query));
        await ParameterStartupQueryTests.ReceiveAsync(f.Context,query);
        await f.Context.Received(1).ReplyAsync(query.Subject.ThreadId,query.Subject.Verb,Arg.Is<ServiceResult<AssignedEsDailyPublicationBundle>>(reply=>reply.Success&&reply.Value!.Root==f.Root&&reply.Value.Children.SequenceEqual(f.Children)));
        await f.Store.Received(1).GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(f.Scope)),f.Scope,default);
        await f.Store.Received(1).GetExactParameterVersionsAsync(Arg.Is<ParameterVersionRef[]>(refs=>refs.SequenceEqual(f.Children.Select(child=>child.Reference))),default);
        Assert.DoesNotContain(f.Store.ReceivedCalls(),call=>call.GetMethodInfo().Name is nameof(IConfigurationDbReadContext.GetParameterSetSnapshotAsync) or nameof(IConfigurationDbReadContext.GetParameterAssignmentSnapshotAsync));
    }
    [Theory]
    [InlineData("absent")] [InlineData("disabled")] [InlineData("missingroot")] [InlineData("rootunavailable")] [InlineData("wrongreference")] [InlineData("ownership")]
    public async Task Early_root_phase_rejection_cannot_be_masked_by_later_child_corruption(string mode)
    {
        var f=new Fixture();var head=mode switch
        {
            "absent"=>new AssignedParameterRootRead(null,null),
            "disabled"=>new(f.Assignment with{Enabled=false},null),
            "missingroot"=>new(f.Assignment,null),
            "rootunavailable"=>new(f.Assignment,null,true),
            "wrongreference"=>new(f.Assignment,f.Root with{Reference=f.Root.Reference with{PayloadSha256=new('f',64)}}),
            _=>new(f.Assignment with{Scope=f.Scope with{ConsumerId="foreign"}},f.Root)
        };
        f.Store.GetAssignedParameterRootAsync(Arg.Any<ParameterAssignmentEntityId>(),f.Scope,default).Returns(head);
        f.Store.GetExactParameterVersionsAsync(Arg.Any<ParameterVersionRef[]>(),default).Returns(Task.FromException<ParameterSetVersion?[]>(new InvalidDataException("latercorrupt")));
        var result=await f.Query.ExecuteAsync(f.Context,f.Context.Logger,default);
        Assert.Equal(mode switch{"absent" or "disabled"=>AssignedEsDailyBundleFailure.None,"rootunavailable"=>AssignedEsDailyBundleFailure.ParameterOwnerUnavailable,"ownership"=>AssignedEsDailyBundleFailure.AssignedOwnershipMismatch,_=>AssignedEsDailyBundleFailure.ExactPublicationMissing},result.Failure);
        Assert.DoesNotContain(f.Store.ReceivedCalls(),call=>call.GetMethodInfo().Name==nameof(IConfigurationDbReadContext.GetExactParameterVersionsAsync));
    }
    [Theory]
    [InlineData(ParameterVersionStatus.Draft)] [InlineData(ParameterVersionStatus.Published)] [InlineData(ParameterVersionStatus.Retired)]
    public async Task Fresh_child_lifecycle_is_returned_unchanged_for_existing_business_validator(ParameterVersionStatus status)
    {
        var f=new Fixture();var changed=f.Children.Select((child,index)=>index==4?child with{Status=status,CatalogRevision=9}:child).Cast<ParameterSetVersion?>().ToArray();
        f.Store.GetExactParameterVersionsAsync(Arg.Any<ParameterVersionRef[]>(),default).Returns(changed);
        var result=await f.Query.ExecuteAsync(f.Context,f.Context.Logger,default);
        Assert.Equal(AssignedEsDailyBundleFailure.None,result.Failure);Assert.Equal(status,result.Children[4].Status);Assert.Equal(9,result.Children[4].CatalogRevision);
        await f.Query.ExecuteAsync(f.Context,f.Context.Logger,default);await f.Store.Received(2).GetAssignedParameterRootAsync(Arg.Any<ParameterAssignmentEntityId>(),f.Scope,default);
    }
    [Fact]
    public async Task Requested_child_missing_and_storage_failure_remain_distinct_and_no_latest_fallback_exists()
    {
        var f=new Fixture();var missing=f.Children.Cast<ParameterSetVersion?>().ToArray();missing[2]=null;
        f.Store.GetExactParameterVersionsAsync(Arg.Any<ParameterVersionRef[]>(),default).Returns(missing);
        Assert.Equal(AssignedEsDailyBundleFailure.ExactPublicationMissing,(await f.Query.ExecuteAsync(f.Context,f.Context.Logger,default)).Failure);
        f.Store.GetExactParameterVersionsAsync(Arg.Any<ParameterVersionRef[]>(),default).Returns(Task.FromException<ParameterSetVersion?[]>(new IOException("readfailed")));
        Assert.Equal(AssignedEsDailyBundleFailure.ParameterOwnerUnavailable,(await f.Query.ExecuteAsync(f.Context,f.Context.Logger,default)).Failure);
    }
    [Theory]
    [InlineData("oversize")] [InlineData("emptyid")] [InlineData("version")] [InlineData("null")]
    public async Task Invalid_persisted_child_requests_are_bounded_by_the_owning_query_before_storage(string mode)
    {
        var f=new Fixture();var original=((EsDailyPortfolioParameterValue)f.Root.Parameters!).Value;
        var strategies=mode switch
        {
            "oversize"=>original.Strategies.Append(original.Strategies[0]).ToArray(),
            "emptyid"=>original.Strategies.Select((reference,index)=>index==0?reference with{SetId=Guid.Empty}:reference).ToArray(),
            "version"=>original.Strategies.Select((reference,index)=>index==0?reference with{Version=0}:reference).ToArray(),
            _=>original.Strategies.Select((reference,index)=>index==0?null!:reference).ToArray()
        };
        var value=new EsDailyPortfolioParameterValue(original with{Strategies=strategies});
        var root=f.Root with{Reference=f.Root.Reference with{PayloadSha256=ParameterValueCodec.Hash(value)},Parameters=value};
        f.Store.GetAssignedParameterRootAsync(Arg.Any<ParameterAssignmentEntityId>(),f.Scope,default).Returns(new AssignedParameterRootRead(f.Assignment with{Reference=root.Reference},root));
        var result=await f.Query.ExecuteAsync(f.Context,f.Context.Logger,default);
        Assert.Equal(AssignedEsDailyBundleFailure.ParameterOwnerUnavailable,result.Failure);
        Assert.DoesNotContain(f.Store.ReceivedCalls(),call=>call.GetMethodInfo().Name==nameof(IConfigurationDbReadContext.GetExactParameterVersionsAsync));
    }
    [Fact]
    public async Task Cancellation_and_wrong_scope_are_not_successful_or_replaced_by_a_cached_bundle()
    {
        var f=new Fixture();using var cancel=new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Query.ExecuteAsync(f.Context,f.Context.Logger,cancel.Token).AsTask());
        await Assert.ThrowsAsync<ArgumentException>(()=>(f.Query with{Scope=f.Scope with{ScopeSha256=new('a',64)}}).ExecuteAsync(f.Context,f.Context.Logger,default).AsTask());
        Assert.Empty(f.Store.ReceivedCalls());
    }
    sealed class Fixture
    {
        internal readonly IParameterSetQueryContext Context=Substitute.For<IParameterSetQueryContext>();
        internal readonly IConfigurationDbContext Store=Substitute.For<IConfigurationDbContext>();
        internal readonly ParameterAssignmentScope Scope=EsDailyParameterScopeModel.Create("IFM",101,701);
        internal readonly ParameterSetVersion[] Children;
        internal readonly ParameterSetVersion Root;
        internal readonly ParameterAssignmentRevision Assignment;
        internal GetAssignedEsDailyPublicationBundleQuery Query=>new(){Scope=Scope,Subject=new(ActorType.Query,GetAssignedEsDailyPublicationBundleQuery.Actor,GetAssignedEsDailyPublicationBundleQuery.Verb,ActorEntityId.Default.Format())};
        internal Fixture()
        {
            Children=[..Enumerable.Range(0,3).Select(_=>Published(new EsDailyStrategyParameterValue(new(){ParameterSetId=Guid.NewGuid(),Version=1}))),
                Published(new EsDailyFailureFilterParameterValue(new(){ParameterSetId=Guid.NewGuid(),Version=1})),Published(new EsDailyMorningGuardParameterValue(new(){ParameterSetId=Guid.NewGuid(),Version=1}))];
            Root=Published(new EsDailyPortfolioParameterValue(new(){ParameterSetId=Guid.NewGuid(),Version=1,Enabled=true,AccountAlias="IFM",FundId=101,PortfolioId=701,Strategies=Children.Take(3).Select(child=>child.Reference).ToArray(),Filter=Children[3].Reference,Guard=Children[4].Reference}));
            Assignment=new(EsDailyParameterScopeModel.AssignmentId(Scope),Scope,1,Root.Reference,true,default,DateTime.UnixEpoch,"test");
            Context.ConfigurationDb.Returns(Store);Context.Logger.Returns(Substitute.For<ILogger<ParameterSetQueryActor>>());Context.AccessPolicy.Returns(Substitute.For<IParameterAccessPolicy>());
            Store.GetAssignedParameterRootAsync(Arg.Any<ParameterAssignmentEntityId>(),Scope,default).Returns(new AssignedParameterRootRead(Assignment,Root));
            Store.GetExactParameterVersionsAsync(Arg.Any<ParameterVersionRef[]>(),default).Returns(Children.Cast<ParameterSetVersion?>().ToArray());
        }
        static ParameterSetVersion Published(ParameterSetValue value)=>new(new(value.SetId,value.Version,value.ComponentCode,ParameterValueCodec.Hash(value)),"Current","Description",value.SchemaVersion,ParameterVersionStatus.Published,"",DateTime.UnixEpoch,"test",DateTime.UnixEpoch,CatalogRevision:1){Parameters=value};
    }
}
