using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayInitialDatabentoGatewayTests
{
    sealed class SdkTranscriptTheoryAttribute:TheoryAttribute
    {public SdkTranscriptTheoryAttribute(){if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_TEST_OPTIONS_SOURCE_COMPILER")))Skip="Requires the pinned SDK test-data compiler.";}}
    [SdkTranscriptTheory]
    [InlineData("valid")]
    [InlineData("future-event")]
    [InlineData("future-receive")]
    [InlineData("truncated")]
    [InlineData("unsupported-record")]
    public async Task Original_sdk_wire_is_fenced_before_socket_creation(string scenario)
    {
        var root=Path.Combine(Path.GetTempPath(),"ifm-startup-wire-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            var cut=DateTimeOffset.Parse("2026-11-04T14:30:00.0000001Z");var ns=checked((ulong)(cut.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
            var input=Path.Combine(root,"source.json");var output=Path.Combine(root,"source.dbn");
            await File.WriteAllBytesAsync(input,JsonSerializer.SerializeToUtf8Bytes(new{dataset="GLBX.MDP3",subscription_count=1,
                quotes=new[]{new{instrument=42,publisher=1,event_ns=ns-100,receive_ns=ns,sequence=1,bid=5_000_000_000L,ask=5_001_000_000L,bid_size=7,ask_size=9}}}));
            var start=new ProcessStartInfo(Environment.GetEnvironmentVariable("IFM_TEST_OPTIONS_SOURCE_COMPILER")!){UseShellExecute=false,CreateNoWindow=true};
            start.ArgumentList.Add(input);start.ArgumentList.Add(output);using var child=Process.Start(start)!;
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try{await child.WaitForExitAsync(deadline.Token);}catch{if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync();}throw;}
            Assert.Equal(0,child.ExitCode);var wire=await File.ReadAllBytesAsync(output);
            var offset=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(wire.AsSpan(4,4))+8);
            while(wire[offset+1]!=1)offset+=wire[offset]*4;
            switch(scenario)
            {
                case "future-event":BinaryPrimitives.WriteUInt64LittleEndian(wire.AsSpan(offset+8,8),ns+1);break;
                case "future-receive":BinaryPrimitives.WriteUInt64LittleEndian(wire.AsSpan(offset+32,8),ns+1);break;
                case "truncated":wire=wire[..^1];break;
                case "unsupported-record":wire[offset+1]=0x0A;break;
            }
            if(scenario=="valid")ReplayInitialDatabentoGateway.RequireStartupCut(wire,cut);
            else if(scenario=="truncated")Assert.Throws<InvalidDataException>(()=>ReplayInitialDatabentoGateway.RequireStartupCut(wire,cut));
            else Assert.Throws<ReplayNoCoverageException>(()=>ReplayInitialDatabentoGateway.RequireStartupCut(wire,cut));
        }
        finally{Directory.Delete(root,true);}
    }
}
