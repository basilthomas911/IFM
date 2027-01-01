using System.Diagnostics;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

public sealed class WorkerProcessEnvironmentTests
{
    [Fact] public void Operational_credentials_profile_and_temp_are_not_inherited()
    {
        var start=new ProcessStartInfo();start.Environment.Clear();
        start.Environment["POSTGRES_BACKTEST_KEY"]="private-fixture";start.Environment["USERPROFILE"]="C:\\old-profile";
        start.Environment["NATS_PASSWORD"]="private-fixture";start.Environment["TEMP"]="C:\\old-temp";start.Environment["TMP"]="C:\\old-temp";
        start.Environment["SystemRoot"]="C:\\Windows";start.Environment["DOTNET_STARTUP_HOOKS"]="foreign.dll";
        var root=Path.Combine(Path.GetTempPath(),"ifm-w04-env-"+Guid.NewGuid().ToString("N"));
        var result=WorkerProcessEnvironment.Configure(start,root);
        Assert.Equal(Path.Combine(root,"runtime-temp"),result);Assert.Equal(result,start.Environment["TEMP"]);Assert.Equal(result,start.Environment["TMP"]);
        Assert.Equal("Backtesting",start.Environment["DOTNET_ENVIRONMENT"]);Assert.Equal("Backtesting",start.Environment["ASPNETCORE_ENVIRONMENT"]);
        Assert.Equal("C:\\Windows",start.Environment["SystemRoot"]);
        Assert.DoesNotContain("USERPROFILE",start.Environment.Keys);Assert.DoesNotContain("POSTGRES_BACKTEST_KEY",start.Environment.Keys);
        Assert.DoesNotContain("NATS_PASSWORD",start.Environment.Keys);Assert.DoesNotContain("DOTNET_STARTUP_HOOKS",start.Environment.Keys);
        Assert.False(Directory.Exists(root)); // Pure selection grants no file effects.
    }
    [Fact] public void Relative_mutable_root_is_rejected_before_environment_mutation()
    {
        var start=new ProcessStartInfo();start.Environment.Clear();start.Environment["TEMP"]="original";
        Assert.Throws<ArgumentException>(()=>WorkerProcessEnvironment.Configure(start,"relative"));Assert.Equal("original",start.Environment["TEMP"]);
    }
}
