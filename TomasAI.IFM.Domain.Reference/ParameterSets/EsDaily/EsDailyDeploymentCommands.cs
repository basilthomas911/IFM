using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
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
            // Preserve the historical command hash for existing/default resume messages.
            var hash = command.PrepareMarketPermissions
                ? Hash(("prepare-market-permissions-v1", command.EntityId, command.ExpectedRevision))
                : Hash(("resume", command.EntityId, command.ExpectedRevision));
            var current = state.Definition ?? throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_NOT_FOUND");
            if (Duplicate(current, command.CommandId, hash)) return Ok(command);
            if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.Subject.EntityId != current.Id.Format()
                || command.ExpectedRevision != current.Revision)
                throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_RESUME_CONFLICT");
            if (command.PrepareMarketPermissions)
            {
                if (current.Receipt.Phase < EsDailyDeploymentPhase.PortfolioPublished || current.Receipt.Portfolio is null)
                    throw new InvalidOperationException("ES_DAILY.MARKET_PERMISSION_PREPARATION_REQUIRES_PUBLISHED_ROOT");
                if (current.Receipt.MarketPermissionVersion == 1 && !current.Receipt.MarketPermissionPreparationRequested) return Ok(command);
                return Commit(state, command, current with { Receipt = current.Receipt with { MarketPermissionPreparationRequested = true } }, hash);
            }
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
            var hash = RequestHash(command.Request);
            if (Duplicate(state.Definition, command.CommandId, hash)) return Ok(command);
            var r = command.Request;
            if (state.Definition is not null || command.CommandId == Guid.Empty || command.EntityId.Value == Guid.Empty
                || command.Subject.EntityId != command.EntityId.Format() || r is null || r.Portfolio is not { Enabled: true } p
                || p.ParameterSetId != r.SessionId.ScopeId || p.Version <= 0 || p.Environment != Trade.Shared.BrokerEnvironment.Emulator
                || p.Scope is not { Root: "ES", Horizon: TimeFrameType.Daily, Family: "Future", Currency: "USD", TickSize: .25m, Multiplier: 50m }
                || !EsDailyExecutionProfileModel.SupportedContractCap(p) || p.PortfolioId <= 0 || p.FundId <= 0 || string.IsNullOrWhiteSpace(p.AccountAlias)
                || !EsDailyPolicyIds.SupportedKinds(r.Strategies.Select(value => value.Kind))
                || r.Strategies.Any(value => value.Workflow is null || value.Version <= 0 || value.ParameterSetId == Guid.Empty)
                || r.Filter is null || r.Filter.ParameterSetId == Guid.Empty || r.Filter.Version <= 0
                || r.GuardSetId == Guid.Empty || r.GuardVersion <= 0 || r.ExpectedAssignmentRevision < 0
                || r.PreparedConfiguration is null && (r.GuardCalculation is null || r.GuardCalculation.EntityId != r.SessionId.HistoryId
                || r.GuardCalculation.CommandId == Guid.Empty
                || r.GuardCalculation.Subject.EntityId != r.SessionId.HistoryId.Format()
                || r.GuardCalculation.ForecastMonth != new DateOnly(r.SessionId.Date.Year, r.SessionId.Date.Month, 1))
                || r.Activation is null || (r.PreparedConfiguration is null && r.Activation.CaptureOnly) || r.Activation.SourceEpoch == Guid.Empty)
                throw new ArgumentException("ES_DAILY.DEPLOYMENT_REQUEST_INVALID");
            ValidatePrepared(r);
            return Commit(state, command, new(command.EntityId, 0, EsDailyDeploymentState.Copy(r), new() { Phase = EsDailyDeploymentPhase.Requested }, []), hash);
        }
    }

    extension(AdvanceEsDailyDeploymentCommand command)
    {
        public ServiceResult<GuidResult> Execute(EsDailyDeploymentState state)
        {
            var current = state.Definition ?? throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_NOT_FOUND");
            var hash = AdvanceHash(command.ExpectedRevision, command.Receipt);
            if (Duplicate(current, command.CommandId, hash)) return Ok(command);
            var next = command.Receipt;
            if (current.Receipt.MarketPermissionPreparationRequested)
            {
                var expected = current.Receipt with { MarketPermissionPreparationRequested = false, MarketPermissionVersion = 1 };
                if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.ExpectedRevision != current.Revision
                    || command.Subject.EntityId != current.Id.Format() || next is null || Hash(next) != Hash(expected))
                    throw new ArgumentException("ES_DAILY.MARKET_PERMISSION_PREPARATION_RECEIPT_CONFLICT");
                return Commit(state, command, current with { Receipt = EsDailyDeploymentState.Copy(next) }, hash, preparationOnly: true);
            }
            if (command.CommandId == Guid.Empty || command.EntityId != current.Id || command.ExpectedRevision != current.Revision
                || command.Subject.EntityId != current.Id.Format() || next is null || next.Phase != (current.Request.PreparedConfiguration is not null && current.Receipt.Phase == EsDailyDeploymentPhase.Requested ? EsDailyDeploymentPhase.ChildrenPublished : current.Receipt.Phase + 1)
                || current.Receipt.Phase == EsDailyDeploymentPhase.Activated || (current.Request.PreparedConfiguration is null ? next.Guard is null : next.Guard is not null || next.Phase > EsDailyDeploymentPhase.Assigned || next.Activation is not null)
                || next.MarketPermissionPreparationRequested
                || next.MarketPermissionVersion < current.Receipt.MarketPermissionVersion
                || next.MarketPermissionVersion is < 0 or > 1
                || current.Receipt.Guard is { } oldGuard && Hash(oldGuard) != Hash(next.Guard)
                || current.Receipt.Children.Length != 0 && !current.Receipt.Children.SequenceEqual(next.Children)
                || current.Receipt.Portfolio is { } oldRoot && oldRoot != next.Portfolio
                || current.Receipt.AssignmentId != Guid.Empty && (current.Receipt.AssignmentId != next.AssignmentId || current.Receipt.AssignmentRevision != next.AssignmentRevision)
                || current.Receipt.Activation is { } oldActivation && Hash(oldActivation) != Hash(next.Activation)
                || next.Phase >= EsDailyDeploymentPhase.ChildrenPublished && next.Children.Length != current.Request.Strategies.Length + 2
                || next.Phase >= EsDailyDeploymentPhase.PortfolioPublished && next.Portfolio is null
                || next.Phase >= EsDailyDeploymentPhase.Assigned && (next.AssignmentId == Guid.Empty || next.AssignmentRevision <= 0 || (current.Request.PreparedConfiguration is null && next.Activation is null))
                || next.Phase == EsDailyDeploymentPhase.Activated && next.SessionRevision <= 0)
                throw new ArgumentException("ES_DAILY.DEPLOYMENT_RECEIPT_CONFLICT");
            return Commit(state, command, current with { Receipt = EsDailyDeploymentState.Copy(next) }, hash);
        }
    }
    // Old operation hashes include the original eight-slot receipt. Appended optional
    // fields must not invalidate an already committed command retry after deployment.
    public static string AdvanceHash(long revision, EsDailyDeploymentReceipt receipt)
        => receipt is { MarketPermissionPreparationRequested: false, MarketPermissionVersion: 0 }
            ? Hash((revision, new LegacyReceipt(receipt.Phase, receipt.Guard, receipt.Children, receipt.Portfolio,
                receipt.AssignmentId, receipt.AssignmentRevision, receipt.SessionRevision, receipt.Activation)))
            : Hash((revision, receipt));

    [MessagePackObject]
    public sealed record LegacyReceipt([property: Key(0)] EsDailyDeploymentPhase Phase,
        [property: Key(1)] EsDailyGuardSnapshot? Guard, [property: Key(2)] ParameterVersionRef[] Children,
        [property: Key(3)] ParameterVersionRef? Portfolio, [property: Key(4)] Guid AssignmentId,
        [property: Key(5)] long AssignmentRevision, [property: Key(6)] long SessionRevision,
        [property: Key(7)] EsDailySessionActivation? Activation);


    public static void ValidatePrepared(EsDailyDeploymentRequest r)
    {
        if(r.PreparedConfiguration is not {} p)return;
        bool Sha(string? x)=>x is {Length:64}&&x.All(char.IsAsciiHexDigitLower);
        if(p.RunId==Guid.Empty||p.RunId!=r.SessionId.ScopeId||p.ControlGeneration<1||p.ClockGeneration==Guid.Empty||!Sha(p.ResourceScopeSha256)||!Sha(p.CaseSha256)||!Sha(p.PreparedDataSha256)||p.Guard is null||p.Guard.CalculationEventId!=Guid.Empty||p.Guard.ParameterSetId!=r.GuardSetId||p.Guard.Version!=r.GuardVersion||p.Guard.ForecastMonth!=new DateOnly(r.SessionId.Date.Year,r.SessionId.Date.Month,1)||!r.Activation.CaptureOnly)
            throw new ArgumentException("ES_DAILY.PREPARED_DEPLOYMENT.INPUT_INVALID");
    }
    // Preserve the original ten-slot request hash on legacy retries.
    public static string RequestHash(EsDailyDeploymentRequest r)=>r.PreparedConfiguration is null
        ?Hash(new LegacyRequest(r.SessionId,r.Portfolio,r.Strategies,r.Filter,r.GuardSetId,r.GuardVersion,r.GuardCalculation,r.Activation,r.ExpectedAssignmentRevision,r.PublishExecutionCatalog)):Hash(r);
    [MessagePackObject]
    public sealed record LegacyRequest([property:Key(0)] EsDailySessionEntityId SessionId,[property:Key(1)] EsDailyPortfolioParameterSet Portfolio,[property:Key(2)] EsDailyStrategyParameterSet[] Strategies,[property:Key(3)] EsDailyFailureFilterParameterSet Filter,[property:Key(4)] Guid GuardSetId,[property:Key(5)] int GuardVersion,[property:Key(6)] CalculateEsDailyGuardCommand GuardCalculation,[property:Key(7)] EsDailySessionActivation Activation,[property:Key(8)] long ExpectedAssignmentRevision,[property:Key(9)] bool PublishExecutionCatalog);

    static ServiceResult<GuidResult> Commit(EsDailyDeploymentState state, ICommand<EsDailyDeploymentId> command, EsDailyDeploymentDefinition next, string hash, bool preparationOnly = false)
    {
        next = next with { Revision = next.Revision + 1, Operations = next.Operations.Append(new(command.CommandId, hash)).ToArray() };
        if (!state.Update(new EsDailyDeploymentStateSnapshottedEvent
        {
            Id = Operation(next.Id, $"checkpoint/{command.CommandId:N}"), CommandId = command.CommandId, EntityId = next.Id, Definition = next,
            MarketPermissionPreparationOnly = preparationOnly,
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
