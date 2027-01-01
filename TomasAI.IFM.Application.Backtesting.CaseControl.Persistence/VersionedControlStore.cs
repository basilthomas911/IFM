using System.Text.Json;
using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
/// <summary>Separate versioned control namespace. No database, source preparation, worker launch or financial-state access.</summary>
public sealed partial class VersionedControlStore
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,object> Gates=new(StringComparer.OrdinalIgnoreCase);
    const int MaxBytes=16777216;readonly string root;LegacyControlInventory inventory;
    System.Diagnostics.Stopwatch? mutationDeadline;
    readonly Action<ControlStoreCrashPoint>? crash;
    VersionedControlStore(string root,LegacyControlInventory inventory,Action<ControlStoreCrashPoint>? crash)=>(this.root,this.inventory,this.crash)=(root,inventory,crash);
    public static VersionedControlStore Open(string namespaceRoot,LegacyControlInventory inventory,Action<ControlStoreCrashPoint>? crashInjection=null)
    {
        ArgumentNullException.ThrowIfNull(inventory);var root=Path.GetFullPath(namespaceRoot);Directory.CreateDirectory(root);RejectLinks(root);
        Directory.CreateDirectory(Path.Combine(root,"snapshots"));RejectLinks(Path.Combine(root,"snapshots"));
        Directory.CreateDirectory(Path.Combine(root,"inventories"));RejectLinks(Path.Combine(root,"inventories"));
        var store=new VersionedControlStore(root,inventory,crashInjection);
        using var guard=store.Lock();
        if(!File.Exists(Path.Combine(root,"head.json")))
        {
            if(Directory.EnumerateFiles(root).Any(path=>Path.GetFileName(path) is not("mutation.lock" or "owner.lock"))||Directory.EnumerateFiles(Path.Combine(root,"snapshots")).Any()||Directory.EnumerateFiles(Path.Combine(root,"inventories")).Any())throw new ControlStoreException("CONTROL.STORE.HEAD_MISSING");
            store.WriteInventory(inventory);store.Write(new Envelope(2,0,0,Guid.Empty,"{}",[],inventory.Sha256,inventory.AdmissionPolicySha256,null));
        }
        var current=store.ReadEnvelope();if(current.LegacyInventorySha256!=inventory.Sha256)throw new ControlStoreException("CONTROL.LEGACY.INVENTORY_PIN_MISMATCH");
        return store;
    }
    public StoredControlSnapshot Read(){using var guard=Lock();return Snapshot(ReadEnvelope());}
    /// <summary>One atomic authoritative read and live-owner check; all existing byte/hash/schema validation is retained.</summary>
    public StoredControlSnapshot ReadCurrent(ControlStoreOwnerLease owner)
    {
        var began=System.Diagnostics.Stopwatch.GetTimestamp();Interlocked.Increment(ref currentReadAttempts);var successful=false;
        try{using var guard=Lock();if(!ReferenceEquals(owner.Store,this)||!owner.Active)throw new ControlStoreException("CONTROL.OWNER.FENCED");var state=ReadEnvelope(retainVerifiedFiles:true,measureCurrentRead:true);RequireOwner(owner,state);successful=true;return Snapshot(state);}
        finally{ObserveCurrentRead(began,successful);}
    }

    public StoredOperationReceipt? FindOperation(Guid operationId,string fingerprintAlgorithm,string requestSha256)
    {
        if(operationId==Guid.Empty||!StoreHash.Valid(requestSha256))throw new ControlStoreException("CONTROL.STORE.REQUEST_INVALID");
        using var guard=Lock();var state=ReadEnvelope();
        var receipt=state.Operations.SingleOrDefault(r=>r.OperationId==operationId)??inventory.Operations.SingleOrDefault(r=>r.Receipt.OperationId==operationId)?.Receipt;
        if(receipt is not null)
        {
            if(receipt.FingerprintAlgorithm!=fingerprintAlgorithm||receipt.RequestSha256!=requestSha256)throw new ControlStoreException("CONTROL.OPERATION.CONFLICT");
            return receipt;
        }
        if(inventory.ReservedOperations.Any(row=>row.OperationId==operationId))throw new ControlStoreException("CONTROL.LEGACY.RESERVED_OPERATION_UNSUPPORTED");
        if(!inventory.Complete)throw new ControlStoreException("CONTROL.LEGACY.COVERAGE_INCOMPLETE");
        return null;
    }
    public void RequireFreshStartAllowed()
    {
        using var guard=Lock();_=ReadEnvelope();
        if(!inventory.Complete)throw new ControlStoreException("CONTROL.LEGACY.COVERAGE_INCOMPLETE");
        if(inventory.HasUnresolvedObligations)throw new ControlStoreException("CONTROL.LEGACY.UNRESOLVED_OWNERSHIP_OR_OBLIGATION");
    }
    public ControlStoreOwnerLease AcquireOwner(Guid controllerId,long expectedEpoch)
    {
        if(controllerId==Guid.Empty)throw new ControlStoreException("CONTROL.OWNER.IDENTITY_INVALID");
        var pathProof=OwnerPathProof.TryAcquire(root);
        try{RejectWritePath(Path.Combine(root,"owner.lock"));}catch{pathProof?.Dispose();throw;}
        FileStream lease;try{lease=new FileStream(Path.Combine(root,"owner.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException){pathProof?.Dispose();throw new ControlStoreException("CONTROL.OWNER.UNAVAILABLE");}catch{pathProof?.Dispose();throw;}
        try
        {
            using var guard=Lock();var state=ReadEnvelope();if(state.Epoch!=expectedEpoch)throw new ControlStoreException("CONTROL.OWNER.STALE_EPOCH");
            var next=state with{Revision=checked(state.Revision+1),Epoch=checked(state.Epoch+1),ControllerId=controllerId};Write(next);
            ownerPathProof=pathProof;pathProof=null;return new(this,lease,next.Epoch,controllerId);
        }
        catch{lease.Dispose();pathProof?.Dispose();throw;}
    }
    public void RequireCurrent(ControlStoreOwnerLease owner){using var guard=Lock();if(!ReferenceEquals(owner.Store,this)||!owner.Active)throw new ControlStoreException("CONTROL.OWNER.FENCED");RequireOwner(owner,ReadEnvelope(retainVerifiedFiles:true));}
    public StoredControlSnapshot Commit(ControlStoreOwnerLease owner,long expectedRevision,JsonObject nextState,StoredOperationReceipt? receipt=null)
    {
        ArgumentNullException.ThrowIfNull(nextState);var stateJson=nextState.ToJsonString();if(stateJson.Length>1048576)throw new ControlStoreException("CONTROL.STORE.STATE_BOUND");receipt?.Validate();
        using var guard=Lock();var current=ReadEnvelope();RequireOwner(owner,current);if(current.Revision!=expectedRevision)throw new ControlStoreException("CONTROL.STORE.STALE_REVISION");
        var operations=current.Operations.ToList();
        if(receipt is not null)
        {
            if(inventory.Operations.Any(row=>row.Receipt.OperationId==receipt.OperationId)||inventory.ReservedOperations.Any(row=>row.OperationId==receipt.OperationId)||operations.Any(row=>row.OperationId==receipt.OperationId))throw new ControlStoreException("CONTROL.OPERATION.ALREADY_RECORDED");
            if(!inventory.Complete)throw new ControlStoreException("CONTROL.LEGACY.COVERAGE_INCOMPLETE");
            if(operations.Count>=10000)throw new ControlStoreException("CONTROL.STORE.OPERATION_BOUND");operations.Add(receipt);
        }
        var next=current with{Revision=checked(current.Revision+1),StateJson=stateJson,Operations=operations.ToArray()};Write(next,()=>RequireOwner(owner,ReadEnvelope()));return Snapshot(next);
    }
    public StoredControlSnapshot UpgradeInventory(ControlStoreOwnerLease owner,long expectedRevision,LegacyControlInventory nextInventory)
    {
        using var guard=Lock();var current=ReadEnvelope();RequireOwner(owner,current);if(current.Revision!=expectedRevision)throw new ControlStoreException("CONTROL.STORE.STALE_REVISION");
        if(inventory.Scope!=nextInventory.Scope||inventory.Operations.Any(old=>!nextInventory.Operations.Any(next=>next.Receipt==old.Receipt&&next.RunId==old.RunId&&next.Generation==old.Generation&&next.OriginalPayloadSha256==old.OriginalPayloadSha256&&next.Stage==old.Stage&&next.PendingObligations.SequenceEqual(old.PendingObligations)&&next.WorkerJoined==old.WorkerJoined&&next.AdmissionClosed==old.AdmissionClosed&&next.MaterialEvidencePreserved==old.MaterialEvidencePreserved)))throw new ControlStoreException("CONTROL.LEGACY.UPGRADE_WOULD_REWRITE_ORIGINALS");
        if(inventory.ReservedOperations.Any(old=>!nextInventory.ReservedOperations.Contains(old)))throw new ControlStoreException("CONTROL.LEGACY.UPGRADE_WOULD_REWRITE_ORIGINALS");
        if(inventory.DispositionResolutions.Any(old=>!nextInventory.DispositionResolutions.Any(next=>next.OperationId==old.OperationId&&next.Sha256==old.Sha256&&next.DescriptorJson==old.DescriptorJson)))throw new ControlStoreException("CONTROL.LEGACY.UPGRADE_WOULD_REWRITE_DISPOSITION");
        if(current.Operations.Any(op=>nextInventory.Operations.Any(old=>old.Receipt.OperationId==op.OperationId)||nextInventory.ReservedOperations.Any(old=>old.OperationId==op.OperationId)))throw new ControlStoreException("CONTROL.LEGACY.OPERATION_COLLISION");
        WriteInventory(nextInventory);crash?.Invoke(ControlStoreCrashPoint.AfterInventoryWrite);
        var next=current with{Revision=checked(current.Revision+1),LegacyInventorySha256=nextInventory.Sha256,LegacyTrustSha256=nextInventory.AdmissionPolicySha256};Write(next,()=>RequireOwner(owner,ReadEnvelope()));inventory=nextInventory;return Snapshot(next);
    }
    void RequireOwner(ControlStoreOwnerLease lease,Envelope state)
    {
        using var measured=MeasureReadStage(ControlReadStage.OwnerValidation);if(!ReferenceEquals(lease.Store,this)||!lease.Active||lease.Epoch!=state.Epoch||lease.ControllerId!=state.ControllerId)throw new ControlStoreException("CONTROL.OWNER.FENCED");
    }
    IDisposable Lock()
    {
        var gate=Gates.GetOrAdd(Path.TrimEndingDirectorySeparator(root),static _=>new object());
        bool acquired;using(MeasureReadStage(ControlReadStage.MutationGateAcquire))acquired=Monitor.TryEnter(gate,TimeSpan.FromSeconds(2));if(!acquired)throw new ControlStoreException("CONTROL.STORE.BUSY");
        try
        {
            var path=Path.Combine(root,"mutation.lock");var deadline=System.Diagnostics.Stopwatch.StartNew();
            while(true)
            {
                using(MeasureReadStage(ControlReadStage.MutationPathValidation))ValidateCurrentMutationLock(path);
                try{FileStream file;using(MeasureReadStage(ControlReadStage.MutationFileOpen))file=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);mutationDeadline=deadline;return new MutationGuard(gate,file,()=>mutationDeadline=null);}
                catch(IOException)when(deadline.Elapsed<TimeSpan.FromSeconds(2)){Thread.Sleep(5);}
                catch(IOException){throw new ControlStoreException("CONTROL.STORE.BUSY");}
            }
        }
        catch{Monitor.Exit(gate);throw;}
    }
    sealed class MutationGuard(object gate,FileStream file,Action release):IDisposable
    {
        public void Dispose(){try{release();file.Dispose();}finally{Monitor.Exit(gate);}}
    }
    void WriteInventory(LegacyControlInventory value)=>WriteImmutable(Path.Combine(root,"inventories",value.Sha256+".json"),value.ReadBytes());
    Envelope ReadEnvelope(bool retainVerifiedFiles=false,bool measureCurrentRead=false)
    {
        // The mutable authoritative head is read and strictly validated on EVERY call.
        // Only verified immutable content behind that exact head may be reused.
        var headPath=Path.Combine(root,"head.json");
        var headBytes=ReadHeadBytes(headPath);Head head;using(MeasureReadStage(ControlReadStage.HeadStrictParse))head=StrictStoreJson.Object(headBytes,["Version","Revision","Sha256"]).Deserialize<Head>(new JsonSerializerOptions{RespectRequiredConstructorParameters=true})??throw new ControlStoreException("CONTROL.STORE.HEAD_INVALID");
        if(head.Version!=2||!StoreHash.Valid(head.Sha256)||head.Revision<0)throw new ControlStoreException("CONTROL.STORE.UNSUPPORTED_VERSION");
        RequireMonotonicObservedHead(head);
        if(heldReadView is {} retained&&retained.Head==head)
        {
            if(retained.State.LegacyInventorySha256!=inventory.Sha256||retained.State.LegacyTrustSha256!=inventory.AdmissionPolicySha256)throw new ControlStoreException("CONTROL.LEGACY.INVENTORY_PIN_MISMATCH");
            Interlocked.Increment(ref immutableReadReuses);return retained.State;
        }
        DropHeldReadView();
        Interlocked.Increment(ref verifiedEnvelopeLoads);if(measureCurrentRead)Interlocked.Increment(ref currentEnvelopeReads);
        FileStream? snapshotHandle=null,inventoryHandle=null;
        try
        {
            var bytes=ReadImmutableHeld(Path.Combine(root,"snapshots",head.Sha256+".json"),out snapshotHandle);
            if(StoreHash.Of(bytes)!=head.Sha256)throw new ControlStoreException("CONTROL.STORE.SNAPSHOT_HASH");
            var state=StrictStoreJson.Object(bytes,["Version","Revision","Epoch","ControllerId","StateJson","Operations","LegacyInventorySha256","LegacyTrustSha256","PreviousSnapshotSha256"]).Deserialize<Envelope>(new JsonSerializerOptions{UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true})??throw new ControlStoreException("CONTROL.STORE.SNAPSHOT_INVALID");
            if(state.Version!=2||state.Revision!=head.Revision||state.Epoch<0||state.Operations.Length>10000||StrictStoreJson.Object(state.StateJson) is not JsonObject||!StoreHash.Valid(state.LegacyInventorySha256))throw new ControlStoreException("CONTROL.STORE.SNAPSHOT_INVALID");
            var source=ReadImmutableHeld(Path.Combine(root,"inventories",state.LegacyInventorySha256+".json"),out inventoryHandle);
            if(StoreHash.Of(source)!=state.LegacyInventorySha256)throw new ControlStoreException("CONTROL.LEGACY.INVENTORY_HASH");
            foreach(var op in state.Operations)op.Validate();
            if(state.Operations.Select(op=>op.OperationId).Distinct().Count()!=state.Operations.Length)throw new ControlStoreException("CONTROL.STORE.DUPLICATE_OPERATION");
            if(state.LegacyInventorySha256!=inventory.Sha256||state.LegacyTrustSha256!=inventory.AdmissionPolicySha256)throw new ControlStoreException("CONTROL.LEGACY.INVENTORY_PIN_MISMATCH");
            // Windows sharing denies mutation/deletion of both held files. Other platforms
            // retain the original full-read behavior rather than assume equivalent OS fences.
            if(retainVerifiedFiles&&OperatingSystem.IsWindows())
            {heldReadView=new(head,state,snapshotHandle,inventoryHandle);snapshotHandle=null;inventoryHandle=null;}
            return state;
        }
        finally{snapshotHandle?.Dispose();inventoryHandle?.Dispose();}
    }
    void Write(Envelope state,Action? beforePublication=null)
    {
        var headPath=Path.Combine(root,"head.json");var expectedHead=File.Exists(headPath)?ReadHeadBytes(headPath):null;
        var bytes=JsonSerializer.SerializeToUtf8Bytes(state);if(bytes.Length>MaxBytes)throw new ControlStoreException("CONTROL.STORE.SNAPSHOT_BOUND");var hash=StoreHash.Of(bytes);
        WriteImmutable(Path.Combine(root,"snapshots",hash+".json"),bytes);crash?.Invoke(ControlStoreCrashPoint.AfterSnapshotWrite);
        var temporary=Path.Combine(root,"head-"+Guid.NewGuid().ToString("N")+".tmp");
        WriteFlushed(temporary,JsonSerializer.SerializeToUtf8Bytes(new Head(2,state.Revision,hash)));crash?.Invoke(ControlStoreCrashPoint.BeforeHeadReplace);
        PublishHead(temporary,headPath,JsonSerializer.SerializeToUtf8Bytes(new Head(2,state.Revision,hash)),expectedHead,Path.Combine(root,"snapshots",hash+".json"),hash,beforePublication);crash?.Invoke(ControlStoreCrashPoint.AfterHeadReplace);
    }
    static void WriteImmutable(string path,byte[] bytes)
    {
        if(File.Exists(path)){if(!ReadBounded(path).AsSpan().SequenceEqual(bytes))throw new ControlStoreException("CONTROL.STORE.IMMUTABLE_COLLISION");return;}
        var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";WriteFlushed(temporary,bytes);RejectWritePath(temporary);RejectWritePath(path);File.Move(temporary,path);
    }
    static void WriteFlushed(string path,byte[] bytes){RejectWritePath(path);using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);file.Write(bytes);file.Flush(true);}
    static byte[] ReadBounded(string path){RejectLinks(path);var info=new FileInfo(path);if(info.Length>MaxBytes)throw new ControlStoreException("CONTROL.STORE.FILE_BOUND");return File.ReadAllBytes(path);}
    static void RejectWritePath(string path)
    {
        var full=Path.GetFullPath(path);
        if(File.Exists(full)||Directory.Exists(full))RejectLinks(full);
        else RejectLinks(Path.GetDirectoryName(full)!);
    }
    static void RejectLinks(string path){for(var part=new DirectoryInfo(Path.GetFullPath(path));part is not null;part=part.Parent)if((File.GetAttributes(part.FullName)&FileAttributes.ReparsePoint)!=0)throw new ControlStoreException("CONTROL.STORE.REPARSE_POINT");}
    static StoredControlSnapshot Snapshot(Envelope value)=>new(value.Revision,value.Epoch,value.ControllerId,value.StateJson,value.Operations,value.LegacyInventorySha256);
    sealed record Head(int Version,long Revision,string Sha256);
    sealed record Envelope(int Version,long Revision,long Epoch,Guid ControllerId,string StateJson,StoredOperationReceipt[] Operations,string LegacyInventorySha256,string LegacyTrustSha256,string? PreviousSnapshotSha256);
}
public sealed class ControlStoreOwnerLease:IDisposable
{
    readonly FileStream stream;internal VersionedControlStore Store{get;}internal bool Active{get;private set;}=true;
    internal ControlStoreOwnerLease(VersionedControlStore store,FileStream stream,long epoch,Guid controller)=>(Store,this.stream,Epoch,ControllerId)=(store,stream,epoch,controller);
    public long Epoch{get;}public Guid ControllerId{get;}
    public void Dispose(){if(!Active)return;Active=false;try{Store.ReleaseVerifiedReadFiles();}finally{stream.Dispose();}}
}
