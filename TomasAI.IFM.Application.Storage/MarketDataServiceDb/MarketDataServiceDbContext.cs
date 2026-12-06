using TomasAI.IFM.Domain.MarketData.Feed.Shared.Recovery;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage.MarketDataServiceDb;

/// <summary>Provides PostgreSQL persistence for current Databento contracts and ordered watchdog history.</summary>
/// <param name="settings">The named database connection settings.</param>
/// <param name="logger">The database-provider logger.</param>
public sealed class MarketDataServiceDbContext(
    IDbConnectionSettings settings,
    ILogger<DbProvider> logger)
    : ObjectDataRepository<MarketDataServiceDbContext>(settings[MarketDataServiceDbConnection], logger),
      IMarketDataServiceDbContext
{
    static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = 32 };

    internal readonly IDbConnectionSetting _connection = settings[MarketDataServiceDbConnection];
    internal readonly ILogger<DbProvider> _logger = logger;
    internal readonly TimeProvider _time = TimeProvider.System;
    internal readonly Action<DurableStoreWriteStage>? _writeObserver;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S6672", Justification = "The database provider owns this injected logger; retain its category and constructor contract while the context supplies structured component names.")]
    internal MarketDataServiceDbContext(
        IDbConnectionSettings settings,
        ILogger<DbProvider> logger,
        TimeProvider? timeProvider,
        Action<DurableStoreWriteStage>? writeObserver)
        : this(settings, logger)
    {
        _time = timeProvider ?? TimeProvider.System;
        _writeObserver = writeObserver;
    }

    /// <inheritdoc/>
    public Task AppendRecoveryLogAsync(RecoveryLogRow row, CancellationToken token = default)
        => this.WriteRecoveryLogRowAsync(row, token);

    /// <inheritdoc/>
    public Task<IReadOnlyList<string>> ReadRecoveryLogAsync(DateOnly valueDate, string? dataset, Guid? operationId, int limit, CancellationToken token = default)
        => this.ReadRecoveryLogRowsAsync(new RecoveryLogReadParameter(valueDate, dataset, operationId, limit), token);

    internal static DurableExistsRow MapToDurableExists(IObjectDataRecord row) => new(row.GetBool(0));
    internal static long MapToIncidentRowVersion(IObjectDataRecord row) => row.GetLong(0);
    internal static DurableSubscriptionOutboxItem MapToDurableOutboxItem(IObjectDataRecord row)
        => row.GetString(0).DeserializeDurable<DurableSubscriptionOutboxItem>(4096);
    internal static DurableCurrentRow MapToDurableCurrentRow(IObjectDataRecord row)
        => new(row.GetString(0), row.GetLong(1));
    internal static DurableOperationRow MapToDurableOperation(IObjectDataRecord row)
        => new(row.GetString(0), row.GetString(1).DeserializeDurable<DurableIntentResult>(4096));

    internal static string MapToRecoveryLogPayload(System.Data.Common.DbDataReader reader) => reader.GetString(0);

    /// <summary>Gets the Market Data Service database connection name.</summary>
    public const string MarketDataServiceDbConnection = "MarketDataServiceDbConnection";

    /// <summary>Gets the concrete Market Data Service database context.</summary>
    public override MarketDataServiceDbContext Database => this;

    /// <summary>Gets the Market Data Service database read capability.</summary>
    public IMarketDataServiceDbReadContext DbReader => this;

    /// <summary>Gets the Market Data Service database write capability.</summary>
    public IMarketDataServiceDbWriteContext DbWriter => this;

    /// <summary>Gets the assignment for a Databento contract role.</summary>
    /// <param name="role">The contract role.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The matching assignment, or <see langword="null"/> when none exists.</returns>
    public Task<FuturesRolloverContractAssignment?> GetAssignmentAsync(
        DatabentoContractRole role,
        CancellationToken cancellationToken = default)
        => Database
            .Use("MarketDataService.GetAssignment", MarketDataServiceDbSql.GetAssignment)

            .SetParameters(new RoleParameter(role))

            .ExecuteSingleAsync<FuturesRolloverContractAssignment?>(MapToAssignment, cancellationToken);

    /// <summary>Gets all current Databento contract assignments.</summary>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The ordered current assignments.</returns>
    public async Task<IReadOnlyList<FuturesRolloverContractAssignment>> ListAssignmentsAsync(
        CancellationToken cancellationToken = default)
        => [.. await Database
            .Use("MarketDataService.ListAssignments", MarketDataServiceDbSql.ListAssignments)

            .ExecuteQueryAsync(MapToAssignment, cancellationToken)

            .ConfigureAwait(false)];

    /// <summary>Inserts or updates a Databento contract assignment.</summary>
    /// <param name="assignment">The assignment to persist.</param>
    /// <param name="expectedRowVersion">The optimistic-concurrency row version.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>The persisted assignment.</returns>
    public async Task<FuturesRolloverContractAssignment> UpsertAssignmentAsync(
        FuturesRolloverContractAssignment assignment,
        long expectedRowVersion,
        CancellationToken cancellationToken = default)
    {
        var sql = expectedRowVersion == 0
            ? MarketDataServiceDbSql.InsertAssignment
            : MarketDataServiceDbSql.UpdateAssignment;
        var preparedParameters1 = new AssignmentParameter(assignment, expectedRowVersion);
        var saved = await Database
            .Use("MarketDataService.UpsertAssignment", sql)

            .SetParameters(preparedParameters1)
            .ExecuteSingleAsync<FuturesRolloverContractAssignment?>(MapToAssignment, cancellationToken)

            .ConfigureAwait(false);
        return saved ?? throw new InvalidOperationException("The assignment was concurrently changed or already exists.");
    }

    /// <summary>Deletes a Databento contract assignment.</summary>
    /// <param name="role">The contract role to delete.</param>
    /// <param name="expectedRowVersion">The optimistic-concurrency row version.</param>
    /// <param name="deletedBy">The identity requesting the deletion.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous delete operation.</returns>
    public async Task DeleteAssignmentAsync(
        DatabentoContractRole role,
        long expectedRowVersion,
        string deletedBy,
        CancellationToken cancellationToken = default)
    {
        var preparedParameters2 = new DeleteParameter(role, expectedRowVersion);
        var count = await Database
            .Use("MarketDataService.DeleteAssignment", MarketDataServiceDbSql.DeleteAssignment)

            .SetParameters(preparedParameters2)
            .ExecuteCommandAsync(cancellationToken)

            .ConfigureAwait(false);
        if (count.Sum() != 1)
            throw new InvalidOperationException("The assignment was concurrently changed or does not exist.");
    }

    /// <summary>Atomically replaces the front- and second-month VX assignments.</summary>
    /// <param name="front">The front-month assignment.</param>
    /// <param name="second">The second-month assignment.</param>
    /// <param name="expectedFrontVersion">The expected front-month row version.</param>
    /// <param name="expectedSecondVersion">The expected second-month row version.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>The persisted front- and second-month assignments.</returns>
    public async Task<IReadOnlyList<FuturesRolloverContractAssignment>> ReplaceVxAssignmentsAsync(
        FuturesRolloverContractAssignment front,
        FuturesRolloverContractAssignment second,
        long expectedFrontVersion,
        long expectedSecondVersion,
        CancellationToken cancellationToken = default)
    {
        var transaction = BeginTransaction();
        try
        {
            if (expectedFrontVersion != 0 || expectedSecondVersion != 0)
            {
                var deleteParameters = new VxPairDeleteParameter(
                    front.ContractRole,
                    expectedFrontVersion,
                    second.ContractRole,
                    expectedSecondVersion);
                var deleted = await Database
                    .Use("MarketDataService.DeleteVxAssignments", MarketDataServiceDbSql.DeleteVxPair)

            .SetParameters(deleteParameters)

            .ExecuteCommandAsync(cancellationToken)

            .ConfigureAwait(false);
                if (deleted.Sum() != 2)
                    throw new InvalidOperationException("A VX assignment was concurrently changed; neither role was committed.");
            }

            var insertParameters = new VxPairParameter(front, expectedFrontVersion, second, expectedSecondVersion);
            var inserted = await Database
                .Use("MarketDataService.InsertVxAssignments", MarketDataServiceDbSql.InsertVxPair)

            .SetParameters(insertParameters)

            .ExecuteCommandAsync(cancellationToken)

            .ConfigureAwait(false);
            if (inserted.Sum() != 2)
                throw new InvalidOperationException("The complete VX assignment pair was not stored; neither role was committed.");
            transaction?.Commit();
        }
        catch
        {
            transaction?.Rollback();
            throw;
        }

        var savedFront = await GetAssignmentAsync(DatabentoContractRole.VxFrontMonth, cancellationToken)

            .ConfigureAwait(false);
        var savedSecond = await GetAssignmentAsync(DatabentoContractRole.VxSecondMonth, cancellationToken)

            .ConfigureAwait(false);
        return [savedFront!, savedSecond!];
    }

    /// <inheritdoc/>
    public Task<DatabentoWatchdogObservation?> ReadWatchdogObservationAsync(Guid observationId, CancellationToken cancellationToken = default)
        => this.GetObservationByIdentityAsync(observationId, cancellationToken);

    /// <inheritdoc/>
    public Task InsertWatchdogObservationAsync(DatabentoWatchdogObservation observation, CancellationToken cancellationToken = default)
    {
        var parameters = new ObservationParameter(observation);
        return Database.Use("MarketDataService.InsertObservation", MarketDataServiceDbSql.InsertObservation)
            .SetParameters(parameters)
            .ExecuteCommandAsync(cancellationToken);
    }

    /// <summary>Gets a watchdog observation by its storage identifier.</summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The matching observation, or <see langword="null"/> when none exists.</returns>
    public Task<DatabentoWatchdogObservation?> GetObservationAsync(
        long id,
        CancellationToken cancellationToken = default)
        => Database
            .Use("MarketDataService.GetObservation", MarketDataServiceDbSql.GetObservation)

            .SetParameters(new IdParameter(id))

            .ExecuteSingleAsync<DatabentoWatchdogObservation?>(MapToObservation, cancellationToken);

    /// <summary>Updates a watchdog observation.</summary>
    /// <param name="observation">The observation to update.</param>
    /// <param name="expectedRowVersion">The optimistic-concurrency row version.</param>
    /// <param name="changedBy">The identity applying the update.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>The persisted observation.</returns>
    public async Task<DatabentoWatchdogObservation> UpdateObservationAsync(
        DatabentoWatchdogObservation observation,
        long expectedRowVersion,
        string changedBy,
        CancellationToken cancellationToken = default)
    {
        var parameters = new ObservationUpdateParameter(observation, expectedRowVersion, changedBy);
        var saved = await Database
            .Use("MarketDataService.UpdateObservation", MarketDataServiceDbSql.UpdateObservation)

            .SetParameters(parameters)

            .ExecuteSingleAsync<DatabentoWatchdogObservation?>(MapToObservation, cancellationToken)

            .ConfigureAwait(false);
        return saved ?? throw new InvalidOperationException("The watchdog observation was concurrently changed or does not exist.");
    }

    /// <summary>Deletes a watchdog observation.</summary>
    /// <param name="id">The storage identifier.</param>
    /// <param name="expectedRowVersion">The optimistic-concurrency row version.</param>
    /// <param name="deletedBy">The identity requesting the deletion.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous delete operation.</returns>
    public async Task DeleteObservationAsync(
        long id,
        long expectedRowVersion,
        string deletedBy,
        CancellationToken cancellationToken = default)
    {
        var preparedParameters4 = new ObservationDeleteParameter(id, expectedRowVersion);
        var count = await Database
            .Use("MarketDataService.DeleteObservation", MarketDataServiceDbSql.DeleteObservation)

            .SetParameters(preparedParameters4)
            .ExecuteCommandAsync(cancellationToken)

            .ConfigureAwait(false);
        if (count.Sum() != 1)
            throw new InvalidOperationException("The watchdog observation was concurrently changed or does not exist.");
    }

    /// <summary>Gets watchdog observations matching the supplied filters.</summary>
    /// <param name="valueDate">The optional value-date filter.</param>
    /// <param name="status">The optional major-status filter.</param>
    /// <param name="pageSize">The maximum number of observations to return.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The matching observations.</returns>
    public async Task<IReadOnlyList<DatabentoWatchdogObservation>> ListObservationsAsync(
        DateOnly? valueDate = null,
        DatabentoMajorStatus? status = null,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        var selection = new ObservationListParameter(valueDate, status, pageSize);
        var (name, sql) = selection.Statement;
        return [.. await Database
            .Use("MarketDataService." + name, sql)
            .SetParameters(selection)
            .ExecuteQueryAsync(MapToObservation, cancellationToken)
            .ConfigureAwait(false)];
    }

    /// <summary>Persists a dataset incident transition idempotently.</summary>
    /// <param name="transition">The incident transition to persist.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>The transition with its current row version.</returns>
    public async Task<DatasetIncidentTransition> PersistDatasetIncidentAsync(
        DatasetIncidentTransition transition,
        CancellationToken cancellationToken = default)
    {
        var preparedParameters5 = new IncidentParameter(transition);
        var version = await Database
            .Use("MarketDataService.PersistDatasetIncident", MarketDataServiceDbSql.PersistDatasetIncident)

            .SetParameters(preparedParameters5)
            .ExecuteScalarAsync(MapToIncidentRowVersion, cancellationToken)

            .ConfigureAwait(false);
        return transition with { RowVersion = version == 0 ? transition.RowVersion : version };
    }

    /// <summary>Gets all currently open dataset incidents.</summary>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The open dataset incident transitions.</returns>
    public async Task<IReadOnlyList<DatasetIncidentTransition>> ListOpenDatasetIncidentsAsync(
        CancellationToken cancellationToken = default)
        => [.. await Database
            .Use("MarketDataService.ListOpenDatasetIncidents", MarketDataServiceDbSql.ListOpenDatasetIncidents)

            .ExecuteQueryAsync(MapToIncident, cancellationToken)

            .ConfigureAwait(false)];

    /// <summary>Gets an immutable composition route plan by content identity.</summary>
    /// <param name="planId">The content-addressed plan identity.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The matching plan, or <see langword="null"/> when none exists.</returns>
    public Task<CompositionRoutePlan?> ReadAsync(string planId, CancellationToken cancellationToken)
        => Database
            .Use("MarketDataService.GetCompositionRoutePlan", MarketDataServiceDbSql.GetCompositionRoutePlan)

            .SetParameters(new CompositionRoutePlanIdParameter(planId))

            .ExecuteSingleAsync<CompositionRoutePlan?>(MapToCompositionRoutePlan, cancellationToken);

    /// <summary>Persists an immutable composition route plan idempotently.</summary>
    /// <param name="plan">The content-addressed plan to persist.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous persistence operation.</returns>
    public async Task SaveAsync(CompositionRoutePlan plan, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(plan, JsonOptions);
        var preparedParameters6 = new CompositionRoutePlanParameter(plan, payload);
        _ = await Database
            .Use("MarketDataService.InsertCompositionRoutePlan", MarketDataServiceDbSql.InsertCompositionRoutePlan)

            .SetParameters(preparedParameters6)
            .ExecuteCommandAsync(cancellationToken)

            .ConfigureAwait(false);
        var saved = await ReadAsync(plan.PlanId, cancellationToken)

            .ConfigureAwait(false);
        if (saved is null || !string.Equals(saved.PlanId,plan.PlanId,StringComparison.Ordinal))
            throw new InvalidDataException("Route plan commit could not be verified.");
    }

    /// <summary>Gets the durable subscription snapshot for a scope and dataset.</summary>
    /// <param name="scope">The durable ownership scope.</param>
    /// <param name="dataset">The provider dataset.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The current durable subscription snapshot.</returns>
    /// <inheritdoc/>
    public Task<IReadOnlyList<DurableCompactionProof>> ReadCompactionProofsAsync(string scope, string dataset, long revision,
        IReadOnlyList<DurableCompactionRequest> sources, CancellationToken cancellationToken = default)
        => this.ReadDurableCompactionProofsAsync(scope, dataset, revision, sources, cancellationToken);

    /// <summary>ReadAsync typed persistence operation.</summary>
