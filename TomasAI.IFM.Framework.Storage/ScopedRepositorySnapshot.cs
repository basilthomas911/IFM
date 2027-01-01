using System.Data;
using System.Data.Common;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Framework.Storage;

internal interface IScopedObjectRepository
{
    IObjectRepository CaptureRepository();
}
internal interface IScopedRepositoryConnectionIdentity
{
    object ConnectionIdentity { get; }
}

/// <summary>One captured owner/connection/transaction cut for delayed query execution.</summary>
internal sealed class ScopedRepositorySnapshot : IObjectRepository, IScopedRepositoryConnectionIdentity
{
    readonly DbConnectionScope scope;
    readonly IDbConnectionSetting setting;
    readonly Func<object?> transaction;
    readonly ObjectDataDbProvider provider;
    public ScopedRepositorySnapshot(DbConnectionScope scope, IDbConnectionSetting setting,
        ILogger<DbProvider> logger, Func<object?> transaction)
    {
        this.scope = scope; this.setting = setting; this.transaction = transaction;
        ConnectionIdentity = scope.ConnectionIdentity(setting.ProviderName, setting.ConnectionString);
        provider = new(this, logger);
    }
    public object ConnectionIdentity { get; }
    public string ConnectionString { get { scope.RequireActive(); return setting.ConnectionString; } }
    public string ProviderName => setting.ProviderName;
    public string StoredProcedureName { get; set; } = string.Empty;
    public string CommandText { get; set; } = string.Empty;
    public string Schema { get; set; } = string.Empty;
    public CommandType CommandType => CommandType.Text;
    public CommandType QueuedCommandType => default;
    public IObjectRepositoryConnection CreateConnection() => provider.CreateConnection();
    public DbParameter CreateParameter() => provider.CreateParameter().Parameter;
    public IObjectRepositoryContext Use(string name, string sql) => provider.CreateCommandTextContext(name, sql);
    public IObjectUriContext Use(string name, Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.Scheme != "file") throw new NotSupportedException("STORAGE.SCOPE.URI_SCHEME_UNSUPPORTED");
        return provider.CreateFileUriContext(name, uri, new DataReaderOptions(ConnectionString));
    }
    public Task ExecuteQueuedCommandsAsync(List<object> commands, bool useTransaction = false)
        => provider.CreateQueuedCommandsContext(commands).ExecuteQueuedCommandsAsync(commands, useTransaction);
    public IObjectRepositoryTransaction? BeginTransaction()
        => throw new NotSupportedException("STORAGE.SCOPE.BEGIN_ON_OWNING_REPOSITORY_REQUIRED");
    public object InTransaction() => transaction()!;
}
