namespace TomasAI.IFM.Application.Backtesting.CaseResources;
/// <summary>Explicit isolated source-retirement archive policy. Custom full archive, gzip level1;
/// byte hash and normal complete restore/decode/canary verification remain mandatory.</summary>
public static class CaseDumpCompressionPolicy
{
 public const string CompressionArgument="--compress=gzip:1";
 public static string[] Arguments(string principal,string database)=>["--format=custom",CompressionArgument,"--no-owner","--no-privileges","--host=127.0.0.1","--port=15432","--username="+principal,"--dbname="+database];
}
