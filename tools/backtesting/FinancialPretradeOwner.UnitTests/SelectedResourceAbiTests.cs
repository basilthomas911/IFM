using Ifm.FinancialPretradeOwner;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class SelectedResourceAbiTests
{
 static WorkerPinnedFile Pin(string p){var b=File.ReadAllBytes(p);return new(Path.GetFullPath(p),b.Length,WorkerV2Files.Hash(b));}
 [Fact]public void Selected_loaded_resource_exposes_exact_helper_callback(){SelectedResourceAbi.RequireLoaded();SelectedResourceAbi.RequireFile(Pin(typeof(CaseResourceBackendOptions).Assembly.Location));}
 [Fact]public void Preserved_old_resource_module_rejects_before_infrastructure_constructor(){var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));var old=Pin(Path.Combine(root,".artifacts/f3-startup/owner-sealed-v1/TomasAI.IFM.Application.Backtesting.CaseResources.dll"));Assert.Equal("e2ae504c",old.Sha256[..8]);Assert.Throws<InvalidDataException>(()=>SelectedResourceAbi.RequireFile(old));}
 [Fact]public void Equal_cross_role_bytes_at_distinct_path_are_accepted(){var target=Path.Combine(Path.GetTempPath(),"ifm-resource-counterpart-"+Guid.NewGuid().ToString("N")+".dll");File.Copy(typeof(CaseResourceBackendOptions).Assembly.Location,target);SelectedResourceAbi.RequireCounterpart(Pin(target));}
 [Fact]public void Different_cross_role_bytes_are_rejected(){var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));var old=Pin(Path.Combine(root,".artifacts/f3-startup/owner-sealed-v1/TomasAI.IFM.Application.Backtesting.CaseResources.dll"));Assert.Throws<InvalidDataException>(()=>SelectedResourceAbi.RequireCounterpart(old));}
}
