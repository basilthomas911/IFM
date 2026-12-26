using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;

var repo=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));
var allowed=Path.Combine(repo,".artifacts","w13")+Path.DirectorySeparatorChar;
if(args.Length==3&&args[0]=="extract")
{
    var destination=Path.GetFullPath(args[2]);
    if(!destination.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||File.Exists(destination)||Directory.Exists(destination))throw new ArgumentException("New owned inventory output required.");
    for(var at=destination;!string.IsNullOrEmpty(at);at=Path.GetDirectoryName(at))if((File.Exists(at)||Directory.Exists(at))&&(File.GetAttributes(at)&FileAttributes.ReparsePoint)!=0)throw new ArgumentException("Linked inventory output rejected.");
    var union=JsonNode.Parse(await File.ReadAllBytesAsync(args[1]))!.AsObject();
    if(union["schema"]?.GetValue<string>()!="IFM.Backtesting.LegacyControlInventoryUnion.v1")throw new InvalidDataException("Actual union wrapper required.");
    var serialized=System.Text.Encoding.UTF8.GetBytes(union["inventory"]!.ToJsonString());
    var hash=Convert.ToHexStringLower(SHA256.HashData(serialized));
    if(hash!=union["inventorySha256"]?.GetValue<string>())throw new InvalidDataException("Compact inventory identity changed during extraction.");
    _=LegacyControlInventory.Parse(serialized,new FrozenLegacyControlDecoder());
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);await using var file=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
    await file.WriteAsync(serialized);await file.FlushAsync();file.Flush(true);Console.WriteLine($"Extracted exact canonical inventory SHA256 {hash}.");return;
}
if(args.Length!=4)throw new ArgumentException("<actual-inventory.json> <sha256> <new-owned-namespace> <new-report.json> OR extract <actual-union.json> <new-owned-inventory.json>");
var ns=Path.GetFullPath(args[2]);var output=Path.GetFullPath(args[3]);
foreach(var path in new[]{ns,output})
{
    if(!path.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Directory.Exists(path)||File.Exists(path))throw new ArgumentException("New isolated W13 namespace/report required.");
    for(var at=path;!string.IsNullOrEmpty(at);at=Path.GetDirectoryName(at))
        if((File.Exists(at)||Directory.Exists(at))&&(File.GetAttributes(at)&FileAttributes.ReparsePoint)!=0)throw new ArgumentException("Linked qualification paths rejected.");
}
var bytes=await File.ReadAllBytesAsync(args[0]);var sourceSha=Convert.ToHexStringLower(SHA256.HashData(bytes));
if(sourceSha!=args[1])throw new InvalidDataException("Actual inventory pin changed.");
var inventory=LegacyControlInventory.Parse(bytes,new FrozenLegacyControlDecoder());
if(!inventory.Complete)throw new InvalidDataException("Actual complete source inventory required; this probe cannot qualify fixture completeness.");
var store=VersionedControlStore.Open(ns,inventory);using(var lease=store.AcquireOwner(Guid.NewGuid(),0))
{
    var exact=0;var conflicts=0;var reserved=0;
    foreach(var row in inventory.Operations)
    {
        var reply=store.FindOperation(row.Receipt.OperationId,row.Receipt.FingerprintAlgorithm,row.Receipt.RequestSha256);
        if(reply?.ReplyJson!=row.Receipt.ReplyJson)throw new InvalidDataException("An original legacy receipt changed.");exact++;
        var changed=row.Receipt.RequestSha256==new string('f',64)?new string('e',64):new string('f',64);
        try{_=store.FindOperation(row.Receipt.OperationId,row.Receipt.FingerprintAlgorithm,changed);throw new InvalidDataException("Changed old input did not conflict.");}
        catch(ControlStoreException error)when(error.Code=="CONTROL.OPERATION.CONFLICT"){conflicts++;}
    }
    foreach(var row in inventory.ReservedOperations)
    {
        try{_=store.FindOperation(row.OperationId,"IFM.Backtesting.Input.v1",new string('a',64));throw new InvalidDataException("Reserved old identifier appeared new.");}
        catch(ControlStoreException error)when(error.Code=="CONTROL.LEGACY.RESERVED_OPERATION_UNSUPPORTED"){reserved++;}
    }
    var blocked=false;try{store.RequireFreshStartAllowed();}catch(ControlStoreException error)when(error.Code=="CONTROL.LEGACY.UNRESOLVED_OWNERSHIP_OR_OBLIGATION"){blocked=true;}
    if(blocked!=inventory.HasUnresolvedObligations)throw new InvalidDataException("Actual closure gate mismatch.");
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    await using var report=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
    await JsonSerializer.SerializeAsync(report,new{Version=1,Scope="Actual deployed legacy catalog in a new isolated version-two administrative namespace; no IFM startup",InventorySha256=sourceSha,
        OriginalReceiptsReturnedByteExactly=exact,ChangedOldInputsConflicted=conflicts,OldReservedIdsRejected=reserved,SourcePreparationCalls=0,
        OriginalStoreOrFinancialWrites=false,NewTradingStartBlocked=blocked,TrustedDispositionResolutions=0,NormalApplicationStarted=false,FullLifecycleExecuted=false,
        RetainedQualificationNamespace=ns,Passed=true},new JsonSerializerOptions{WriteIndented=true});await report.FlushAsync();report.Flush(true);
    Console.WriteLine($"Actual legacy compatibility verified: {exact} exact replies, {conflicts} conflicts, {reserved} reserved IDs; fresh start blocked: {blocked}.");
}
