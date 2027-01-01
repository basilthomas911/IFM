using System.Security.Cryptography;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayParameterImportTests
{
    static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-11-04T14:30:00Z");
    static ReplayParameterImportStep[] Steps()
    {
        var values = ParameterSetValue.From(RegimeDiscoveryParameterSet.CreateDefault(Guid.NewGuid(), Guid.NewGuid(), TimeFrameType.Daily));
        ParameterSetVersion Version(int number)
        {
            var copy = values.WithIdentity(values.SetId, number);
            return new(new(copy.SetId, number, copy.ComponentCode, ParameterValueCodec.Hash(copy)), "Authored regime", "normal typed values",
                copy.SchemaVersion, ParameterVersionStatus.Published, "", Start.UtcDateTime, "original producer") { Parameters = copy };
        }
        var one = Version(1); var two = Version(2);
        return [new("create-v1", ReplayParameterImportOperation.CreateDraft, 0, one, Start),
            new("publish-v1", ReplayParameterImportOperation.Publish, 1, one, Start),
            new("save-v2", ReplayParameterImportOperation.SaveDraft, 2, two, Start),
            new("publish-v2", ReplayParameterImportOperation.Publish, 3, two, Start)];
    }
    static ReplayParameterImportArchive Archive(ReplayParameterImportStep[] steps)
    {
        var bytes = ReplayParameterImportArchive.Write(new(1, steps));
        return new(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    // The test boundary stands in for transport only. The actual development parameter mutation model decides versions and validation.
    sealed class Owner
    {
        public IParameterSetsApi Api { get; } = Substitute.For<IParameterSetsApi>();
        public readonly Dictionary<int, ParameterSetVersion> Versions = new();
        public readonly List<ParameterOperationReceipt> Operations = [];
        public bool InterruptFinalPublish;
        public bool CorruptReadback;
        public ParameterAssignmentRevision? Assignment;
        long revision;
        public Owner()
        {
            Api.CreateAsync(Arg.Any<CreateParameterSetCommand>(), Arg.Any<CancellationToken>()).Returns(call => Handle(call.Arg<CreateParameterSetCommand>()));
            Api.SaveAsync(Arg.Any<SaveParameterDraftCommand>(), Arg.Any<CancellationToken>()).Returns(call => Handle(call.Arg<SaveParameterDraftCommand>()));
            Api.PublishAsync(Arg.Any<PublishParameterVersionCommand>(), Arg.Any<CancellationToken>()).Returns(call => Handle(call.Arg<PublishParameterVersionCommand>()));
            Api.VersionAsync(Arg.Any<ParameterVersionRef>(), Arg.Any<CancellationToken>()).Returns(call => {
                var version = Versions.GetValueOrDefault(call.Arg<ParameterVersionRef>().Version);
                return new ServiceOk<ParameterSetVersion?>(CorruptReadback && version is not null ? version with { Name = "wrong" } : version); });
            Api.StateAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
                new ServiceOk<ParameterSetSnapshot>(new(call.Arg<Guid>(), revision, Versions.Values.ToArray(), Operations.ToArray())));
            Api.AssignAsync(Arg.Any<AssignParameterVersionCommand>(), Arg.Any<CancellationToken>()).Returns(call => {
                var command = call.Arg<AssignParameterVersionCommand>();
                Assignment = ParameterAssignmentModel.Assign(command.Scope, Versions[command.Reference.Version], Assignment,
                    command.ExpectedRevision, Start.UtcDateTime, "controlled owner");
                return new ServiceOk<GuidResult>(new(command.CommandId)); });
            Api.AssignmentAsync(Arg.Any<ParameterAssignmentScope>(), Arg.Any<CancellationToken>()).Returns(call =>
                new ServiceOk<ParameterAssignmentSnapshot>(new(new(Assignment!.AssignmentId), call.Arg<ParameterAssignmentScope>(),
                    Assignment.Revision, Assignment)));
        }
        ServiceResult<GuidResult> Handle(IParameterSetMutation command)
        {
            if (InterruptFinalPublish && command is PublishParameterVersionCommand { Version: 2 })
            { InterruptFinalPublish = false; return new ServiceFailed<GuidResult>(1, "controlled pre-commit interruption"); }
            var hash = ParameterMutationModel.RequestHash(command);
            if (Operations.SingleOrDefault(value => value.OperationId == command.CommandId) is {} receipt)
            {
                Assert.Equal(hash, receipt.RequestSha256);
                return new ServiceOk<GuidResult>(new(command.CommandId));
            }
            var result = ParameterMutationModel.Decide(command, revision, Versions, Start.UtcDateTime);
            Versions[result.Reference.Version] = result; revision++;
            Operations.Add(new(command.CommandId, hash, revision, result.Reference));
            return new ServiceOk<GuidResult>(new(command.CommandId));
        }
    }

    [Fact]
    public async Task Authored_assignment_uses_normal_policy_and_remains_pending_for_normal_startup()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var owner = new Owner(); var steps = Steps();
        using var frame = clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, Guid.NewGuid());
        var scope = WorkflowParameterScopeModel.Create(IntrinsicTimeStrategyWorkflowDefinition.Id, TimeFrameType.Daily);
        var assignment = new ReplayParameterImportStep("assign-final", ReplayParameterImportOperation.Assign, 0, steps[^1].Version, Start, scope);
        var result = await new ReplayParameterImport(owner.Api, clock).ImportAsync(Archive([.. steps, assignment]), default);
        Assert.Equal(5, result.Length); Assert.Equal(4, owner.Operations.Count);
        Assert.Equal(steps[^1].Version.Reference, owner.Assignment!.Reference);
        Assert.Equal(ParameterApplicationPolicy.NextStartup, owner.Assignment.ApplicationPolicy);
        Assert.DoesNotContain(owner.Api.ReceivedCalls(), call => call.GetMethodInfo().Name is "ApplyStartupAsync" or "ReleaseStartupAsync");
    }

    [Fact]
    public async Task Complete_version_chain_uses_normal_mutation_and_verifies_committed_receipts()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var owner = new Owner();
        using var frame = clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, Guid.NewGuid());
        var steps = Steps(); var receipts = await new ReplayParameterImport(owner.Api, clock).ImportAsync(Archive(steps), default);
        Assert.Equal(4, receipts.Length); Assert.Equal(4, owner.Operations.Count);
        Assert.All(owner.Versions.Values, version => Assert.Equal(ParameterVersionStatus.Published, version.Status));
        Assert.Equal(steps[^1].Version.Reference, owner.Versions[2].Reference);
    }

    [Fact]
    public async Task Interrupted_import_resumes_original_operations_without_allocating_new_versions()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var owner = new Owner { InterruptFinalPublish = true };
        using var frame = clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, Guid.NewGuid());
        var importer = new ReplayParameterImport(owner.Api, clock); var archive = Archive(Steps());
        await Assert.ThrowsAsync<InvalidOperationException>(() => importer.ImportAsync(archive, default));
        Assert.Equal(3, owner.Operations.Count);
        var originalIds = owner.Operations.Select(value => value.OperationId).ToArray();
        var result = await importer.ImportAsync(archive, default);
        Assert.Equal(4, owner.Operations.Count); Assert.Equal(2, owner.Versions.Count);
        Assert.Equal(originalIds, result.Take(3).Select(value => value.CommandId));
    }

    [Theory]
    [InlineData("future")][InlineData("missing-version")][InlineData("revision")]
    public async Task Invalid_whole_plan_is_rejected_before_any_owner_command(string fault)
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var owner = new Owner(); var steps = Steps();
        using var frame = clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, Guid.NewGuid());
        if (fault == "future") steps[^1] = steps[^1] with { AvailableAtUtc = Start.AddSeconds(1) };
        if (fault == "missing-version") steps = steps[2..];
        if (fault == "revision") steps[^1] = steps[^1] with { ExpectedRevision = 99 };
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReplayParameterImport(owner.Api, clock).ImportAsync(Archive(steps), default));
        Assert.Empty(owner.Api.ReceivedCalls());
    }

    [Fact]
    public async Task Transport_success_does_not_hide_mismatched_committed_publication()
    {
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1)); var owner = new Owner { CorruptReadback = true };
        using var frame = clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReplayParameterImport(owner.Api, clock).ImportAsync(Archive(Steps()), default));
        Assert.Single(owner.Operations);
    }
}
