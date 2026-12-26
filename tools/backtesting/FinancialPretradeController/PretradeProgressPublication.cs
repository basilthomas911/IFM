using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.FinancialPretradeController;
public sealed record PretradeProgressRevisionFile(long Revision,string Path);
/// <summary>Immutable bounded progress messages. A reader holding an earlier revision cannot block a later publication.</summary>
public static class PretradeProgressPublication
{
 public const int MaximumDeclaredPrefixRecords=4096;
 const string Prefix="pretrade-source-progress-";
 static string Name(long revision)=>Prefix+revision.ToString("D20",CultureInfo.InvariantCulture)+".json";
 public static void Publish(string protocolRoot,PretradeSourceProgress value)
 {
  if(value.Progress.Revision<1)throw new InvalidDataException("PRETRADE.PROGRESS.REVISION_REQUIRED");
  var bytes=JsonSerializer.SerializeToUtf8Bytes(value,WorkerV2Files.Json);if(bytes.Length is <2 or >16384)throw new InvalidDataException("PRETRADE.PROGRESS.BOUND");
  var target=WorkerV2Files.Within(protocolRoot,System.IO.Path.Combine(protocolRoot,Name(value.Progress.Revision)));WorkerV2Files.WriteImmutableBytes(target,bytes);
 }
 public static PretradeProgressRevisionFile? Latest(string protocolRoot,int maximumRecords)
 {
  if(maximumRecords is <1 or >MaximumDeclaredPrefixRecords)throw new InvalidDataException("PRETRADE.PROGRESS.DECLARED_RECORD_BOUND");
  PretradeProgressRevisionFile? latest=null;var count=0;
  foreach(var path in Directory.EnumerateFiles(protocolRoot,Prefix+"*.json",SearchOption.TopDirectoryOnly))
  {
   if(++count>maximumRecords)throw new InvalidDataException("PRETRADE.PROGRESS.RECORD_BOUND");var name=System.IO.Path.GetFileName(path);var number=name.AsSpan(Prefix.Length,name.Length-Prefix.Length-5);
   if(number.Length!=20||!long.TryParse(number,NumberStyles.None,CultureInfo.InvariantCulture,out var revision)||revision<1||name!=Name(revision))throw new InvalidDataException("PRETRADE.PROGRESS.REVISION_FILENAME");
   WorkerV2Files.RequireSafePath(path);if(latest is null||revision>latest.Revision)latest=new(revision,path);
  }
  return latest;
 }
 public static int PrefixRecordBound(WorkerPinnedFile childInput)
 {
  WorkerV2Files.Verify(childInput);var input=WorkerV2Files.ReadJson<JsonElement>(childInput.Path,1048576);if(input.GetProperty("Version").GetInt32()!=1||input.GetProperty("Contract").GetString()!="FinancialPretradeChild.v1")throw new InvalidDataException("PRETRADE.PROGRESS.ORIGINAL_INPUT_REQUIRED");
  var startup=input.GetProperty("StartupInput").Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)??throw new InvalidDataException("PRETRADE.PROGRESS.STARTUP_INPUT_REQUIRED");WorkerV2Files.Verify(startup);var value=WorkerV2Files.ReadJson<JsonElement>(startup.Path,33554432).GetProperty("PrefixLastRawOrdinal").GetInt64();
  if(value is <1 or >MaximumDeclaredPrefixRecords)throw new InvalidDataException("PRETRADE.PROGRESS.DECLARED_RECORD_BOUND");return checked((int)value);
 }
}
