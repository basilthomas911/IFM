using System.Text.Json;
namespace Ifm.SnapshotPresentationStreamOwner;
internal static class PresentationRecordedReferenceSchema
{
 internal static readonly string[] ContractColumns=["contractid","description","symbol","localsymbol","securitytype","currency","exchange","multiplier","lasttradedate","ontherun","rollover","referencepayload"];
 internal static readonly string[] SymbolColumns=["symbol","rollover","ontherun","lasttradedate","contractid","description","localsymbol","securitytype","currency","exchange","multiplier","referencepayload"];
 internal static bool RequireExact(string columnsJson,string constraintsJson,bool required)
 {
  using var c=JsonDocument.Parse(columnsJson);using var k=JsonDocument.Parse(constraintsJson);var any=false;var present=0;
  foreach(var(name,names,key)in new[]{("futures_contract",ContractColumns,"PRIMARY KEY (contractid, symbol, lasttradedate)"),("futures_contract_by_symbol",SymbolColumns,"PRIMARY KEY (symbol, rollover, ontherun, lasttradedate, contractid)")})
  {
   var columns=c.RootElement.EnumerateArray().Where(x=>x.GetProperty("table_schema").GetString()=="securities"&&x.GetProperty("table_name").GetString()==name).ToArray();var constraints=k.RootElement.EnumerateArray().Where(x=>x.GetProperty("schema_name").GetString()=="securities"&&x.GetProperty("table_name").GetString()==name).ToArray();
   if(columns.Length==0){if(required||constraints.Length!=0||any)return false;continue;}any=true;present++;if(columns.Length!=names.Length||constraints.Length!=1||constraints[0].GetProperty("definition").GetString()!=key)return false;
   for(var i=0;i<names.Length;i++){var row=columns[i];var field=names[i];var type=field=="referencepayload"?"bytea":field=="lasttradedate"?"date":field is"ontherun"or"rollover"?"bool":"text";var data=type=="bool"?"boolean":type;var primary=name=="futures_contract"?field is"contractid"or"symbol"or"lasttradedate":field is"symbol"or"rollover"or"ontherun"or"lasttradedate"or"contractid";
    if(row.GetProperty("column_name").GetString()!=field||row.GetProperty("ordinal_position").GetInt32()!=i+1||row.GetProperty("data_type").GetString()!=data||row.GetProperty("udt_schema").GetString()!="pg_catalog"||row.GetProperty("udt_name").GetString()!=type||row.GetProperty("is_nullable").GetString()!=(primary?"NO":"YES")||row.GetProperty("column_default").ValueKind!=JsonValueKind.Null||row.GetProperty("is_identity").GetString()!="NO"||row.GetProperty("identity_generation").ValueKind!=JsonValueKind.Null)return false;
   }
  }
  return present is 0 or 2;
 }
}
