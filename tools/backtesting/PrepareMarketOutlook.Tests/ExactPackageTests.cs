using System.Security.Cryptography;
using System.Text.Json;
public sealed class ExactPackageTests
{
 [Fact]public void Loaded_models_and_financial_module_copies_match_the_explicit_package_manifest(){
  var path=Environment.GetEnvironmentVariable("IFM_OUTLOOK_QUALIFICATION_PACKAGE_MANIFEST")??throw new InvalidOperationException("Explicit package manifest required");
  using var doc=JsonDocument.Parse(File.ReadAllBytes(path));var root=doc.RootElement;var package=root.GetProperty("Package").GetString()!;var pins=new List<object>();
  foreach(var module in root.GetProperty("FinancialModules").EnumerateArray()){
   var expected=module.GetProperty("OrdinaryHash").GetString()!;var name=Path.GetFileName(module.GetProperty("OrdinaryPath").GetString()!);var loaded=Path.Combine(AppContext.BaseDirectory,name);Assert.True(File.Exists(loaded),loaded);var hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(loaded)));Assert.Equal(expected,hash);pins.Add(new{Path=loaded,Sha256=hash});
  }
  var types=new[]{typeof(TomasAI.IFM.Application.Backtesting.Control.BacktestingResidentSession),typeof(TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.MarketOutlookReadModel)};
  foreach(var type in types){var loaded=type.Assembly.Location;var expected=Path.Combine(package,Path.GetFileName(loaded));Assert.Equal(SHA256.HashData(File.ReadAllBytes(expected)),SHA256.HashData(File.ReadAllBytes(loaded)));}
  File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"exact-package-proof.json"),JsonSerializer.Serialize(new{Passed=true,Package=package,ManifestPath=path,ManifestSha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))),FinancialModules=pins,FinancialExecution=false}));
 }
}
