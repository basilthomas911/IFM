using Microsoft.Extensions.Logging;
using System.Data;
using System.Data.Common;

namespace TomasAI.IFM.Framework.Storage
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1012", Justification = "Preserves the existing public construction contract.")]
    public abstract class DbProvider : IObjectCreateProvider
    {
        readonly IObjectRepository _repo;
        readonly ILogger<DbProvider> _logger;
        readonly Lazy<object> _connectionIdentity;

        /// <summary>
        /// create objects that are requested by repository object
        /// </summary>
        /// <param name="repo"></param>
        protected DbProvider(IObjectRepository repo, ILogger<DbProvider> logger)
        {
            if (repo == null)
                throw new ArgumentException("DbCreateProvider: repository parameter is empty",nameof(repo));
            _repo = repo;
            _logger = logger;
            // ObjectDataRepository creates this provider before assigning its immutable
            // connection settings, so defer the digest until the first queue validation.
            _connectionIdentity = new Lazy<object>(
                () => RepositoryConnectionIdentity.Get(repo),
                LazyThreadSafetyMode.ExecutionAndPublication);
        }

        /// <summary>
        /// create ado.net IDbConnection object
        /// </summary>
        /// <returns></returns>
        public IObjectRepositoryConnection CreateConnection()
            => ObjectDataRepositoryConnection.Create(_repo.ProviderName);

        /// <summary>
        /// create ado.net IDbDataParameter object
        /// </summary>
        /// <returns></returns>
        public IObjectRepositoryParameter CreateParameter()
            => ObjectDataRepositoryParameter.Create(_repo.ProviderName);

        /// <summary>
        /// create stored procedure context
        /// </summary>
        /// <param name="storedProcName"></param>
        /// <returns></returns>
        public IObjectRepositoryContext CreateStoredProcedureContext(string storedProcName)
            => new ObjectDataStoredProcedureContext(_repo, _logger, storedProcName);

        /// <summary>
        /// create command text context
        /// </summary>
        /// <param name="commandName"></param>
        /// <param name="commandText"></param>
        /// <returns></returns>
        public IObjectRepositoryContext CreateCommandTextContext(string commandName, string commandText)
            => new ObjectDataCommandTextContext(_repo, _logger, commandName, commandText);

        /// <summary>
        /// create queued commands context
        /// </summary>
        /// <param name="queuedCommands"></param>
        /// <returns></returns>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S1133", Justification = "Obsolete adapter remains until provider migration completes; callers are directed to validated queue metadata.")]
        [Obsolete("Use CreateQueuedCommandsContext(IReadOnlyCollection<object>) so queue metadata can be validated.")]
        public virtual IObjectRepositoryContext CreateQueuedCommandsContext()
            => new ObjectDataCommandTextContext(_repo, _logger, "LegacyQueuedCommands", string.Empty);

        /// <summary>
        /// Creates an execution context from metadata carried by the supplied queue.
        /// Independent callers can therefore build and execute queues concurrently
        /// without sharing or clearing repository-global bookkeeping.
        /// </summary>
        public virtual IObjectRepositoryContext CreateQueuedCommandsContext(
            IReadOnlyCollection<object> queuedCommands)
        {
            ArgumentNullException.ThrowIfNull(queuedCommands);
            if (queuedCommands.Count == 0)
                throw new ArgumentException("DbProvider.CreateQueuedCommandsContext: no queued commands",nameof(queuedCommands));

            CommandType? commandType = null;
            var connectionIdentity = _repo is IScopedObjectRepository scoped
                ? RepositoryConnectionIdentity.Get(scoped.CaptureRepository()) : _connectionIdentity.Value;
            foreach (var queuedCommand in queuedCommands)
            {
                if (queuedCommand is not IObjectDataQueuedCommandMetadata metadata)
                {
                    throw new ArgumentException(                        "DbProvider.CreateQueuedCommandsContext: unsupported queued command type",nameof(queuedCommands));
                }
                if (!string.IsNullOrEmpty(metadata.ProviderName) &&
                    !string.Equals(metadata.ProviderName, _repo.ProviderName, StringComparison.Ordinal))
                {
                    throw new ArgumentException(                        "DbProvider.CreateQueuedCommandsContext: all queued commands must use the repository provider",nameof(queuedCommands));
                }
                if (metadata.ConnectionIdentity is not null &&
                    !metadata.ConnectionIdentity.Equals(connectionIdentity))
                {
                    throw new ArgumentException(                        "DbProvider.CreateQueuedCommandsContext: all queued commands must use the repository connection",nameof(queuedCommands));
                }
                if (commandType.HasValue && commandType.Value != metadata.CommandType)
                {
                    throw new ArgumentException(                        "DbProvider.CreateQueuedCommandsContext: all queued commands must use same context type",nameof(queuedCommands));
                }
                commandType = metadata.CommandType;
            }

            return commandType switch
            {
                CommandType.Text => new ObjectDataCommandTextContext(
                    _repo,
                    _logger,
                    "QueuedCommands",
                    string.Empty),
                CommandType.StoredProcedure => new ObjectDataStoredProcedureContext(_repo, _logger),
                _ => throw new ArgumentException(                    "DbProvider.CreateQueuedCommandsContext: unsupported queued command context type",nameof(queuedCommands))            };
        }

        /// <summary>
        /// create command text context
        /// </summary>
        /// <param name="repo"></param>
        /// <returns></returns>
        public IObjectBulkCopyContext CreateBulkCopyContext(DataTable bulkCopyDataTable)
            => new ObjectDataBulkCopyContext(_repo, bulkCopyDataTable);

        public IObjectDataReaderContext CreateDataReaderContext(IDataReaderOptions dataReaderOptions)
            => new ObjectDataReaderContext(_repo, dataReaderOptions);

        public IObjectUriContext CreateFileUriContext(
            string commandName,
            Uri uriObject,
            IDataReaderOptions dataReaderOptions)
            => new ObjectFileUriContext(commandName, uriObject, dataReaderOptions);

        public IObjectUriContext CreateHttpUriContext(
            string commandName,
            Uri uriObject,
            IDataReaderOptions dataReaderOptions)
            => default!;

        public IObjectRepositoryTransaction<TRepo>? CreateTransaction<TRepo>() where TRepo : IObjectRepository
            => ObjectDataRepositoryTransaction.Create<TRepo>(_repo.ProviderName);
    }

}
