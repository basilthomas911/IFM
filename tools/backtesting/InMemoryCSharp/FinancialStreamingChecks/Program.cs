using System.Text;
using System.Text.Json;
using Ifm.FinancialPretradeInfrastructure;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

var outputRoot=Path.Combine("D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/financial-build/streaming-checks",Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(outputRoot);
var checks=0;
void Check(bool value){if(!value)throw new Exception("Check failed");checks++;}
PretradeDatabaseOriginal Header()=>new(Guid.Parse("0f6883be-b604-4773-b8b3-0888180cae9c"),7,"database","principal","1234",0,[]);
string At(string name)=>Path.Combine(outputRoot,name);
var small=new[]{new PretradeTableOriginal("public","empty",[]),new PretradeTableOriginal("s\"q","t\\b",["{\"value\":\"<&é\\n\"}","null","[1,2]"])};
var smallOutput=At("wire.json");var commitSeen=false;
await using(var writer=new FinancialDatabaseObservationWriter(smallOutput,Header()))
{
    foreach(var table in small){writer.BeginTable(table.Schema,table.Table,default);foreach(var row in table.Rows)writer.WriteRow(row,Encoding.UTF8.GetByteCount(row),default);writer.EndTable(default);}
    var pin=await writer.CompleteAfterCommitAsync(_=>{Check(!File.Exists(smallOutput));commitSeen=true;return Task.CompletedTask;},default);
    Check(commitSeen&&pin.Bytes==new FileInfo(smallOutput).Length);WorkerV2Files.Verify(pin);checks++;
}
Check(File.ReadAllBytes(smallOutput).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Header() with{Tables=small},WorkerV2Files.Json)));
await using(var repeated=new FinancialDatabaseObservationWriter(smallOutput,Header()))
{
    foreach(var table in small){repeated.BeginTable(table.Schema,table.Table,default);foreach(var row in table.Rows)repeated.WriteRow(row,Encoding.UTF8.GetByteCount(row),default);repeated.EndTable(default);}
    var pin=await repeated.CompleteAfterCommitAsync(_=>Task.CompletedTask,default);Check(pin.Path==smallOutput);WorkerV2Files.Verify(pin);
}
var immutableBefore=File.ReadAllBytes(smallOutput);var conflictRejected=false;
try{await using var conflicting=new FinancialDatabaseObservationWriter(smallOutput,Header());await conflicting.CompleteAfterCommitAsync(_=>Task.CompletedTask,default);}
catch(InvalidDataException){conflictRejected=true;}
Check(conflictRejected&&File.ReadAllBytes(smallOutput).AsSpan().SequenceEqual(immutableBefore)&&Directory.GetFiles(outputRoot,"wire.json.*.partial").Length==0);

async Task FailsWithoutPin(string name,Func<FinancialDatabaseObservationWriter,Task> operation,long limit=FinancialDatabaseObservationWriter.MaximumEncodedBytes)
{
    var file=At(name);var rejected=false;
    try{await using var writer=new FinancialDatabaseObservationWriter(file,Header(),limit);await operation(writer);}
    catch(Exception error)when(error is InvalidDataException or OperationCanceledException or IOException){rejected=true;}
    Check(rejected&&!File.Exists(file)&&Directory.GetFiles(outputRoot,name+".*.partial").Length==0);
}
await FailsWithoutPin("bound.json",writer=>{writer.BeginTable("s","t",default);writer.WriteRow(new string('x',2000),2000,default);return Task.CompletedTask;},1024);
await FailsWithoutPin("header-bound.json",_=>throw new Exception("An oversized header must fail construction"),1);
await FailsWithoutPin("row-bound.json",writer=>{writer.BeginTable("s","t",default);writer.WriteRow("x",FinancialPretradeDatabaseBounds.MaximumRowBytes+1,default);return Task.CompletedTask;});
await FailsWithoutPin("cancel-before.json",async writer=>{using var stop=new CancellationTokenSource();stop.Cancel();await writer.CompleteAfterCommitAsync(_=>throw new Exception("Commit called after cancellation"),stop.Token);});
await FailsWithoutPin("cancel-after.json",async writer=>{using var stop=new CancellationTokenSource();await writer.CompleteAfterCommitAsync(_=>{stop.Cancel();return Task.CompletedTask;},stop.Token);});
await FailsWithoutPin("failed-commit.json",async writer=>{await writer.CompleteAfterCommitAsync(_=>Task.FromException(new IOException("actual transaction did not commit")),default);});

// Measure allocations in the row-write loop, separately from file hashing and test scaffolding.
async Task<long> AllocatedWriting(int count,string name)
{
    var row="{\"padding\":\""+new string('x',4000)+"\"}";
    await using var writer=new FinancialDatabaseObservationWriter(At(name),Header());writer.BeginTable("public","large",default);
    writer.WriteRow(row,Encoding.UTF8.GetByteCount(row),default); // warm escaping/buffer path
    GC.Collect();var allocated=GC.GetTotalAllocatedBytes(precise:true);
    for(var i=0;i<count;i++)writer.WriteRow(row,Encoding.UTF8.GetByteCount(row),default);
    var difference=GC.GetTotalAllocatedBytes(precise:true)-allocated;
    writer.EndTable(default);await writer.CompleteAfterCommitAsync(_=>Task.CompletedTask,default);
    return difference;
}
var smallAllocation=await AllocatedWriting(100,"allocation-small.json");var largeAllocation=await AllocatedWriting(10000,"allocation-large.json");
Check(largeAllocation<=smallAllocation+2*1024*1024);
Console.WriteLine(JsonSerializer.Serialize(new{Passed=checks,SmallRows=100,LargeRows=10000,SmallLoopAllocatedBytes=smallAllocation,LargeLoopAllocatedBytes=largeAllocation,WireMatchesNormalSerializer=true,PartialFailuresPublishNoPin=true,InfrastructureStarted=false,FinancialExecution=false}));
