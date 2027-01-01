using System.Text;

internal sealed partial class BacktestingResidentFinancialResources
{
 internal static string AppendNatsAccount(string original,string principal,string password)
 {
  var end=original.LastIndexOf('}');
  if(end<0||original[(end+1)..].Trim().Length!=0||!original.Contains("accounts",StringComparison.Ordinal)||
   principal.Length!=40||!principal.StartsWith("ifm_ram_",StringComparison.Ordinal)||!Guid.TryParseExact(principal[8..],"N",out _)||
   password.Length!=64||!password.All(char.IsAsciiHexDigitLower)||original.Contains(principal,StringComparison.Ordinal))
   throw new InvalidDataException("BACKTEST.RESOURCES.FRESH_NATS_ACCOUNT_REQUIRED");
  var entry=$"\n{principal} {{\n jetstream: enabled\n users: [ {{ user: \"{principal}\", password: \"{password}\" }} ]\n}}\n";
  return original.Insert(end,entry);
 }
 static void WritePrivateText(string path,string content)
 {using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);stream.Write(Encoding.UTF8.GetBytes(content));stream.Flush(true);}
}