/// <param name="scope">The supplied scope.</param>
/// <param name="dataset">The supplied dataset.</param>
/// <param name="cancellationToken">The supplied cancellationToken.</param>
/// <returns>The persistence operation result.</returns>
public Task<DurableSubscriptionSnapshot> ReadAsync(
        string scope,
        string dataset,
        CancellationToken cancellationToken = default)
        => this.ReadDurableSubscriptionAsync(scope, dataset, cancellationToken);

    /// <summary>Gets a previously persisted durable-intent operation result.</summary>
    /// <param name="scope">The durable ownership scope.</param>
    /// <param name="dataset">The provider dataset.</param>
    /// <param name="operationId">The idempotent operation identity.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The operation result, or <see langword="null"/> when it is unknown.</returns>
    public Task<DurableIntentResult?> FindOperationAsync(
        string scope,
        string dataset,
        Guid operationId,
        CancellationToken cancellationToken = default)
        => this.FindDurableOperationAsync(scope, dataset, operationId, cancellationToken);

    /// <summary>Applies a durable subscription authority mutation.</summary>
    /// <param name="command">The authority mutation qualified by the application owner.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns>The durable mutation result.</returns>
    public Task<DurableIntentResult> CommitAsync(
        DurableSubscriptionCommand command,
        CancellationToken cancellationToken = default)
        => this.ApplyDurableSubscriptionAsync(command, cancellationToken);

    /// <summary>Gets pending durable subscription outbox items.</summary>
    /// <param name="scope">The durable ownership scope.</param>
    /// <param name="dataset">The provider dataset.</param>
    /// <param name="pageSize">The maximum number of items to return.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous query.</param>
    /// <returns>The pending outbox items.</returns>
    public Task<IReadOnlyList<DurableSubscriptionOutboxItem>> ReadPendingOutboxAsync(
        string scope,
        string dataset,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
        => this.ReadPendingDurableOutboxAsync(scope, dataset, pageSize, cancellationToken);

    /// <summary>Acknowledges delivery of a durable subscription outbox item.</summary>
    /// <param name="scope">The durable ownership scope.</param>
    /// <param name="dataset">The provider dataset.</param>
    /// <param name="transitionId">The delivered transition identity.</param>
    /// <param name="cancellationToken">The token used to cancel the asynchronous operation.</param>
    /// <returns><see langword="true"/> when the item was acknowledged; otherwise, <see langword="false"/>.</returns>
    public Task<bool> AcknowledgeOutboxAsync(
        string scope,
        string dataset,
        Guid transitionId,
        CancellationToken cancellationToken = default)
        => this.AcknowledgeDurableOutboxAsync(scope, dataset, transitionId, cancellationToken);

    /// <summary>Maps the ordered PostgreSQL result to a contract assignment.</summary>
    /// <param name="row">The current result row.</param>
    /// <returns>The typed persisted value.</returns>
    internal static FuturesRolloverContractAssignment MapToAssignment(IObjectDataRecord row) => new()
    {
        ContractRole = Enum.Parse<DatabentoContractRole>(row.GetString(0)),
        RootSymbol = row.GetString(1),
        ContractId = row.GetString(2),
        Description = row.GetString(3),
        LocalSymbol = row.GetString(4),
        SecurityType = row.GetString(5),
        Currency = row.GetString(6),
        Exchange = row.GetString(7),
        Multiplier = row.GetString(8),
        LastTradeDate = row.GetDateOnly(9),
        NextRolloverDate = row.GetDateOnly(10),
        SourceContractHash = row.GetString(11),
        RowVersion = row.GetLong(12),
        CreatedOnUtc = row.GetDateTime(13).AsUtc(),
        CreatedBy = row.GetString(14),
        UpdatedOnUtc = row.GetDateTime(15).AsUtc(),
        UpdatedBy = row.GetString(16)
    };

    /// <summary>Maps the ordered PostgreSQL result to a watchdog observation.</summary>
    /// <param name="row">The current result row.</param>
    /// <returns>The typed persisted value.</returns>
    internal static DatabentoWatchdogObservation MapToObservation(IObjectDataRecord row) => new()
    {
        WatchdogStatusLogId = row.GetLong(0),
        ObservationId = row.GetGuid(1),
        CorrelationId = row.GetGuid(2),
        ValueDate = row.GetDateOnly(3),
        ObservedOnUtc = row.GetDateTime(4).AsUtc(),
        OperationReason = Enum.Parse<DatabentoOperationReason>(row.GetString(5)),
        MajorStatus = Enum.Parse<DatabentoMajorStatus>(row.GetString(6)),
        DisplayHealth = Enum.Parse<DatabentoDisplayHealth>(row.GetString(7)),
        CoreContractsReady = row.GetBool(8),
        RecoveryAttempt = row.GetInt(9),
        NativeBackend = row.GetString(10),
        NativeAbiVersion = row.GetInt(11),
        NativeGeneration = row.GetGuid(12),
        FailureStage = row.GetString(13),
        FailureDetail = row.GetString(14),
        FeedStatusDetails = JsonSerializer.Deserialize<DatabentoFeedWatchdogStatus[]>(row.GetString(15)) ?? [],
        RowVersion = row.GetLong(16)
    };

    /// <summary>Maps the ordered PostgreSQL result to a dataset incident.</summary>
    /// <param name="row">The current result row.</param>
    /// <returns>The typed persisted value.</returns>
    internal static DatasetIncidentTransition MapToIncident(IObjectDataRecord row) => new(
        row.GetGuid(0),
        row.GetGuid(1),
        JsonSerializer.Deserialize<DatasetIncidentSnapshot>(row.GetString(2))
            ?? throw new InvalidDataException("Persisted dataset incident snapshot is invalid."),
        row.GetLong(3));

    /// <summary>Maps the ordered PostgreSQL result to a composition route plan.</summary>
    /// <param name="row">The current result row.</param>
    /// <returns>The typed persisted value.</returns>
    internal static CompositionRoutePlan MapToCompositionRoutePlan(IObjectDataRecord row)
    {
        var result = JsonSerializer.Deserialize<CompositionRoutePlan>(
            row.GetString(0),
            JsonOptions)
            ?? throw new InvalidDataException("Persisted route plan is empty.");
        result.Validate();
        return result;
    }

    /// <summary>Maps persistence columns by explicit ordinal.</summary>
    internal static global::TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.DurableCompactionProof MapToPersistenceRow1(global::TomasAI.IFM.Shared.Storage.IObjectDataRecord row) => new DurableCompactionProof(row.GetString(0),row.GetLong(1),row.GetGuid(2),row.GetString(3));
}
