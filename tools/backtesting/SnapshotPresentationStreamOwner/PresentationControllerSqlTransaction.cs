using System.Data.Common;
using Npgsql;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotPresentationStreamOwner;
internal sealed class PresentationControllerSqlTransaction(NpgsqlConnection connection,NpgsqlTransaction transaction,int seconds,Action fence):IEnlistedPostgresTransaction
{
 NpgsqlCommand Command(string sql,object?[] values){fence();var command=new NpgsqlCommand(sql,connection,transaction){CommandTimeout=seconds};foreach(var value in values)command.Parameters.Add(new NpgsqlParameter{Value=value??DBNull.Value});return command;}
 public async Task<int> ExecuteAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null){token.ThrowIfCancellationRequested();await using var command=Command(sql,values);var count=await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);fence();token.ThrowIfCancellationRequested();return count;}
 public async Task<object?> ScalarAsync(string sql,object?[] values,CancellationToken token,PostgresQueryTimeout? timeout=null){token.ThrowIfCancellationRequested();await using var command=Command(sql,values);var value=await command.ExecuteScalarAsync(token).ConfigureAwait(false);fence();token.ThrowIfCancellationRequested();return value is DBNull?null:value;}
 public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] values,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null){token.ThrowIfCancellationRequested();await using var command=Command(sql,values);await using var rows=await command.ExecuteReaderAsync(token).ConfigureAwait(false);var result=new List<T>();while(await rows.ReadAsync(token).ConfigureAwait(false)){if(result.Count>=2)throw new InvalidDataException("PRESENTATION.CONTROLLER.SQL_EXACT_ROW_BOUND");result.Add(map(rows));}fence();token.ThrowIfCancellationRequested();return result;}
}
