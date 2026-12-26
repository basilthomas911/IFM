using System.Security.Cryptography;
using System.Text.Json;
using Ifm.InMemoryCSharp;
public sealed class PreparedTests
{
    sealed class Fixture:IDisposable
    {
        readonly string root=Path.Combine(Path.GetTempPath(),"IFM.IM.Prepared."+Guid.NewGuid().ToString("N"));
        public InputPin Case{get;private set;}=null!;public InputPin Tape{get;private set;}=null!;
        public Fixture(bool reverse=false,bool bind=true)
        {
            Directory.CreateDirectory(root);var source=new string('a',64);
            Tape=Write("tape.json",new{schema="EsDailySyntheticControlledFutureTape.v1",classification="SyntheticControlled",originalSourceSha256=source,startExclusiveOrdinal=10,endInclusiveOrdinal=12,financialOutputsInjected=false,nativeExtensionEventsInjected=false,
                records=new[]{Row(reverse?12:11,100,101),Row(reverse?11:12,100,102)}});
            Case=Write("case.json",new{caseId="IM.Unit",profile="ApplicationLifecycle",provenance=new{classification=new{value="SyntheticControlled"}},snapshots=new[]{1,2,3,4},causalSourceManifests=new[]{new{id="complete-future-tape.json",contentSha256=bind?Tape.Sha256:source},new{id="Raw.DBN",contentSha256=source}}});
        }
        static object Row(long ordinal,long at,long available)=>new{ordinal,eventNs=at,receiveNs=available,action="T",tradePrice=6000m,size=1,bid=5999.75m,ask=6000m,providerSequence=ordinal,hash=new string('b',64)};
        InputPin Write(string file,object content){var bytes=JsonSerializer.SerializeToUtf8Bytes(content);var path=Path.Combine(root,file);File.WriteAllBytes(path,bytes);return new(path,Convert.ToHexStringLower(SHA256.HashData(bytes)),1048576);}
        public PreparedContext<int> Load(PreparedLimits? limits=null)=>PreparedContextLoader.Load(Case,Tape,new Dictionary<string,InputPin>(),s=>s.GetInt32(),limits);
        public void Dispose()=>Directory.Delete(root,true);
    }
    [Fact]public void Cursor_never_exposes_future_equal_event_time_rows_and_is_fresh()
    {using var f=new Fixture();var c=f.Load();var a=c.CreateCursor();Assert.False(a.TryRelease(out _));a.AdvanceCut(101);Assert.True(a.TryRelease(out var row));Assert.Equal(11,row.Ordinal);Assert.False(a.TryRelease(out _));a.AdvanceCut(102);Assert.True(a.TryRelease(out row));Assert.Equal(12,row.Ordinal);Assert.False(a.TryRelease(out _));Assert.Equal(0,c.CreateCursor().ReleasedCount);Assert.Throws<InvalidOperationException>(()=>a.AdvanceCut(101));}
    [Fact]public void Overlay_is_copy_on_write_and_cannot_reidentify_source()
    {using var f=new Fixture();var c=f.Load();var changed=c.WithOverlay(0,r=>r with{TradePrice=5900});Assert.Equal(6000,c.Wave[0].TradePrice);Assert.Equal(5900,changed.Wave[0].TradePrice);Assert.Equal(c.Inputs,changed.Inputs);Assert.Throws<InvalidDataException>(()=>c.WithOverlay(0,r=>r with{Ordinal=99}));}
    [Fact]public void Bad_pin_rejected_before_decode()
    {using var f=new Fixture();Assert.Throws<InvalidDataException>(()=>PreparedContextLoader.Load(f.Case with{Sha256=new string('0',64)},f.Tape,new Dictionary<string,InputPin>(),s=>s.GetInt32()));}
    [Fact]public void Source_binding_is_mandatory(){using var f=new Fixture(bind:false);Assert.Throws<InvalidDataException>(()=>f.Load());}
    [Fact]public void Reordered_rows_are_rejected_once_at_load(){using var f=new Fixture(reverse:true);Assert.Throws<InvalidDataException>(()=>f.Load());}
    [Fact]public void Context_and_wave_budgets_are_enforced(){using var f=new Fixture();Assert.Throws<InvalidDataException>(()=>f.Load(new(10,1024,10)));Assert.Throws<InvalidDataException>(()=>f.Load(new(1048576,1,10)));Assert.Throws<InvalidDataException>(()=>f.Load(new(1048576,1024,1)));}
    [Fact]public void Loaded_context_does_not_reread_inputs(){using var f=new Fixture();var context=f.Load();File.Delete(f.Tape.Path);Assert.Equal(2,context.Wave.Length);Assert.Equal(2,context.Inputs.Count);Assert.Equal(1,context.OpeningSnapshots[0]);}
    [Fact]public void Faults_are_named_indexed_ordered_and_no_fault_allocates_nothing()
    {var calls=new List<string>();var schedule=new FaultDispatcher(new[]{new NamedFault("first",FaultPoint.BeforeCapture,11,()=>calls.Add("first")),new NamedFault("second",FaultPoint.BeforeCapture,11,()=>calls.Add("second"))});schedule.Hit(FaultPoint.BeforeSource,11);Assert.Empty(calls);schedule.Hit(FaultPoint.BeforeCapture,11);Assert.Equal(new[]{"first","second"},calls);FaultDispatcher.NoFault.Hit(FaultPoint.BeforeSource,1);var before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<10000;i++)FaultDispatcher.NoFault.Hit(FaultPoint.BeforeSource,i);Assert.Equal(before,GC.GetAllocatedBytesForCurrentThread());}
    [Fact]public void Duplicate_fault_names_rejected(){Assert.Throws<ArgumentException>(()=>new FaultDispatcher(new[]{new NamedFault("same",FaultPoint.BeforeCapture,11,()=>{}),new NamedFault("same",FaultPoint.BeforeSource,12,()=>{})}));}
    [Theory][InlineData("profit","013efef376304c9d6859e0d2ba3ecd1da557863cdbc39b10751a9dce6d7cb8cd")][InlineData("loss","8ade1137596f7302bc8e9773d0d4931aab6b2184584769fc25e2c9cc618c3c44")]
    public void V33_originals_load_once_without_mutation(string name,string caseHash)
    {
        var root=Environment.GetEnvironmentVariable("IFM_IM_FIXTURE_ROOT")??@"D:\IFM\Backtesting\B3-Candidate-Components";
        var directory=Path.Combine(root,"morning-bull-exp050-"+name+"-v1","final-case-v1");
        var casePath=Path.Combine(directory,"case.json");using var doc=JsonDocument.Parse(File.ReadAllBytes(casePath));
        var tapeHash=doc.RootElement.GetProperty("causalSourceManifests").EnumerateArray().Single(m=>m.GetProperty("id").GetString()=="complete-future-tape.json").GetProperty("contentSha256").GetString()!;
        var loaded=PreparedContextLoader.Load(new InputPin(casePath,caseHash,2*1024*1024),new InputPin(Path.Combine(directory,"sources","complete-future-tape.json"),tapeHash,1024*1024),new Dictionary<string,InputPin>(),s=>s.GetProperty("identity").GetProperty("strategyCode").GetString()!);
        Assert.Equal(4,loaded.OpeningSnapshots.Distinct().Count());Assert.True(loaded.Wave.Length>0);Assert.Equal(1407,loaded.StartExclusiveOrdinal);Assert.Equal("SyntheticControlled",loaded.Classification);
    }
}
