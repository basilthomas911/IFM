using System.Reflection;
using TomasAI.IFM.Application.Storage.SecuritiesDb.Schema;
namespace Ifm.SnapshotPresentationStreamOwner;
/// <summary>Exact normal owner DDL subset; no new column/flag/readiness semantics.</summary>
public static class PresentationRecordedMetadataSchema
{
 public static string[] ReadNormalStatements()
 {
  var all=(string?)typeof(SecuritiesSchemaSql).GetField("Create",BindingFlags.Static|BindingFlags.NonPublic)?.GetRawConstantValue()??throw new InvalidDataException("PRESENTATION.METADATA.NORMAL_SCHEMA_OWNER_REQUIRED");
  string[] prefixes=["CREATE SCHEMA IF NOT EXISTS securities","CREATE TABLE IF NOT EXISTS securities.futures_contract (","CREATE TABLE IF NOT EXISTS securities.futures_contract_by_symbol (","CREATE INDEX IF NOT EXISTS futures_contract_ordered ","CREATE INDEX IF NOT EXISTS futures_contract_by_symbol_ordered ","ALTER TABLE securities.futures_contract ADD COLUMN IF NOT EXISTS referencePayload ","ALTER TABLE securities.futures_contract_by_symbol ADD COLUMN IF NOT EXISTS referencePayload "];
  var statements=all.Split(';',StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Trim()).Where(s=>prefixes.Any(p=>s.StartsWith(p,StringComparison.Ordinal))).ToArray();
  if(statements.Length!=7||prefixes.Any(p=>statements.Count(s=>s.StartsWith(p,StringComparison.Ordinal))!=1))throw new InvalidDataException("PRESENTATION.METADATA.EXACT_TWO_NORMAL_SCHEMA_PROJECTIONS_REQUIRED");return statements;
 }
}
