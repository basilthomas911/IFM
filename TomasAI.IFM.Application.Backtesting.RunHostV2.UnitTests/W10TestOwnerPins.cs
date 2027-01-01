using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
internal static class W10TestOwnerPins
{
 static readonly object Gate=new();static bool verified;
 public static void Require()
 {
#if SUPERVISED_CANDIDATE
  lock(Gate)
  {
   if(verified)return;
   var path=Environment.GetEnvironmentVariable("IFM_W10_TEST_OWNER_PINS")??throw new InvalidDataException("Candidate test owner pins required before effects.");
   var pins=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes(path))!;
   foreach(var pin in pins)
   {
    var assembly=Assembly.Load(new AssemblyName(pin.Key));var actual=Path.GetFullPath(assembly.Location);
    Assert.Equal(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),Path.GetDirectoryName(actual),ignoreCase:true);
    Assert.Equal(pin.Value,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(actual))));
   }
   var proofPath=Environment.GetEnvironmentVariable("IFM_W10_TEST_OWNER_PROOF")??throw new InvalidDataException("Candidate owner proof path required.");
   using var output=new FileStream(proofPath,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
   JsonSerializer.Serialize(output,new{Scope="SelectedWorkerComponentOwnersBeforeFixtureEffects_NoStartupOrHistoryQualification",VerifiedOwners=pins,NormalApplicationStarted=false,FullLifecycleExecuted=false});output.Flush(true);
   verified=true;
  }
#endif
 }
}
