using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using TomasAI.IFM.Shared.EventModelActor;
using Xunit;

namespace TomasAI.IFM.Shared.UnitTests.EventModelActor;

public sealed class DurableJournalCapacityProbeTests
{
    static readonly Func<string,long> Length=typeof(DurableJournalCapacity).GetMethod("Length",BindingFlags.NonPublic|BindingFlags.Static)!
        .CreateDelegate<Func<string,long>>();
    static string Root()
    {
        var root=Path.Combine(Path.GetTempPath(),"ifm-capacity-probe-tests",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"pending"));Directory.CreateDirectory(Path.Combine(root,"done"));return root;
    }

    [Fact]
    public void Missing_file_parent_temp_and_directory_need_no_first_chance_exceptions()
    {
        var root=Root();try
        {
            var exceptions=0;var thread=Environment.CurrentManagedThreadId;
            EventHandler<FirstChanceExceptionEventArgs> handler=(_,e)=>{if(Environment.CurrentManagedThreadId==thread&&e.Exception is FileNotFoundException or DirectoryNotFoundException)exceptions++;};
            AppDomain.CurrentDomain.FirstChanceException+=handler;
            try
            {
                Assert.Equal(0,Length(Path.Combine(root,"missing")));Assert.Equal(0,Length(Path.Combine(root,"absent-parent","x")));
                Assert.Equal(0,Length(Path.Combine(root,"pending","x.tmp")));Assert.Equal(0,Length(root));
            }
            finally{AppDomain.CurrentDomain.FirstChanceException-=handler;}
            Assert.Equal(0,exceptions);
        }finally{Directory.Delete(root,true);}
    }

    [Fact]
    public void Actual_writes_moves_and_cold_reopen_account_all_bytes_without_absence_exceptions()
    {
        var root=Root();try
        {
            var capacity=new DurableJournalCapacity(root,1024*1024,1024);var thread=Environment.CurrentManagedThreadId;var exceptions=0;
            EventHandler<FirstChanceExceptionEventArgs> handler=(_,e)=>{if(Environment.CurrentManagedThreadId==thread&&e.Exception is FileNotFoundException or DirectoryNotFoundException)exceptions++;};
            AppDomain.CurrentDomain.FirstChanceException+=handler;
            try
            {
                for(var i=0;i<100;i++)
                {
                    var pending=Path.Combine(root,"pending",i+".bin");var final=Path.Combine(root,"done",i+".bin");
                    capacity.Write(pending,17,()=>{File.WriteAllBytes(pending+".tmp",new byte[17]);File.Move(pending+".tmp",pending);});
                    capacity.Move(pending,final,()=>File.Move(pending,final));
                }
            }
            finally{AppDomain.CurrentDomain.FirstChanceException-=handler;}
            Assert.Equal(0,exceptions);Assert.Equal(1700,capacity.RetainedBytes);Assert.Equal(0,capacity.SettlementReservedBytes);
            Assert.Equal(1700,new DurableJournalCapacity(root,1024*1024,1024).RetainedBytes);
        }finally{Directory.Delete(root,true);}
    }

    [Fact]
    public void Every_probe_refreshes_present_empty_resized_removed_and_recreated_metadata()
    {
        var root=Root();try
        {
            var path=Path.Combine(root,"changing");File.WriteAllBytes(path,[]);Assert.Equal(0,Length(path));
            File.WriteAllBytes(path,new byte[17]);Assert.Equal(17,Length(path));File.Delete(path);Assert.Equal(0,Length(path));
            File.WriteAllBytes(path,new byte[31]);Assert.Equal(31,Length(path));
        }finally{Directory.Delete(root,true);}
    }

    [Fact]
    public void Concurrent_owned_file_removal_never_turns_normal_absence_into_a_probe_failure()
    {
        var root=Root();try
        {
            var path=Path.Combine(root,"changing");Exception? writerFailure=null;
            var writer=new Thread(()=>{try{for(var i=0;i<1000;i++){File.WriteAllBytes(path,new byte[17]);File.Delete(path);}}catch(Exception e){writerFailure=e;}});
            writer.Start();for(var i=0;i<2000;i++)Assert.InRange(Length(path),0,17);writer.Join();Assert.Null(writerFailure);
        }finally{Directory.Delete(root,true);}
    }

    [Fact]
    public void Nonmissing_metadata_io_error_refuses_write_before_persistence()
    {
        var root=Root();try
        {
            if(!OperatingSystem.IsWindows())return;
            var capacity=new DurableJournalCapacity(root,4096,1024);var called=false;
            Assert.ThrowsAny<IOException>(()=>capacity.Write(Path.Combine(root,new string('x',300)),17,()=>called=true));
            Assert.False(called);Assert.Equal(0,capacity.RetainedBytes);
        }finally{Directory.Delete(root,true);}
    }

    [Fact]
    public void Actual_access_denied_remains_an_error_instead_of_zero_length()
    {
        if(!OperatingSystem.IsWindows())return;
        var root=Root();try
        {
            var path=Path.Combine(root,"private");File.WriteAllBytes(path,new byte[17]);Exception? observed=null;
            // Anonymous impersonation is confined to this synchronous test thread;
            // no credentials, process-wide identity or application state changes.
            if(!ImpersonateAnonymousToken(GetCurrentThread()))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try{try{_ = Length(path);}catch(Exception e){observed=e;}}
            finally{if(!RevertToSelf())Environment.FailFast("Unable to restore test thread identity");}
            Assert.IsType<UnauthorizedAccessException>(observed);Assert.Equal(17,Length(path));
        }finally{Directory.Delete(root,true);}
    }

    [DllImport("kernel32.dll")]static extern IntPtr GetCurrentThread();
    [DllImport("advapi32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool ImpersonateAnonymousToken(IntPtr thread);
    [DllImport("advapi32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool RevertToSelf();
}
