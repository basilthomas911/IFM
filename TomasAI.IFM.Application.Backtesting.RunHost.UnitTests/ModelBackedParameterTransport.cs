using NSubstitute;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Startup.Command.Model;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Controlled transport/persistence boundary. All decisions, hashes, assignments and startup plans use ordinary domain models.</summary>
internal sealed class ModelBackedParameterTransport(DateTime now)
{
    public IParameterSetsApi Api {get;}=Substitute.For<IParameterSetsApi>();
    readonly Dictionary<Guid,Dictionary<int,ParameterSetVersion>> sets=[];
    readonly Dictionary<Guid,long> revisions=[];
    readonly Dictionary<Guid,List<ParameterOperationReceipt>> operations=[];
    readonly Dictionary<Guid,ParameterAssignmentRevision> assignments=[];
    readonly Dictionary<Guid,ParameterStartupRun> runs=[];
    public bool CorruptFingerprint;
    public void Bind()
    {
        Api.StateAsync(Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(call=>
        {
            var id=call.Arg<Guid>();return new ServiceOk<ParameterSetSnapshot>(new(id,revisions.GetValueOrDefault(id),sets.GetValueOrDefault(id)?.Values.ToArray()??[],operations.GetValueOrDefault(id)?.ToArray()??[]));
        });
        Api.CreateAsync(Arg.Any<CreateParameterSetCommand>(),Arg.Any<CancellationToken>()).Returns(call=>Mutate(call.Arg<CreateParameterSetCommand>()));
        Api.SaveAsync(Arg.Any<SaveParameterDraftCommand>(),Arg.Any<CancellationToken>()).Returns(call=>Mutate(call.Arg<SaveParameterDraftCommand>()));
        Api.PublishAsync(Arg.Any<PublishParameterVersionCommand>(),Arg.Any<CancellationToken>()).Returns(call=>Mutate(call.Arg<PublishParameterVersionCommand>()));
        Api.VersionAsync(Arg.Any<ParameterVersionRef>(),Arg.Any<CancellationToken>()).Returns(call=>
        {var key=call.Arg<ParameterVersionRef>();return new ServiceOk<ParameterSetVersion?>(sets.GetValueOrDefault(key.SetId)?.GetValueOrDefault(key.Version));});
        Api.AssignAsync(Arg.Any<AssignParameterVersionCommand>(),Arg.Any<CancellationToken>()).Returns(call=>
        {
            var command=call.Arg<AssignParameterVersionCommand>();var id=ParameterAssignmentPolicyModel.AssignmentId(command.Scope);
            assignments[id]=ParameterAssignmentModel.Assign(command.Scope,sets[command.Reference.SetId][command.Reference.Version],assignments.GetValueOrDefault(id),command.ExpectedRevision,now,"component transport");
            return new ServiceOk<GuidResult>(new(command.CommandId));
        });
        Api.AssignmentAsync(Arg.Any<ParameterAssignmentScope>(),Arg.Any<CancellationToken>()).Returns(call=>
        {var scope=call.Arg<ParameterAssignmentScope>();var id=ParameterAssignmentPolicyModel.AssignmentId(scope);var assignment=assignments.GetValueOrDefault(id);return new ServiceOk<ParameterAssignmentSnapshot>(new(new(id),scope,assignment?.Revision??0,assignment));});
        Api.ApplyStartupAsync(Arg.Any<ApplySignalStartupPlanCommand>(),Arg.Any<CancellationToken>()).Returns(call=>
        {
            var command=call.Arg<ApplySignalStartupPlanCommand>();var versions=sets.Values.SelectMany(x=>x.Values).Where(x=>x.Status==ParameterVersionStatus.Published).ToArray();
            var snapshot=new ParameterStartupSnapshotModel(command.RunId,assignments.Values,versions.ToDictionary(x=>x.Reference));
            var plan=SignalStartupPlanModel.Create(snapshot,SignalStartupPlanModel.ExistingIntradayConsumers());
            if(CorruptFingerprint)plan=plan with{AssignmentFingerprint=new string('0',64)};
            runs[command.RunId]=new(command.RunId,snapshot.Scopes.ToArray(),versions,plan,now,"component transport");
            return new ServiceOk<GuidResult>(new(command.CommandId));
        });
        Api.StartupRunAsync(Arg.Any<Guid>(),Arg.Any<CancellationToken>()).Returns(call=>new ServiceOk<ParameterStartupRun>(runs[call.Arg<Guid>()]));
    }
    ServiceResult<GuidResult> Mutate(IParameterSetMutation command)
    {
        var id=command.EntityId.SetId;if(!sets.TryGetValue(id,out var versions)){versions=[];sets[id]=versions;operations[id]=[];}
        var hash=ParameterMutationModel.RequestHash(command);
        if(operations[id].FirstOrDefault(x=>x.OperationId==command.CommandId) is {} previous)
        {if(previous.RequestSha256!=hash)throw new InvalidDataException("Duplicate operation differs");return new ServiceOk<GuidResult>(new(command.CommandId));}
        var revision=revisions.GetValueOrDefault(id);var next=ParameterMutationModel.Decide(command,revision,versions,now);
        versions[next.Reference.Version]=next;revisions[id]=revision+1;operations[id].Add(new(command.CommandId,hash,revision+1,next.Reference));
        return new ServiceOk<GuidResult>(new(command.CommandId));
    }
}
