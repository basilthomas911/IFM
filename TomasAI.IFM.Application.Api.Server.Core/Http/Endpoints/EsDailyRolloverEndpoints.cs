using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Api.Server.Core.Http.Endpoints;

public sealed record RetireStagedEsDailyGrantRequest(Guid GrantId, Guid OwnerGeneration, string Account,
    long ExpectedFinancialRevision, long ExpectedBrokerOwnerEpoch, long MinimumBrokerCommitRevision,
    Guid CommandId, Guid OperationId, Guid CorrelationId, Guid CausationId, DateTime RequestedAtUtc, DateTime ExpiresAtUtc);

/// <summary>Development operator recovery boundary; never publishes or activates a replacement execution profile.</summary>
public static class EsDailyRolloverEndpoints
{
    public static bool Allowed(bool development, IPAddress? remote) => development && remote is not null && IPAddress.IsLoopback(remote);
    public static void Map(WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) return;
        app.MapGet("/api/development/es-daily/rollover-status", StatusAsync);
        app.MapPost("/api/development/es-daily/retire-staged-grant", RetireAsync);
    }
    static bool Allowed(HttpContext http) => Allowed(http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment(),http.Connection.RemoteIpAddress);
    static ITradeBroker Broker(HttpContext http) => http.RequestServices.GetRequiredService<SimpleInjector.Container>().GetInstance<ITradeBroker>();
    static async Task<EsDailyExecutionPlan> PlanAsync(CancellationToken token) => JsonSerializer.Deserialize<EsDailyExecutionPlan>(await File.ReadAllTextAsync(EsDailyExecutionPlan.FilePath,token)) ?? throw new InvalidDataException("ES_DAILY.PLAN_MISSING");
    public static RetireEsDailyStandingGrantCommand Command(EsDailyExecutionPlan plan, RetireStagedEsDailyGrantRequest request)
    {
        if(request.GrantId!=plan.GrantId || request.OwnerGeneration!=plan.OwnerGeneration || request.Account!=plan.Account ||
            request.OperationId!=plan.OwnerGeneration || request.CommandId==Guid.Empty || request.CorrelationId==Guid.Empty || request.CausationId==Guid.Empty ||
            request.ExpectedFinancialRevision<0 || request.ExpectedBrokerOwnerEpoch<=0 || request.MinimumBrokerCommitRevision<0 ||
            request.RequestedAtUtc.Kind!=DateTimeKind.Utc || request.ExpiresAtUtc.Kind!=DateTimeKind.Utc || request.ExpiresAtUtc<=request.RequestedAtUtc)
            throw new InvalidOperationException("ES_DAILY.ROLLOVER_REQUEST_MISMATCH");
        var id=new FinancialExecutionId(plan.Portfolio,request.OperationId);
        var command=new RetireEsDailyStandingGrantCommand {CommandId=request.CommandId,OperationId=request.OperationId,PortfolioId=plan.Portfolio,EntityId=id,
            CorrelationId=request.CorrelationId,CausationId=request.CausationId,RequestedAtUtc=request.RequestedAtUtc,ExpiresAtUtc=request.ExpiresAtUtc,
            Subject=new(ActorType.Command,RetireEsDailyStandingGrantCommand.Actor,RetireEsDailyStandingGrantCommand.Verb,id.Format()),
            ExpectedFinancialRevision=request.ExpectedFinancialRevision,Access=new("Development ES rollover",["PortfolioAdministrator"]),
            Body=new(){GrantId=plan.GrantId,ExpectedBrokerOwnerEpoch=request.ExpectedBrokerOwnerEpoch,MinimumBrokerCommitRevision=request.MinimumBrokerCommitRevision,
                MaximumRecoveryRecords=100000,Reason="Retire prior-contract Development grant before qualified ES rollover"}};
        return command with {InputSha256=FinancialCanonicalHash.Request(command)};
    }
    static async Task<IResult> StatusAsync(HttpContext http,CancellationToken token)
    {
        if(!Allowed(http)) return Results.NotFound();
        var plan=await PlanAsync(token);var broker=Broker(http);
        if(broker.Environment!=BrokerEnvironment.Emulator || broker.AccountAlias!=plan.Account) return Results.Conflict(new{Error="ES_DAILY.BROKER_MISMATCH"});
        var financial=await http.RequestServices.GetRequiredService<FinancialAuthorityPreparationStore>().ReadAsync(plan.Portfolio,token);
        var grant=await http.RequestServices.GetRequiredService<EsDailyStandingGrantStore>().FindActiveAsync(plan.Portfolio,plan.GrantId,token);
        var ownership=await broker.ReadSubmissionOwnershipAsync(token);var account=await broker.GetAccountSnapshotAsync(token);
        return Results.Ok(new{Plan=plan,FinancialRevision=financial.Revision,PendingGrant=grant,Ownership=ownership,
            Account=new{account.AccountAlias,account.Currency,account.Complete,account.CashBalance,account.Generation,account.SourceSequence,account.Positions},
            ActiveSession=http.RequestServices.GetService<EsDailyPaperOwner>()?.SessionDate});
    }
    static async Task<IResult> RetireAsync(HttpContext http,RetireStagedEsDailyGrantRequest request,CancellationToken token)
    {
        if(!Allowed(http)) return Results.NotFound();
        var plan=await PlanAsync(token);var broker=Broker(http);
        if(broker.Environment!=BrokerEnvironment.Emulator || broker.AccountAlias!=plan.Account) return Results.Conflict(new{Error="ES_DAILY.BROKER_MISMATCH"});
        RetireEsDailyStandingGrantCommand command;
        try {command=Command(plan,request);}catch(InvalidOperationException){return Results.Conflict(new{Error="ES_DAILY.ROLLOVER_REQUEST_MISMATCH"});}
        var tx=http.RequestServices.GetRequiredService<IPostgresEventTransaction>();
        var completed=await new PortfolioFinancialStore(tx).ReadOperationAsync<EsDailyStandingGrantRetiredEvent>(plan.Portfolio,command.OperationId,command.InputSha256,token);
        if(completed is not null) return Results.Ok(completed);
        if(http.RequestServices.GetService<EsDailyPaperOwner>()?.SessionDate is not null) return Results.Conflict(new{Error="ES_DAILY.EXECUTION_SESSION_ACTIVE"});
        var pending=await tx.ExecuteAsync(async(db,ct)=>await db.ReadLatestCommittedEventAsync($"EsDailyStandingGrantRetirement.{plan.Portfolio}.{plan.GrantId:N}",ct),token);
        if(pending is not null)
        {
            if(pending.ToDomainEvent() is not EsDailyStandingGrantRetirementRequestedEvent original || original.OperationId!=command.OperationId || original.CommandId!=command.CommandId || original.InputHash!=command.InputSha256)
                return Results.Conflict(new{Error="ES_DAILY.RETIREMENT_RETRY_MISMATCH"});
        }
        else
        {
            var snapshot=await http.RequestServices.GetRequiredService<FinancialAuthorityPreparationStore>().ReadAsync(plan.Portfolio,token);
            var ownership=await broker.ReadSubmissionOwnershipAsync(token);
            if(snapshot.Revision!=request.ExpectedFinancialRevision || ownership.AccountAlias!=plan.Account || ownership.OwnerEpoch!=request.ExpectedBrokerOwnerEpoch || ownership.CommitRevision<request.MinimumBrokerCommitRevision)
                return Results.Conflict(new{Error="ES_DAILY.RETIREMENT_SNAPSHOT_CHANGED"});
            var grant=await http.RequestServices.GetRequiredService<EsDailyStandingGrantStore>().FindActiveAsync(plan.Portfolio,plan.GrantId,token);
            if(grant is null || grant.OwnerGeneration!=plan.OwnerGeneration || grant.AccountAlias!=plan.Account || grant.ExactContract!=plan.Contract)
                return Results.Conflict(new{Error="ES_DAILY.RETIREMENT_GRANT_CHANGED"});
        }
        var receipt=await http.RequestServices.GetRequiredService<EsDailyStandingGrantRetirement>().RetireAsync(command,token);
        return Results.Ok(receipt);
    }
}
