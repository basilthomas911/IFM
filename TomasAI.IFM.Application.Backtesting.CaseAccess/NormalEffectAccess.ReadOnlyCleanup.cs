using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Data;
using System.Data.Common;
using System.Globalization;

namespace TomasAI.IFM.Application.Backtesting.CaseAccess;

public static partial class NormalEffectAccess
{
    static readonly AsyncLocal<ReadOnlyCleanupScope?> ReadOnlyCleanup=new();
    public static bool OriginalReadOnlyCleanupActive=>ReadOnlyCleanup.Value is not null;

    /// <summary>Only the original registered cleanup owner may wrap its real server-readonly transaction.</summary>
    internal static async Task<T> RunOriginalPostgresReadOnlyCleanupAsync<T>(Guid run,long generation,string requestSha256,string route,
        IReadOnlyDictionary<string,string> canonicalQueries,Action requireRegisteredOriginalCleanup,Func<Task<T>> serverReadOnlyTransaction)
    {
        ArgumentNullException.ThrowIfNull(serverReadOnlyTransaction);ArgumentNullException.ThrowIfNull(requireRegisteredOriginalCleanup);
        var session=Volatile.Read(ref installed)??throw new CaseAccessException("ACCESS.NORMAL.GUARD_REQUIRED");
        if(ReadOnlyCleanup.Value is not null||session.Subject.RunId!=run||session.Subject.Generation!=generation||session.Subject.SubmittedRequestSha256!=requestSha256)
            throw new CaseAccessException("ACCESS.CLEANUP.ORIGINAL_POSTGRES_OWNER_REQUIRED");
        var scope=new ReadOnlyCleanupScope(session,route,canonicalQueries,requireRegisteredOriginalCleanup);requireRegisteredOriginalCleanup();
        using var activity=session.ObserveReadOnlyCleanup(route,requireRegisteredOriginalCleanup);ReadOnlyCleanup.Value=scope;
        try{var value=await serverReadOnlyTransaction().ConfigureAwait(false);requireRegisteredOriginalCleanup();session.ReadOnlyCleanupOutcome(route,"Observed");return value;}
        catch{session.ReadOnlyCleanupOutcome(route,"Failed");throw;}
        finally{scope.Close();ReadOnlyCleanup.Value=null;}
    }

    /// <summary>Called at the actual enlisted SQL actuator, before any statement is sent.</summary>
    internal static string RequireOriginalReadOnlyCleanupSql(DbConnection connection,string sql)
        =>ReadOnlyCleanup.Value is{} scope?scope.Sql(connection,sql):sql;

    sealed class ReadOnlyCleanupScope
    {
        readonly CaseAccessSession session;readonly string route;readonly Dictionary<string,string> queries;readonly Action requireOwner;DbConnection? actualConnection;int closed;
        public ReadOnlyCleanupScope(CaseAccessSession session,string route,IReadOnlyDictionary<string,string> queries,Action requireOwner)
        {
            this.session=session;this.route=CaseAccessSession.Canonical(route);this.requireOwner=requireOwner;
            if(!Uri.TryCreate(route,UriKind.Absolute,out var uri)||uri.Scheme!="postgres"||uri.Host!="127.0.0.1"||uri.Port<1024||uri.AbsolutePath.Split('/').Length!=3||queries is null||queries.Count is <1 or >64)
                throw new CaseAccessException("ACCESS.CLEANUP.EXACT_READONLY_SCOPE_REQUIRED");
            this.queries=new(StringComparer.Ordinal);
            foreach(var pair in queries){CheckSql(pair.Key);CheckSql(pair.Value);this.queries.Add(pair.Key,pair.Value);}
        }
        static void CheckSql(string sql)
        {
            if(string.IsNullOrWhiteSpace(sql)||sql.Length>65536)throw new CaseAccessException("ACCESS.CLEANUP.QUERY_INVALID");
            var text=sql.Trim().TrimEnd(';').TrimEnd();
            if(text.Contains(';')||!(text.StartsWith("SELECT",StringComparison.OrdinalIgnoreCase)||text.StartsWith("WITH",StringComparison.OrdinalIgnoreCase))||
                Regex.IsMatch(text,@"\b(INSERT|UPDATE|DELETE|MERGE|COPY|CALL|DO|ALTER|CREATE|DROP|TRUNCATE|COMMIT|ROLLBACK|BEGIN|SET|RESET|PREPARE|EXECUTE|GRANT|REVOKE|VACUUM)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                throw new CaseAccessException("ACCESS.CLEANUP.QUERY_NOT_READONLY");
        }
        void Fence(){if(Volatile.Read(ref closed)!=0)throw new CaseAccessException("ACCESS.CLEANUP.SCOPE_CLOSED");requireOwner();}
        public void Close()=>Interlocked.Exchange(ref closed,1);
        public CaseAccessException Denied(string capability,string destination,string mode,string code)=>session.CleanupDenied(capability,destination,mode,code);
        public string Sql(DbConnection connection,string sql)
        {
            Fence();ArgumentNullException.ThrowIfNull(connection);
            var settings=new DbConnectionStringBuilder{ConnectionString=connection.ConnectionString};
            string Value(string key)=>settings.TryGetValue(key,out var v)?Convert.ToString(v,CultureInfo.InvariantCulture)??"":"";
            var principal=Value("Username");if(principal.Length==0)principal=Value("User ID");
            var actualRoute=$"postgres://{Value("Host")}:{Value("Port")}/{connection.Database}/{principal}";
            if(connection.State!=ConnectionState.Open||CaseAccessSession.Canonical(actualRoute)!=route||!queries.TryGetValue(sql,out var actual))throw Denied("postgres-command",route,"read","ACCESS.CLEANUP.SQL_UNDECLARED");
            var previous=Interlocked.CompareExchange(ref actualConnection,connection,null);
            if(previous is not null&&!ReferenceEquals(previous,connection))throw Denied("postgres-command",route,"read","ACCESS.CLEANUP.OTHER_CONNECTION_FORBIDDEN");
            var bytes=Encoding.UTF8.GetBytes(sql);session.CleanupSqlAuthorized("sha256:"+Convert.ToHexStringLower(SHA256.HashData(bytes))+":"+bytes.Length,actual!=sql);
            return actual;
        }
    }
}
