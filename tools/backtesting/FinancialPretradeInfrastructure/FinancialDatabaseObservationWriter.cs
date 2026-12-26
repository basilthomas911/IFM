using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace Ifm.FinancialPretradeInfrastructure;

/// <summary>Writes the existing observation wire contract with one bounded row in memory.
/// A final immutable file/pin is published only after the actual read transaction and joined guard succeed.</summary>
public sealed class FinancialDatabaseObservationWriter : IAsyncDisposable
{
    public const long MaximumEncodedBytes=268435456;
    readonly string output,temporary;
    readonly FileStream file;
    readonly BoundedOutput bounded;
    readonly Utf8JsonWriter writer;
    long rows,rowBytes;
    int tables;
    bool inTable,closed,completed,disposed;
    public long EncodedBytes=>bounded.Written;
    public FinancialDatabaseObservationWriter(string output,PretradeDatabaseOriginal identity,long maximumEncodedBytes=MaximumEncodedBytes)
    {
        if(maximumEncodedBytes is <1 or >MaximumEncodedBytes||identity.Tables.Length!=0)throw new ArgumentException("PRETRADE.OBSERVATION.EXPLICIT_EMPTY_TABLE_HEADER_REQUIRED");
        WorkerV2Files.RequireSafePath(output);Directory.CreateDirectory(Path.GetDirectoryName(output)!);WorkerV2Files.RequireSafePath(output);
        this.output=output;temporary=output+"."+Guid.NewGuid().ToString("N")+".partial";
        file=new(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan);
        bounded=new(file,maximumEncodedBytes);
        writer=new(bounded,new JsonWriterOptions{Encoder=WorkerV2Files.Json.Encoder,Indented=WorkerV2Files.Json.WriteIndented});
        try
        {
            writer.WriteStartObject();writer.WriteString("RunId",identity.RunId);writer.WriteNumber("Generation",identity.Generation);
            writer.WriteString("Database",identity.Database);writer.WriteString("Principal",identity.Principal);writer.WriteString("SystemIdentifier",identity.SystemIdentifier);
            writer.WriteNumber("RuntimeSessions",identity.RuntimeSessions);writer.WriteStartArray("Tables");writer.Flush();
        }
        catch
        {
            try{writer.Dispose();}catch{ /* Preserve the original encoded-bound/write failure. */ }
            try{file.Dispose();}finally{File.Delete(temporary);}
            throw;
        }
    }
    public void BeginTable(string schema,string table,CancellationToken token)
    {
        RequireWritable(token);if(inTable)throw new InvalidOperationException("PRETRADE.OBSERVATION.TABLE_ALREADY_OPEN");
        FinancialPretradeDatabaseBounds.RequireTableCount(++tables);
        writer.WriteStartObject();writer.WriteString("Schema",schema);writer.WriteString("Table",table);writer.WriteStartArray("Rows");inTable=true;
    }
    public void WriteRow(string row,int originalUtf8Bytes,CancellationToken token)
    {
        RequireWritable(token);if(!inTable)throw new InvalidOperationException("PRETRADE.OBSERVATION.TABLE_REQUIRED");
        FinancialPretradeDatabaseBounds.RequireRowsAndBytes(++rows,originalUtf8Bytes,rowBytes=checked(rowBytes+originalUtf8Bytes));
        if(Encoding.UTF8.GetByteCount(row)!=originalUtf8Bytes)throw new InvalidDataException("PRETRADE.OBSERVATION.ROW_BYTE_COUNT_MISMATCH");
        writer.WriteStringValue(row);writer.Flush(); // Flush the JSON buffer; BoundedOutput never flushes the physical file.
    }
    public void EndTable(CancellationToken token)
    {
        RequireWritable(token);if(!inTable)throw new InvalidOperationException("PRETRADE.OBSERVATION.TABLE_REQUIRED");
        writer.WriteEndArray();writer.WriteEndObject();writer.Flush();inTable=false;
    }
    public async Task<WorkerPinnedFile> CompleteAfterCommitAsync(Func<CancellationToken,Task> actualCommitAndJoinedGuard,CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(actualCommitAndJoinedGuard);RequireWritable(token);
        if(inTable)throw new InvalidOperationException("PRETRADE.OBSERVATION.UNCLOSED_TABLE");
        writer.WriteEndArray();writer.WriteEndObject();writer.Flush();closed=true;
        await actualCommitAndJoinedGuard(token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
        file.Flush(flushToDisk:true);file.Dispose(); // Exactly one durable file flush, after the real transaction commit.
        string hash;long length;
        using(var input=new FileStream(temporary,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
        {length=input.Length;hash=Convert.ToHexStringLower(await SHA256.HashDataAsync(input,token).ConfigureAwait(false));}
        token.ThrowIfCancellationRequested();
        try{File.Move(temporary,output);}
        catch(IOException)when(File.Exists(output))
        {
            if(!SameFile(temporary,output,token))throw new InvalidDataException("WORKER.V2.IMMUTABLE_CONFLICT");
            File.Delete(temporary);
        }
        completed=true;return new(output,length,hash);
    }
    static bool SameFile(string first,string second,CancellationToken token)
    {
        WorkerV2Files.RequireSafePath(second);
        using var a=new FileStream(first,FileMode.Open,FileAccess.Read,FileShare.Read);using var b=new FileStream(second,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(a.Length!=b.Length)return false;
        var left=new byte[65536];var right=new byte[65536];int read;
        while((read=a.Read(left))!=0){token.ThrowIfCancellationRequested();b.ReadExactly(right.AsSpan(0,read));if(!left.AsSpan(0,read).SequenceEqual(right.AsSpan(0,read)))return false;}
        return true;
    }
    void RequireWritable(CancellationToken token){token.ThrowIfCancellationRequested();ObjectDisposedException.ThrowIf(disposed,this);if(closed||completed)throw new InvalidOperationException("PRETRADE.OBSERVATION.WRITER_CLOSED");}
    public ValueTask DisposeAsync()
    {
        if(disposed)return ValueTask.CompletedTask;disposed=true;
        try{writer.Dispose();}finally{file.Dispose();if(!completed&&File.Exists(temporary))File.Delete(temporary);}
        return ValueTask.CompletedTask;
    }
    sealed class BoundedOutput(Stream destination,long maximum):Stream
    {
        public long Written{get;private set;}
        public override void Write(ReadOnlySpan<byte> buffer){if(buffer.Length>maximum-Written)throw new InvalidDataException("PRETRADE.OBSERVATION.ENCODED_OUTPUT_BOUND");destination.Write(buffer);Written+=buffer.Length;}
        public override void Write(byte[] buffer,int offset,int count)=>Write(buffer.AsSpan(offset,count));
        public override void Flush(){} // JSON row flushes must not cause per-row file flush/fsync.
        public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;
        public override long Length=>Written;public override long Position{get=>Written;set=>throw new NotSupportedException();}
        public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();
    }
}
