using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Portfolio.Shared.Preparation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.Api.Nats.Client;

/// <summary>Uses standard typed NATS transport without nested serialization or replacement operation identities.</summary>
public sealed class PortfolioFinancialApi(IActorProducer producer, TimeProvider? timeProvider = null) : NatsClientApi(producer, timeProvider), IPortfolioFinancialApi, IPortfolioOrderCompositionApi
{
    public ValueTask<ServiceResult<FunctionResult<PortfolioOrderCompositionCompletedEvent, PortfolioOrderCompositionFailedEvent>>> EvaluateAsync(
        EvaluatePortfolioOrderCompositionCommand request, CancellationToken cancellationToken = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestFunctionAsync<EvaluatePortfolioOrderCompositionCommand, FinancialExecutionId,
            FunctionResult<PortfolioOrderCompositionCompletedEvent, PortfolioOrderCompositionFailedEvent>>(
                request, request.EntityId, cancellationToken);
    }
    public ValueTask<ServiceResult<FunctionResult<PortfolioCloseOrderCompositionCompletedEvent, PortfolioCloseOrderCompositionFailedEvent>>> EvaluateCloseAsync(
        EvaluatePortfolioCloseOrderCompositionCommand request, CancellationToken cancellationToken = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestFunctionAsync<EvaluatePortfolioCloseOrderCompositionCommand, FinancialExecutionId,
            FunctionResult<PortfolioCloseOrderCompositionCompletedEvent, PortfolioCloseOrderCompositionFailedEvent>>(
                request, request.EntityId, cancellationToken);
    }
    public async Task<ServiceResult<FinancialRead<FinancialAuthorityDraft>>> PrepareFinancialAuthorityAsync(FinancialReadScope scope, PrepareFinancialAuthorityRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        var command = PrepareFinancialAuthorityCommand.ForOperation(Guid.NewGuid()) with { Scope = scope, Parameters = request };
        var result = await RequestFunctionAsync<PrepareFinancialAuthorityCommand, ActorEntityId,
            FunctionResult<FinancialAuthorityPreparationCompletedEvent, FinancialAuthorityPreparationFailedEvent>>(
                command, command.EntityId, token).ConfigureAwait(false);
        return PreparationResult(result, command.CommandId, static completed => completed.Value);
    }
    public async Task<ServiceResult<FinancialRead<FinancialBookSetup>>> PrepareFinancialBookAsync(FinancialReadScope scope, PrepareFinancialBookRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        var command = PrepareFinancialBookCommand.ForOperation(Guid.NewGuid()) with { Scope = scope, Parameters = request };
        var result = await RequestFunctionAsync<PrepareFinancialBookCommand, ActorEntityId,
            FunctionResult<FinancialBookPreparationCompletedEvent, FinancialBookPreparationFailedEvent>>(
                command, command.EntityId, token).ConfigureAwait(false);
        return PreparationResult(result, command.CommandId, static completed => completed.Value);
    }

