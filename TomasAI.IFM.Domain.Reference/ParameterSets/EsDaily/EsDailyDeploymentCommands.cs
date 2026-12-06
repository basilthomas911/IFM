using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

/// <summary>Pure saga checkpoints. External publication and activation occur only after these commits.</summary>
public static class EsDailyDeploymentCommands
{
    public static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(MessagePackSerializer.Serialize(value)));
    public static Guid Operation(EsDailyDeploymentId id, string step) => new(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"es-daily-deployment/{id.Format()}/{step}")).AsSpan(0, 16));

    extension(ResumeEsDailyDeploymentCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyDeploymentState state)
        {
            var hash = Hash(("resume", command.EntityId, command.ExpectedRevision));
            var current = state.Definition ?? throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_NOT_FOUND");
            if (Duplicate(current, command.CommandId, hash)) return Ok(command);
            if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.Subject.EntityId != current.Id.Format()
                || command.ExpectedRevision != current.Revision)
                throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_RESUME_CONFLICT");
            if (current.Receipt.Phase == EsDailyDeploymentPhase.Activated) return Ok(command);
            // Preserve all immutable receipts and original mutation identities. A new
            // committed checkpoint schedules another bounded attempt after repair.
            return Commit(state, command, current, hash);
        }
    }

    extension(BeginEsDailyDeploymentCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyDeploymentState state)
        {
            var hash = Hash(command.Request);
            if (Duplicate(state.Definition, command.CommandId, hash)) return Ok(command);
            var r = command.Request;
            if (state.Definition is not null || command.CommandId == Guid.Empty || command.EntityId.Value == Guid.Empty
                || command.Subject.EntityId != command.EntityId.Format() || r is null || r.Portfolio is not { Enabled: true } p
                || p.ParameterSetId != r.SessionId.ScopeId || p.Version <= 0 || p.Environment != Trade.Shared.BrokerEnvironment.Emulator
                || p.Scope is not { Root: "ES", Horizon: TimeFrameType.Daily, Family: "Future", Currency: "USD", TickSize: .25m, Multiplier: 50m }
                || p.MaximumContracts != 1 || p.PortfolioId <= 0 || p.FundId <= 0 || string.IsNullOrWhiteSpace(p.AccountAlias)
                || r.Strategies.Length != 3 || r.Strategies.Select(value => value.Kind).Distinct().Count() != 3
                || r.Strategies.Any(value => value.Workflow is null || value.Version <= 0 || value.ParameterSetId == Guid.Empty)
                || r.Filter is null || r.Filter.ParameterSetId == Guid.Empty || r.Filter.Version <= 0
                || r.GuardSetId == Guid.Empty || r.GuardVersion <= 0 || r.ExpectedAssignmentRevision < 0
                || r.GuardCalculation is null || r.GuardCalculation.EntityId != r.SessionId.HistoryId
                || r.GuardCalculation.CommandId == Guid.Empty
                || r.GuardCalculation.Subject.EntityId != r.SessionId.HistoryId.Format()
                || r.GuardCalculation.ForecastMonth != new DateOnly(r.SessionId.Date.Year, r.SessionId.Date.Month, 1)
                || r.Activation is null || r.Activation.CaptureOnly || r.Activation.SourceEpoch == Guid.Empty)
                throw new ArgumentException("ES_DAILY.DEPLOYMENT_REQUEST_INVALID");
            return Commit(state, command, new(command.EntityId, 0, EsDailyDeploymentState.Copy(r), new() { Phase = EsDailyDeploymentPhase.Requested }, []), hash);
        }
    }

    extension(AdvanceEsDailyDeploymentCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyDeploymentState state)
        {
            var current = state.Definition ?? throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_NOT_FOUND");
            var hash = Hash((command.ExpectedRevision, command.Receipt));
            if (Duplicate(current, command.CommandId, hash)) return Ok(command);
            var next = command.Receipt;
            if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.ExpectedRevision != current.Revision
                || command.Subject.EntityId != current.Id.Format() || next is null || next.Phase != current.Receipt.Phase + 1
                || current.Receipt.Phase == EsDailyDeploymentPhase.Activated || next.Guard is null
                || current.Receipt.Guard is { } oldGuard && Hash(oldGuard) != Hash(next.Guard)
                || current.Receipt.Children.Length != 0 && !current.Receipt.Children.SequenceEqual(next.Children)
                || current.Receipt.Portfolio is { } oldRoot && oldRoot != next.Portfolio
                || current.Receipt.AssignmentId != Guid.Empty && (current.Receipt.AssignmentId != next.AssignmentId || current.Receipt.AssignmentRevision != next.AssignmentRevision)
                || current.Receipt.Activation is { } oldActivation && Hash(oldActivation) != Hash(next.Activation)
                || next.Phase >= EsDailyDeploymentPhase.ChildrenPublished && next.Children.Length != 5
                || next.Phase >= EsDailyDeploymentPhase.PortfolioPublished && next.Portfolio is null
                || next.Phase >= EsDailyDeploymentPhase.Assigned && (next.AssignmentId == Guid.Empty || next.AssignmentRevision <= 0 || next.Activation is null)
                || next.Phase == EsDailyDeploymentPhase.Activated && next.SessionRevision <= 0)
                throw new ArgumentException("ES_DAILY.DEPLOYMENT_RECEIPT_CONFLICT");
            return Commit(state, command, current with { Receipt = EsDailyDeploymentState.Copy(next) }, hash);
        }
    }
    static ServiceResult<GuidResult> Commit(EsDailyDeploymentState state, ICommand<EsDailyDeploymentId> command, EsDailyDeploymentDefinition next, string hash)
    {
        next = next with { Revision = next.Revision + 1, Operations = next.Operations.Append(new(command.CommandId, hash)).ToArray() };
        if (!state.Update(new EsDailyDeploymentStateSnapshottedEvent
        {
            Id = Operation(next.Id, $"checkpoint/{command.CommandId:N}"), CommandId = command.CommandId, EntityId = next.Id, Definition = next,
            Subject = new(ActorType.Event, EsDailyDeploymentStateSnapshottedEvent.Actor, EsDailyDeploymentStateSnapshottedEvent.Verb, next.Id.Format())
        }, command)) throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_APPLY_FAILED");
        return Ok(command);
    }
    static bool Duplicate(EsDailyDeploymentDefinition? state, Guid commandId, string hash)
    {
        var previous = state?.Operations.SingleOrDefault(value => value.CommandId == commandId);
        if (previous is null) return false;
        if (previous.Hash != hash) throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_CONFLICTING_DUPLICATE");
        return true;
    }
    static ServiceResult<GuidResult> Ok(ICommand command) => new ServiceOk<GuidResult>(new(command.CommandId));
}
