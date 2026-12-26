using Npgsql;
using System.Data.Common;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace TomasAI.IFM.Framework.Storage.Postgres;
public static class PostgresAccessRoute {
 sealed record TransactionRoute(string Route);
 static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NpgsqlTransaction,TransactionRoute> Transactions=new();
 public static string Of(NpgsqlTransaction t){if(!NormalEffectAccess.Active)return "postgres://inactive";if(Transactions.TryGetValue(t,out var prior))return prior.Route;var route=Of(t.Connection);Transactions.GetValue(t,_=>new(route));return route;}
 public static string Of(DbConnection? c)=>!NormalEffectAccess.Active?"postgres://inactive":c is null?throw new CaseAccessException("ACCESS.POSTGRES.MISSING_CONNECTION_IDENTITY"):Of(c.ConnectionString);
 public static string Of(string text){if(!NormalEffectAccess.Active)return "postgres://inactive";var b=new NpgsqlConnectionStringBuilder(text);if(string.IsNullOrEmpty(b.Username))b=new(PostgresObjectDataRepositoryConnection.ResolveHostConnectionString(text));return $"postgres://{b.Host}:{b.Port}/{b.Database}/{b.Username}";}
}
