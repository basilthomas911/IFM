using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

namespace TomasAI.IFM.Application.MarketData.Storage;

/// <summary>Cold raw-store destination preserving original binary transport bytes, independent of Scylla and actor execution.</summary>
public sealed class RawFuturesFileBatchStore(string directory,int maximumStartupBatches=100_000,
    long minimumFreeBytes=0,Func<string,long>? availableBytes=null)
{
    readonly string root = Path.GetFullPath(directory);
    readonly SemaphoreSlim gate = new(1,1);
    public string DirectoryPath => root;

    public async Task SaveAsync(ReadOnlyMemory<byte> wire, RawFuturesStorageBatch batch, CancellationToken token=default)
    {
        Validate(batch,wire.Length);
        // Validate supplied typed records against their persisted bytes; never acknowledge a different payload.
        var decoded=MessagePackSerializer.Deserialize<RawFuturesStorageBatch>(wire,cancellationToken:token);
        if(decoded.SourceEpoch!=batch.SourceEpoch||decoded.EndOffset!=batch.EndOffset||decoded.Records.Length!=batch.Records.Length)
            throw new InvalidDataException("Raw batch wire and delivery identity disagree.");
        for(var i=0;i<batch.Records.Length;i++)
        {
            var a=batch.Records[i];var b=decoded.Records[i];
            if(a.Ordinal!=b.Ordinal||a.PhysicalGeneration!=b.PhysicalGeneration||a.Kind!=b.Kind||!a.Payload.AsSpan().SequenceEqual(b.Payload))
                throw new InvalidDataException("Raw batch wire and typed records disagree.");
        }
        var digest=Convert.ToHexString(SHA256.HashData(wire.Span));
        var stem=$"{batch.SourceEpoch:N}_{batch.Records[0].Ordinal:D20}_{batch.Records[^1].Ordinal:D20}";
        var target=Path.Combine(root,stem+"_"+digest+".rawbatch");
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            CheckAncestry();
            System.IO.Directory.CreateDirectory(root);
            await using var owner=new FileStream(Path.Combine(root,".writer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            foreach(var existing in System.IO.Directory.EnumerateFiles(root,stem+"_*.rawbatch"))
            {
                if(!string.Equals(existing,target,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Raw delivery identity conflicts with retained bytes.");
                var saved=await ReadBytesAsync(existing,token).ConfigureAwait(false);
                if(!saved.AsSpan().SequenceEqual(wire.Span))throw new InvalidDataException("Published raw batch is damaged.");
                return;
            }
            // A retry may regroup transport batches. Compare shared original ordinals before publishing a new range.
            foreach(var priorPath in System.IO.Directory.EnumerateFiles(root,$"{batch.SourceEpoch:N}_*.rawbatch"))
            {
                var fields=Path.GetFileNameWithoutExtension(priorPath).Split('_');
                if(fields.Length!=4||!long.TryParse(fields[1],out var first)||!long.TryParse(fields[2],out var last))
                    throw new InvalidDataException("Retained raw range identity is damaged.");
                if(last<batch.Records[0].Ordinal||first>batch.Records[^1].Ordinal)continue;
                var bytes=await ReadBytesAsync(priorPath,token).ConfigureAwait(false);
                if(!string.Equals(fields[3],Convert.ToHexString(SHA256.HashData(bytes)),StringComparison.Ordinal))
                    throw new InvalidDataException("Retained overlapping raw batch is damaged.");
                var prior=MessagePackSerializer.Deserialize<RawFuturesStorageBatch>(bytes,cancellationToken:token);
                Validate(prior,bytes.Length);
                if(prior.SourceEpoch!=batch.SourceEpoch||prior.Records[0].Ordinal!=first||prior.Records[^1].Ordinal!=last)
                    throw new InvalidDataException("Retained overlapping batch disagrees with its published source range.");
                foreach(var row in batch.Records)
                {
                    var old=prior.Records.FirstOrDefault(r=>r.Ordinal==row.Ordinal);
                    if(old is not null&&(old.PhysicalGeneration!=row.PhysicalGeneration||old.Kind!=row.Kind||!old.Payload.AsSpan().SequenceEqual(row.Payload)))
                        throw new InvalidDataException("Overlapping raw delivery has conflicting original bytes.");
                }
            }
            var free=availableBytes?.Invoke(root)??new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace;
            if(free<checked(minimumFreeBytes+wire.Length))
                throw new IOException("Raw archive free-space floor reached; original source remains unacknowledged and retained.");
            var pending=target+".pending";
            if(File.Exists(pending)&&new FileInfo(pending).LinkTarget is not null)throw new InvalidDataException("Pending raw batch cannot be a link.");
            await using(var output=new FileStream(pending,FileMode.Create,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous))
            {await output.WriteAsync(wire,token).ConfigureAwait(false);await output.FlushAsync(token).ConfigureAwait(false);output.Flush(true);}
            File.Move(pending,target,overwrite:false);
        }
        finally{gate.Release();}
    }

    public async IAsyncEnumerable<RawFuturesStorageBatch> ReadAllAsync([EnumeratorCancellation]CancellationToken token=default)
    {
        CheckAncestry();
        if(!System.IO.Directory.Exists(root))yield break;
        var count=0;
        foreach(var path in System.IO.Directory.EnumerateFiles(root,"*.rawbatch").Take(maximumStartupBatches+1).Order(StringComparer.Ordinal))
        {
            if(++count>maximumStartupBatches)throw new InvalidDataException("Raw batch startup budget exceeded; explicitly prepare a bounded source set.");
            token.ThrowIfCancellationRequested();
            var bytes=await ReadBytesAsync(path,token).ConfigureAwait(false);
            var batch=MessagePackSerializer.Deserialize<RawFuturesStorageBatch>(bytes,cancellationToken:token);
            Validate(batch,bytes.Length);
            var expected=$"{batch.SourceEpoch:N}_{batch.Records[0].Ordinal:D20}_{batch.Records[^1].Ordinal:D20}_{Convert.ToHexString(SHA256.HashData(bytes))}.rawbatch";
            if(!string.Equals(Path.GetFileName(path),expected,StringComparison.Ordinal))throw new InvalidDataException("Raw batch publication identity or digest is invalid.");
            yield return batch;
        }
    }
    void CheckAncestry()
    {
        if(maximumStartupBatches<1||minimumFreeBytes<0)throw new InvalidOperationException("Raw batch startup bound and free-space floor are invalid.");
        for(var folder=new DirectoryInfo(root);folder is not null;folder=folder.Parent)
            if(folder.LinkTarget is not null||folder.Exists&&(folder.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Raw batch roots must not use links or junction aliases.");
        var owner=Path.Combine(root,".writer.lock");
        if(File.Exists(owner)&&new FileInfo(owner).LinkTarget is not null)throw new InvalidDataException("Raw batch owner file cannot be a link.");
    }
    static async Task<byte[]> ReadBytesAsync(string path,CancellationToken token)
    {
        var info=new FileInfo(path);
        if(info.LinkTarget is not null||info.Length is <1 or >RawFuturesStorageBatch.MaximumBytes)throw new InvalidDataException("Raw batch publication is invalid.");
        return await File.ReadAllBytesAsync(path,token).ConfigureAwait(false);
    }
    static void Validate(RawFuturesStorageBatch batch,int bytes)
    {
        if(bytes is <1 or >RawFuturesStorageBatch.MaximumBytes||batch.SourceEpoch==Guid.Empty||batch.EndOffset<=0||batch.Records is not{Length:>0 and <=RawFuturesStorageBatch.MaximumCount})throw new InvalidDataException("Invalid raw batch bounds.");
        long previous=0;
        foreach(var row in batch.Records)
        {
            if(row.Ordinal<=previous||row.PhysicalGeneration==Guid.Empty||row.Kind is not(1 or 2)||row.Payload is not{Length:>0})throw new InvalidDataException("Invalid raw batch record.");
            previous=row.Ordinal;
        }
    }
}
