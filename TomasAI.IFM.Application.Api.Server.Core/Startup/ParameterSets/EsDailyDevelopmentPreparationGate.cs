using System.Text.Json;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Leaves an explicitly staged development source publication unpinned so its funded successor can activate.</summary>
public static class EsDailyDevelopmentPreparationGate
{
    public static bool ReadAndShouldDefer(IHostEnvironment? environment, EsDailyDeploymentDefinition current)
        => ReadAndShouldDefer(environment?.IsDevelopment() == true, current, EsDailyExecutionPlan.FilePath);

    internal static bool ReadAndShouldDefer(bool development, EsDailyDeploymentDefinition current, string path)
    {
        if (!development || current.Receipt.Phase != EsDailyDeploymentPhase.Assigned
            || !File.Exists(path)) return false;
        // A malformed authored plan must not accidentally permit the source saga to pin a session.
        var plan = JsonSerializer.Deserialize<EsDailyExecutionPlan>(File.ReadAllBytes(path))
            ?? throw new InvalidDataException("ES_DAILY.PREPARATION_PLAN_INVALID");
        return ShouldDefer(true, current, plan);
    }

    public static bool ShouldDefer(bool development, EsDailyDeploymentDefinition current, EsDailyExecutionPlan? plan)
    {
        var request = current.Request;
        var receipt = current.Receipt;
        var source = receipt.Portfolio;
        var root = request.Portfolio;
        if (!development || plan is not { Automatic: true, PublishedEventId: > 0, ExpectedAssignmentRevision: > 0 }
            || receipt.Phase != EsDailyDeploymentPhase.Assigned || source is null
            || root.SingleActorExecution is { Enabled: true }
            || root.Environment != TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator
            || !root.Enabled || request.Strategies.Length != 4 || receipt.Children.Length != 6
            || receipt.AssignmentId == Guid.Empty || request.ExpectedAssignmentRevision == long.MaxValue
            || receipt.AssignmentRevision != request.ExpectedAssignmentRevision + 1
            || plan.ExpectedAssignmentRevision != receipt.AssignmentRevision
            || plan.SetId != source.SetId || root.ParameterSetId != source.SetId || request.SessionId.ScopeId != source.SetId
            || plan.Version != source.Version || root.Version != source.Version
            || !StringComparer.Ordinal.Equals(plan.Hash, source.PayloadSha256)
            || !StringComparer.Ordinal.Equals(plan.Contract, request.SessionId.Contract)
            || plan.FirstSession != request.SessionId.Date
            || !StringComparer.Ordinal.Equals(plan.Account, root.AccountAlias)
            || string.IsNullOrWhiteSpace(plan.Account) || plan.Portfolio <= 0 || plan.Fund <= 0
            || plan.Portfolio != root.PortfolioId || plan.Fund != root.FundId
            || plan.GrantId == Guid.Empty || plan.OwnerGeneration == Guid.Empty) return false;
        if (receipt.AssignmentId != EsDailyParameterScopeModel.AssignmentId(
            EsDailyParameterScopeModel.Create(plan.Account, plan.Fund, plan.Portfolio))) return false;
        var published = root with { Strategies = receipt.Children[..request.Strategies.Length],
            Filter = receipt.Children[request.Strategies.Length], Guard = receipt.Children[request.Strategies.Length + 1] };
        // This receipt is a committed source reference. Financial activation separately proves
        // plan.PublishedEventId's original stream/publication before issuing any grant.
        var value = ParameterSetValue.From(published);
        return StringComparer.Ordinal.Equals(source.ComponentCode, value.ComponentCode)
            && StringComparer.Ordinal.Equals(plan.Hash, ParameterValueCodec.Hash(value));
    }
}
