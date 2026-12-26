using TomasAI.IFM.Application.Backtesting.CaseEquivalence;
public sealed class AuthoredFirstCaseProfileTests
{
 [Fact]public void Reviewable_first_case_strict_profile_binds_exact_assertions_without_invented_normalizers()
 {var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null&&!Directory.Exists(Path.Combine(d.FullName,".artifacts/w02-contracts/morning-bull-profit-w05-profiles-v1")))d=d.Parent;Assert.NotNull(d);var root=Path.Combine(d!.FullName,".artifacts/w02-contracts/morning-bull-profit-w05-profiles-v1");var bytes=File.ReadAllBytes(Path.Combine(root,"equivalence-profile.json"));_=new BusinessEquivalence(bytes,BusinessEquivalence.Hash(bytes),File.ReadAllBytes(Path.Combine(root,"assertions.json")));using var doc=System.Text.Json.JsonDocument.Parse(bytes);foreach(var name in new[]{"idDefinitions","idReferences","exclusions","floatTolerances"})Assert.Equal(0,doc.RootElement.GetProperty(name).GetArrayLength());}
}
