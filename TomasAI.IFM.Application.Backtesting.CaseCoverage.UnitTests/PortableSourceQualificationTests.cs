using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
namespace TomasAI.IFM.Application.Backtesting.CaseCoverage.UnitTests;
public sealed class PortableSourceQualificationTests
{
    sealed class PackageFact:FactAttribute{public PackageFact(){if(Environment.GetEnvironmentVariable("IFM_TEST_PORTABLE_CASE_DIRECTORY") is not{Length:>0})Skip="Requires retained actual portable package/CAS and pinned offline SDK tool; no application startup.";}}
    [PackageFact]
    public async Task Actual_package_requires_real_source_decoding_normal_seed_coverage_and_complete_raw_dependency_proof()
    {
        var directory=Environment.GetEnvironmentVariable("IFM_TEST_PORTABLE_CASE_DIRECTORY")!;var store=Environment.GetEnvironmentVariable("IFM_TEST_PORTABLE_CONTENT_STORE")!;
        using var package=await new PortableCasePackageLoader(new(536870912,2000000000,512,32)).LoadAsync(directory,contentStoreRoot:store);
        var resolved=new CasePackageResolver().Resolve(package);var decoder=Environment.GetEnvironmentVariable("IFM_TEST_OFFLINE_SOURCE_DECODER")!;
        var scratch=Path.Combine(Path.GetTempPath(),"ifm-source-qualification-"+Guid.NewGuid().ToString("N"));
        try
        {
            var result=await new PortableSourceCoverageQualifier().QualifyAsync(package,resolved,new(decoder,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(decoder))),TimeSpan.FromMinutes(20),scratch));
            var output=Environment.GetEnvironmentVariable("IFM_TEST_COVERAGE_RECEIPT");if(output is not null)await File.WriteAllTextAsync(output,result.ReadDocument().ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
            Assert.True(result.CoverageValidated,result.ReadDocument()["gates"]!.ToJsonString());Assert.Equal(package.RootSha256,result.PackageSha256);Assert.Equal(resolved.Sha256,result.ResolvedSha256);
        }
        finally{if(Directory.Exists(scratch))Directory.Delete(scratch,true);}
    }
    [PackageFact]
    public async Task Actual_SDK_rejects_declared_Mbp1_when_original_bytes_are_Mbp10()
    {
        var decoder=Environment.GetEnvironmentVariable("IFM_TEST_OFFLINE_SOURCE_DECODER")!;var path=Environment.GetEnvironmentVariable("IFM_TEST_ES_MARKET_ARCHIVE")!;
        var start=new ProcessStartInfo(decoder){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};start.ArgumentList.Add(path);start.ArgumentList.Add("DBN.Mbp1.v3");
        using var process=Process.Start(start)!;var stderr=process.StandardError.ReadToEndAsync();await process.WaitForExitAsync();Assert.Equal(2,process.ExitCode);Assert.Contains("Declared codec differs",await stderr);
    }
}
