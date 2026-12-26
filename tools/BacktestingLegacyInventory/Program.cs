using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
if(args.Length!=3||args[0] is not("inspect" or "export-copy" or "merge" or "requalify")){Console.Error.WriteLine("inspect <legacy state root> <new report> OR export-copy <private copied-database access config> <new report> OR requalify <immutable raw SQL report> <new report> OR merge <pinned union config> <new report>");return 2;}
var output=Path.GetFullPath(args[2]);if(File.Exists(output))throw new InvalidOperationException("An immutable report already exists.");
JsonObject report;
if(args[0]=="inspect")report=LegacyOperationArtifactInventory.Inspect(args[1]);
else if(args[0]=="requalify")report=LegacyControlSnapshotOfflineQualification.Qualify(await File.ReadAllBytesAsync(args[1]));
else if(args[0]=="merge")
{
    var config=JsonNode.Parse(await File.ReadAllBytesAsync(args[1]))!;
    if(config["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyInventoryUnionInputs.v1")throw new InvalidDataException("Pinned union configuration required.");
    byte[] ReadPinned(string name){var pin=config[name]!;var path=pin["path"]!.GetValue<string>();for(var entry=new FileInfo(Path.GetFullPath(path)) as FileSystemInfo;entry is not null;entry=entry is FileInfo file?file.Directory:((DirectoryInfo)entry).Parent)if((entry.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Union input link forbidden.");var bytes=File.ReadAllBytes(path);if(bytes.Length>134217728||bytes.LongLength!=pin["bytes"]!.GetValue<long>()||Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin["sha256"]!.GetValue<string>())throw new InvalidDataException("Union input changed.");return bytes;}
    report=LegacyControlInventoryUnion.Build(ReadPinned("databaseExport"),ReadPinned("frozenArtifactInventory"),ReadPinned("writerFence"),config["trustedWriterFenceSha256"]!.GetValue<string>(),config["legacyNamespace"]!.GetValue<string>(),config["exportRevision"]!.GetValue<string>());
}
else
{
    var access=JsonNode.Parse(await File.ReadAllBytesAsync(args[1]))!;
    if(access["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyDatabaseCopyAccess.v1")throw new InvalidDataException("Copy-only access configuration required.");
    var proofBytes=await File.ReadAllBytesAsync(access["snapshotManifestPath"]!.GetValue<string>());
    if(Convert.ToHexStringLower(SHA256.HashData(proofBytes))!=access["snapshotManifestSha256"]!.GetValue<string>())throw new InvalidDataException("Snapshot proof changed.");
    var proof=JsonNode.Parse(proofBytes)!;if(proof["schema"]?.GetValue<string>()!="IFM.Backtesting.CanonicalReadOnlyLegacyPostgresVolumeSnapshot.v2"||proof["sourceFileMode"]?.GetValue<string>()!="rb"||proof["allRegularFilesCopied"]?.GetValue<bool>()!=true||proof["sourceIdentityUnchanged"]?.GetValue<bool>()!=true||proof["servicesStarted"]?.GetValue<bool>()!=false||proof["copyReadbackValidated"]?.GetValue<bool>()!=true||proof["freshCorrectedSourceRosterValidated"]?.GetValue<bool>()!=true)throw new InvalidDataException("Qualified canonical corrected read-only full source copy required.");
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));
    report=await LegacyControlReadOnlyDatabaseExport.ExportAsync(access["connectionString"]!.GetValue<string>(),access["expectedInfrastructureInstance"]!.GetValue<string>(),deadline.Token,access["expectedDataDirectory"]!.GetValue<string>(),access["expectedSystemIdentifier"]!.GetValue<string>());
    report["sourceSnapshotManifestSha256"]=access["snapshotManifestSha256"]!.DeepClone();report["copiedDataDirectory"]=access["expectedDataDirectory"]!.DeepClone();
}
Directory.CreateDirectory(Path.GetDirectoryName(output)!);await using(var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(file,report,new JsonSerializerOptions{WriteIndented=true});await file.FlushAsync();file.Flush(true);}
Console.WriteLine(args[0]=="inspect"?$"Read-only frozen operations: {report["frozenOperationCount"]}; normal fingerprints verified: {report["actualNormalFingerprintsVerified"]}; accepted catalog complete: false.":args[0]=="merge"?$"Offline original-input union: {report["acceptedOperationCount"]} original receipts; {report["reservedOperationCount"]} reserved IDs; {report["closureUnknownCount"]} financial closures unknown.":$"Actual copied database read-only export: {report["rowCount"]} rows; no writer-fence or closure inference.");return 0;
