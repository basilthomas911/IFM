namespace Ifm.SnapshotDumpStageProbe;
public sealed record DumpFilePin(string Path,long Length,string Sha256);
public sealed record DumpProcessIdentity(int ProcessId,long StartedUtcTicks,string ExecutablePath);
public sealed record DumpDiagnosticRequest(string Schema,string OwnedCloneRoot,string CloneDataDirectory,string OriginalDataDirectory,string OutputDirectory,string AdministratorSecretFile,string Administrator,string Database,string ExpectedSystemIdentifier,string ExpectedDatabaseMarker,DumpProcessIdentity Postgres,DumpFilePin PgDump,DumpFilePin OriginalCopyReceipt);
public sealed record DumpDiagnosticAdmission(string Schema,bool Admitted,string RequestSha256,DumpFilePin[] Pins,bool DiagnosticOnly,int PerModeDeadlineSeconds,bool FinancialExecutionAllowed);
public static class DumpDiagnosticGuards
{
 public static void Require(DumpDiagnosticRequest q,DumpDiagnosticAdmission a,string requestHash)
 {
  if(q.Schema!="IFM.SP16.ReadOnlyCloneDumpDiagnosticRequest.v1"||a.Schema!="IFM.SP16.ReadOnlyCloneDumpDiagnosticAdmission.v1"||!a.Admitted||!a.DiagnosticOnly||a.FinancialExecutionAllowed||a.PerModeDeadlineSeconds!=30||a.RequestSha256!=requestHash||!Hash(requestHash)||a.Pins.Length is <4 or >4096||a.Pins.Sum(p=>p.Length)>1073741824)throw new InvalidDataException("DUMP.DIAGNOSTIC.ADMISSION_OR_EXACT_LIMITS");
  foreach(var p in a.Pins.Append(q.PgDump).Append(q.OriginalCopyReceipt))if(!Path.IsPathFullyQualified(p.Path)||p.Length is <1 or >268435456||!Hash(p.Sha256))throw new InvalidDataException("DUMP.DIAGNOSTIC.PIN_SHAPE");
  if(a.Pins.GroupBy(p=>Path.GetFullPath(p.Path),StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()!=1)||!a.Pins.Contains(q.PgDump)||!a.Pins.Contains(q.OriginalCopyReceipt)||!a.Pins.Any(p=>Path.GetFullPath(p.Path)==Path.GetFullPath(q.Postgres.ExecutablePath)))throw new InvalidDataException("DUMP.DIAGNOSTIC.MISSING_OWNER_PINS");
  if(Path.GetFullPath(q.CloneDataDirectory)==Path.GetFullPath(q.OriginalDataDirectory)||!Path.GetFullPath(q.CloneDataDirectory).StartsWith(Path.GetFullPath(q.OwnedCloneRoot)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!Path.GetFullPath(q.OutputDirectory).StartsWith(Path.GetFullPath(q.OwnedCloneRoot)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||q.Postgres.ProcessId<=0||q.Postgres.StartedUtcTicks<=0||q.Database.Length is <1 or >63||q.Administrator.Length is <1 or >63||q.ExpectedSystemIdentifier.Length is <1 or >32||q.ExpectedDatabaseMarker.Length is <1 or >8192)throw new InvalidDataException("DUMP.DIAGNOSTIC.OWNED_DISTINCT_CLONE_REQUIRED");
 }
 static bool Hash(string h)=>h.Length==64&&h.All(char.IsAsciiHexDigitLower);
}

public sealed class DumpPinnedLeases(List<FileStream> held):IDisposable{public void Dispose(){foreach(var f in held)f.Dispose();}}
