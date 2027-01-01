using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence.UnitTests;
public sealed class LegacyArtifactInventoryTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-legacy-inspect-fixture-"+Guid.NewGuid().ToString("N"));
    string Create(bool badHash=false)
    {
        var input=new BacktestingStartInput(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),1000000,new('a',64),new('b',64));var path=Path.Combine(root,"control","operations",input.OperationId.ToString("N")+".json");Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,JsonSerializer.Serialize(new{Version=1,Input=input,Prepared=new{OperationId=input.OperationId,RunId=new{Value=Guid.NewGuid(),IsValid=true},Generation=1,RequestSha256=badHash?new string('c',64):BacktestingInputFingerprint.Compute(input),TargetRegistrySha256=new string('d',64),InfrastructureInstance="private-fixture"}}));return path;
    }
    [Fact]public void Exact_frozen_operation_is_pinned_with_actual_normal_algorithm_without_inventing_accepted_catalog()
    {
        var path=Create();var bytes=File.ReadAllBytes(path);var report=LegacyOperationArtifactInventory.Inspect(root);Assert.Equal(1,report["actualNormalFingerprintsVerified"]!.GetValue<int>());Assert.False(report["acceptedOperationCatalogComplete"]!.GetValue<bool>());Assert.False(report["closureQualifiedByTool"]!.GetValue<bool>());Assert.Equal(bytes,File.ReadAllBytes(path));Assert.Equal(new[]{path},Directory.GetFiles(Path.Combine(root,"control","operations")));
    }
    [Fact]public void Changed_prepared_fingerprint_cannot_be_certified_as_normal_submitted_input(){Create(true);Assert.Throws<InvalidDataException>(()=>LegacyOperationArtifactInventory.Inspect(root));}
    [Fact]public void Duplicate_JSON_version_is_not_tolerated_in_legacy_frozen_operations(){var path=Create();File.WriteAllText(path,File.ReadAllText(path).Insert(1,"\"Version\":99,"));Assert.Throws<InvalidDataException>(()=>LegacyOperationArtifactInventory.Inspect(root));}
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
