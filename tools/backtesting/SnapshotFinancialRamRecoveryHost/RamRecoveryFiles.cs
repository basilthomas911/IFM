using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialRamRecoveryHost;

// Retained recovery packets and output remain subject to the run's existing W04 owner policy.
internal static class RamRecoveryFiles
{
 public static void Verify(WorkerPinnedFile pin)=>NormalEffectAccess.Run("owned-file",pin.Path,"read",()=>WorkerV2Files.Verify(pin));
 public static byte[] Read(string path,long limit)=>NormalEffectAccess.Run("owned-file",path,"read",()=>WorkerV2Files.Read(path,limit));
 public static T ReadJson<T>(string path,long limit)=>NormalEffectAccess.Run("owned-file",path,"read",()=>WorkerV2Files.ReadJson<T>(path,limit));
 public static void WriteImmutable<T>(string path,T value)=>NormalEffectAccess.Run("owned-file",path,"write",()=>WorkerV2Files.WriteImmutable(path,value));
 public static bool Exists(string path)=>NormalEffectAccess.Run("owned-file",path,"read",()=>File.Exists(path));
 public static FileAttributes Attributes(string path)=>NormalEffectAccess.Run("owned-file",path,"read",()=>File.GetAttributes(path));
 public static bool DirectoryExists(string path)=>NormalEffectAccess.Run("owned-file",path,"read",()=>Directory.Exists(path));
 public static void CreateDirectory(string path)=>NormalEffectAccess.Run("owned-file",path,"write",()=>{Directory.CreateDirectory(path);});
}
