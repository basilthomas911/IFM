using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
public sealed record NativeJournalProbeFile(string Path,long Length,string Sha256);
public sealed record NativeJournalProbeAdmission(string Schema,bool Admitted,NativeJournalProbeFile ProbeAssembly,NativeJournalProbeFile SourceQualification,NativeJournalProbeFile[] Pins,long MaximumPrivateBytes,int MaximumProbeMilliseconds,int MaximumControllerMilliseconds,NativeJournalProbeFile NativeInvocation,NativeJournalProbeFile Calibration,NativeJournalProbeFile NormalComponentProfile,NativeJournalProbeFile NatsExecutable,NativeJournalProbeFile ConsoleSignal,NativeJournalProbeFile[] ConsoleDependencies)
{
 public static NativeJournalProbeAdmission Read(string path,string hash)
 {
  WorkerBridgeFiles.RequireNoLinks(path);var info=new FileInfo(path);if(info.Length is <1 or >1048576)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.ADMISSION_BYTES");var bytes=File.ReadAllBytes(path);if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=hash)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.ADMISSION_PIN");var value=JsonSerializer.Deserialize<NativeJournalProbeAdmission>(bytes)??throw new InvalidDataException("NATIVE_JOURNAL_PROBE.ADMISSION_MISSING");value.Validate();return value;
 }
 public void Validate()
 {
  if(Schema!="IFM.SP16.NativeJournalRootAdmission.v1"||ConsoleDependencies is null||ConsoleDependencies.Length is <1 or >16||Pins is null||Pins.Length is <1 or >4096||MaximumPrivateBytes is <67108864 or >4294967296||MaximumProbeMilliseconds is <30000 or >240000||MaximumControllerMilliseconds is <60000 or >300000)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.EXPLICIT_LIMITS_OR_SCHEMA");
  foreach(var pin in Pins.Append(ProbeAssembly).Append(SourceQualification).Append(NativeInvocation).Append(Calibration).Append(NormalComponentProfile).Append(NatsExecutable).Append(ConsoleSignal).Concat(ConsoleDependencies))if(pin is null||!System.IO.Path.IsPathFullyQualified(pin.Path)||pin.Length is <1 or >268435456||!WorkerBridgeFiles.IsHash(pin.Sha256))throw new InvalidDataException("NATIVE_JOURNAL_PROBE.FILE_PIN_SHAPE");
  if(Pins.GroupBy(p=>System.IO.Path.GetFullPath(p.Path),StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()!=1))throw new InvalidDataException("NATIVE_JOURNAL_PROBE.DUPLICATE_PIN");
  if(Pins.Sum(p=>p.Length)>1073741824||Pins.Append(ProbeAssembly).Append(SourceQualification).Append(NativeInvocation).Append(Calibration).Append(NormalComponentProfile).Append(NatsExecutable).Append(ConsoleSignal).Concat(ConsoleDependencies).GroupBy(p=>System.IO.Path.GetFullPath(p.Path),StringComparer.OrdinalIgnoreCase).Any(g=>g.Select(p=>(p.Length,p.Sha256)).Distinct().Count()!=1))throw new InvalidDataException("NATIVE_JOURNAL_PROBE.CONFLICTING_OR_AGGREGATE_PIN");
 }
 public IDisposable HoldPins()
 {
  Validate();var held=new List<FileStream>();try{foreach(var pin in Pins.Append(ProbeAssembly).Append(SourceQualification).Append(NativeInvocation).Append(Calibration).Append(NormalComponentProfile).Append(NatsExecutable).Append(ConsoleSignal).Concat(ConsoleDependencies).DistinctBy(p=>p.Path,StringComparer.OrdinalIgnoreCase)){WorkerBridgeFiles.RequireNoLinks(pin.Path);var input=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);held.Add(input);if(input.Length!=pin.Length||Convert.ToHexStringLower(SHA256.HashData(input))!=pin.Sha256)throw new InvalidDataException("NATIVE_JOURNAL_PROBE.FILE_CONTENT_CHANGED");}return new Leases(held);}catch{foreach(var file in held)file.Dispose();throw;}
 }
 sealed class Leases(List<FileStream> files):IDisposable{public void Dispose(){foreach(var file in files)file.Dispose();files.Clear();}}
}
static class InterlockedExtensions
{
 public static void Max(ref long target,long value){long seen;while(value>(seen=Interlocked.Read(ref target))&&Interlocked.CompareExchange(ref target,value,seen)!=seen){}}
 public static void Max(ref int target,int value){int seen;while(value>(seen=Volatile.Read(ref target))&&Interlocked.CompareExchange(ref target,value,seen)!=seen){}}
}
