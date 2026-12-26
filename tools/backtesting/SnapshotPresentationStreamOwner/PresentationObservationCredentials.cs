using Npgsql;
namespace Ifm.SnapshotPresentationStreamOwner;
/// <summary>Controller-only independent observer. Never used by the normal query child.</summary>
public static class PresentationObservationCredentials
{
 public static NpgsqlConnectionStringBuilder Create(string database,string runtimePrincipal,string administrator,string password,int seconds)
 {
  if(!database.StartsWith("ifm_backtest_",StringComparison.Ordinal)||database.Length>63||!database.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')||string.IsNullOrWhiteSpace(administrator)||administrator==runtimePrincipal||password.Length is <1 or >128||seconds is <1 or >300)throw new InvalidDataException("PRESENTATION.OBSERVER.EXACT_ADMIN_SCOPE_REQUIRED");
  return new(){Host="127.0.0.1",Port=15432,Database=database,Username=administrator,Password=password,Pooling=false,Timeout=5,CommandTimeout=seconds,Options="-c default_transaction_read_only=on"};
 }
}