    static ServiceResult<T> PreparationResult<TCompleted, TFailed, T>(
        ServiceResult<FunctionResult<TCompleted, TFailed>> reply, Guid commandId, Func<TCompleted, T> value)
        where TCompleted : PortfolioPreparationComplete<ActorEntityId>
        where TFailed : PortfolioPreparationFail<ActorEntityId>
        where T : class
        => reply is { Success: true, Value: { IsCompleted: true, Completed: { } completed } } && completed.CommandId == commandId
            ? new ServiceOk<T>(value(completed))
            : new ServiceFailed<T>(reply.Value?.Failed?.ErrorCode ?? (reply.ErrorCode != 0 ? reply.ErrorCode : FinancialReasons.PersistenceFailed),
                reply.Value?.Failed?.ErrorMessage ?? reply.ErrorMessage);
    public Task<ServiceResult<FinancialRead<FinancialLedgerConfiguration>>> GetFinancialLedgerConfigurationAsync(FinancialReadScope scope, GetFinancialLedgerConfigurationRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetFinancialLedgerConfigurationRequest, FinancialLedgerConfiguration>(scope, request, "GeneralLedgerQuery", "GetFinancialLedgerConfiguration", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialPostingConfiguration>>> GetFinancialPostingConfigurationAsync(FinancialReadScope scope, GetFinancialPostingConfigurationRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetFinancialPostingConfigurationRequest, FinancialPostingConfiguration>(scope, request, "GeneralLedgerQuery", "GetFinancialPostingConfiguration", token);
    }
    public Task<ServiceResult<FinancialRead<FundRiskAuthorizationEvidence>>> GetFundRiskAuthorizationAsync(FinancialReadScope scope, GetFundRiskAuthorizationRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetFundRiskAuthorizationRequest, FundRiskAuthorizationEvidence>(scope, request, "GeneralLedgerQuery", "GetFundRiskAuthorization", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialAdmissionSnapshot>>> GetFinancialAdmissionSnapshotAsync(FinancialReadScope scope, GetFinancialAdmissionSnapshotRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetFinancialAdmissionSnapshotRequest, FinancialAdmissionSnapshot>(scope, request, "CapacityReservationQuery", "GetFinancialAdmissionSnapshot", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialOperationOutcome>>> GetPostingReceiptAsync(FinancialReadScope scope, GetPostingReceiptRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetPostingReceiptRequest, FinancialOperationOutcome>(scope, request, "GeneralLedgerQuery", "GetPostingReceipt", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialJournal>>> GetJournalAsync(FinancialReadScope scope, GetJournalRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetJournalRequest, FinancialJournal>(scope, request, "GeneralLedgerQuery", "GetJournal", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialBalanceSnapshot>>> GetAccountBalancesAsync(FinancialReadScope scope, GetAccountBalancesRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetAccountBalancesRequest, FinancialBalanceSnapshot>(scope, request, "GeneralLedgerQuery", "GetAccountBalances", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialTrialBalance>>> GetTrialBalanceAsync(FinancialReadScope scope, GetTrialBalanceRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetTrialBalanceRequest, FinancialTrialBalance>(scope, request, "GeneralLedgerQuery", "GetTrialBalance", token);
    }
    public Task<ServiceResult<FinancialRead<FundPerformanceMetrics>>> GetFundPerformanceMetricsAsync(FinancialReadScope scope, GetFundPerformanceMetricsRequest request, CancellationToken token = default)
        => Read<GetFundPerformanceMetricsRequest, FundPerformanceMetrics>(scope, request, GetFundPerformanceMetricsQuery.Actor, GetFundPerformanceMetricsQuery.Verb, token);
    public Task<ServiceResult<FinancialRead<FinancialPage<FinancialTransactionRow>>>> GetFundTransactionsPageAsync(FinancialReadScope scope, GetFundTransactionsPageRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetFundTransactionsPageRequest, FinancialPage<FinancialTransactionRow>>(scope, request, "GeneralLedgerQuery", "GetFundTransactionsPage", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialReconciliationView>>> GetReconciliationAsync(FinancialReadScope scope, GetReconciliationRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetReconciliationRequest, FinancialReconciliationView>(scope, request, "GeneralLedgerQuery", "GetReconciliation", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialReservationView>>> GetCapacityReservationAsync(FinancialReadScope scope, GetCapacityReservationRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetCapacityReservationRequest, FinancialReservationView>(scope, request, "CapacityReservationQuery", "GetCapacityReservation", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialCapacityUsage>>> GetCapacityUsageAsync(FinancialReadScope scope, GetCapacityUsageRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetCapacityUsageRequest, FinancialCapacityUsage>(scope, request, "CapacityReservationQuery", "GetCapacityUsage", token);
    }
    public Task<ServiceResult<FinancialRead<FinancialPage<FinancialReservationView>>>> GetFundReservationsPageAsync(FinancialReadScope scope, GetFundReservationsPageRequest request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Read<GetFundReservationsPageRequest, FinancialPage<FinancialReservationView>>(scope, request, "CapacityReservationQuery", "GetFundReservationsPage", token);
    }
    public ValueTask<ServiceResult<GuidResult>> SubmitEmulatorOrderAsync(SubmitEmulatorOrderCommand request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestCommandResultAsync<SubmitEmulatorOrderCommand, LedgerPortfolioId, GuidResult>(request, request.EntityId, token);
    }
    public ValueTask<ServiceResult<GuidResult>> PostAsync(PostFundTransactionCommand request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestCommandResultAsync<PostFundTransactionCommand, LedgerPortfolioId, GuidResult>(request, request.EntityId, token);
    }
    public ValueTask<ServiceResult<GuidResult>> ConfigureAsync(ConfigureLedgerCommand request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestCommandResultAsync<ConfigureLedgerCommand, LedgerPortfolioId, GuidResult>(request, request.EntityId, token);
    }
    public ValueTask<ServiceResult<GuidResult>> PostBatchAsync(PostFundTransactionsCommand request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestCommandResultAsync<PostFundTransactionsCommand, LedgerPortfolioId, GuidResult>(request, request.EntityId, token);
    }
    public ValueTask<ServiceResult<GuidResult>> ChangeAsync(ChangeCapacityReservationCommand request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestCommandResultAsync<ChangeCapacityReservationCommand, CapacityReservationEntityId, GuidResult>(request, request.EntityId, token);
    }
    public ValueTask<ServiceResult<FunctionResult<CapacityReservationCompletedEvent, CapacityReservationFailedEvent>>> ReserveAsync(ReservePortfolioTradeRiskCommand request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestFunctionAsync<ReservePortfolioTradeRiskCommand, FinancialExecutionId, FunctionResult<CapacityReservationCompletedEvent, CapacityReservationFailedEvent>>(request, request.EntityId, token);
    }
    public ValueTask<ServiceResult<FunctionResult<CapacityConsumptionCompletedEvent, CapacityConsumptionFailedEvent>>> ConsumeAsync(ConsumeCapacityReservationCommand request, CancellationToken token = default)
        
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestFunctionAsync<ConsumeCapacityReservationCommand, FinancialExecutionId, FunctionResult<CapacityConsumptionCompletedEvent, CapacityConsumptionFailedEvent>>(request, request.EntityId, token);
    }
    async Task<ServiceResult<FinancialRead<TResult>>> Read<TRequest, TResult>(FinancialReadScope scope, TRequest parameters, string actor, string verb, CancellationToken token)
        where TResult : class
    {
        var entity = new LedgerPortfolioId(scope.PortfolioId);
        var subject = new ActorSubject(ActorType.Query, actor, verb, entity.Format());
        var correlationId = PortfolioRequestCorrelation.CurrentOrNew();
        var requestedAtUtc = BusinessTimeProvider.GetUtcNow().UtcDateTime;
        object query = parameters switch
        {
            GetFinancialLedgerConfigurationRequest value => new GetFinancialLedgerConfigurationQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetFinancialPostingConfigurationRequest value => new GetFinancialPostingConfigurationQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetFundRiskAuthorizationRequest value => new GetFundRiskAuthorizationQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetFinancialAdmissionSnapshotRequest value => new GetFinancialAdmissionSnapshotQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetPostingReceiptRequest value => new GetPostingReceiptQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetJournalRequest value => new GetJournalQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetAccountBalancesRequest value => new GetAccountBalancesQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetTrialBalanceRequest value => new GetTrialBalanceQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetFundPerformanceMetricsRequest value => new GetFundPerformanceMetricsQuery { Parameters = value, Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetFundTransactionsPageRequest value => new GetFundTransactionsPageQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetReconciliationRequest value => new GetReconciliationQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetCapacityReservationRequest value => new GetCapacityReservationQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetCapacityUsageRequest value => new GetCapacityUsageQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            GetFundReservationsPageRequest value => new GetFundReservationsPageQuery(value) { Subject = subject, EntityId = entity, Scope = scope, CorrelationId = correlationId, RequestedAtUtc = requestedAtUtc },
            _ => throw new InvalidOperationException($"Unsupported Portfolio financial query parameters {typeof(TRequest).FullName}."),
        };
        var result = query switch
        {
            GetFinancialLedgerConfigurationQuery value => (object)await RequestAsync<GetFinancialLedgerConfigurationQuery, FinancialRead<FinancialLedgerConfiguration>>(subject, value, token).ConfigureAwait(false),
            GetFinancialPostingConfigurationQuery value => (object)await RequestAsync<GetFinancialPostingConfigurationQuery, FinancialRead<FinancialPostingConfiguration>>(subject, value, token).ConfigureAwait(false),
            GetFundRiskAuthorizationQuery value => (object)await RequestAsync<GetFundRiskAuthorizationQuery, FinancialRead<FundRiskAuthorizationEvidence>>(subject, value, token).ConfigureAwait(false),
            GetFinancialAdmissionSnapshotQuery value => (object)await RequestAsync<GetFinancialAdmissionSnapshotQuery, FinancialRead<FinancialAdmissionSnapshot>>(subject, value, token).ConfigureAwait(false),
            GetPostingReceiptQuery value => (object)await RequestAsync<GetPostingReceiptQuery, FinancialRead<FinancialOperationOutcome>>(subject, value, token).ConfigureAwait(false),
            GetJournalQuery value => (object)await RequestAsync<GetJournalQuery, FinancialRead<FinancialJournal>>(subject, value, token).ConfigureAwait(false),
            GetAccountBalancesQuery value => (object)await RequestAsync<GetAccountBalancesQuery, FinancialRead<FinancialBalanceSnapshot>>(subject, value, token).ConfigureAwait(false),
            GetTrialBalanceQuery value => (object)await RequestAsync<GetTrialBalanceQuery, FinancialRead<FinancialTrialBalance>>(subject, value, token).ConfigureAwait(false),
            GetFundPerformanceMetricsQuery value => (object)await RequestAsync<GetFundPerformanceMetricsQuery, FinancialRead<FundPerformanceMetrics>>(subject, value, token).ConfigureAwait(false),
            GetFundTransactionsPageQuery value => (object)await RequestAsync<GetFundTransactionsPageQuery, FinancialRead<FinancialPage<FinancialTransactionRow>>>(subject, value, token).ConfigureAwait(false),
            GetReconciliationQuery value => (object)await RequestAsync<GetReconciliationQuery, FinancialRead<FinancialReconciliationView>>(subject, value, token).ConfigureAwait(false),
            GetCapacityReservationQuery value => (object)await RequestAsync<GetCapacityReservationQuery, FinancialRead<FinancialReservationView>>(subject, value, token).ConfigureAwait(false),
            GetCapacityUsageQuery value => (object)await RequestAsync<GetCapacityUsageQuery, FinancialRead<FinancialCapacityUsage>>(subject, value, token).ConfigureAwait(false),
            GetFundReservationsPageQuery value => (object)await RequestAsync<GetFundReservationsPageQuery, FinancialRead<FinancialPage<FinancialReservationView>>>(subject, value, token).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"Unsupported Portfolio financial query {query.GetType().FullName}."),
        };
        return (ServiceResult<FinancialRead<TResult>>)result;
    }
}
