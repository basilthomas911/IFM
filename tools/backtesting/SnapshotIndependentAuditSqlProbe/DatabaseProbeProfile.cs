using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
/// <summary>Closed component policy; these bytes are separately pinned in Root admission.</summary>
public static class DatabaseProbeProfile
{
 public static byte[] Bytes=>JsonSerializer.SerializeToUtf8Bytes(new{schemaVersion=1,profileId="OwnedEstablishedDatabase.Component.v1",totalAttemptPhysicalSeconds=40,cleanupReservePhysicalSeconds=15,fixturePreparationBudget=new{value=10,unit="Seconds"},limits=new{phaseTimeout=new{value=20,unit="Seconds"},ioTimeout=new{value=5,unit="Seconds"},noProgressTimeout=new{value=10,unit="Seconds"},cleanupTimeout=new{value=10,unit="Seconds"},joinTimeout=new{value=5,unit="Seconds"},queueItems=64,queueBytes=4194304,inFlight=8,processMemoryBytes=4294967296L,databasePoolConnections=4,diskBytes=10737418240L,originalRetentionBytes=5368709120L,temporaryBytes=1073741824L,freeSpaceReserveBytes=134217728,pageItems=128,responseBytes=4194304,consoleLines=100,startupCausalReceiptLimit=64,defaultCausalReceiptLimit=64},chart=new{inFlight=1,databaseConnections=1,pagePoints=100,pollPhysicalMilliseconds=1000,maximumCharts=1,maximumSeries=1,pointsPerSeries=100,totalPoints=100,plotBytes=10000,metadataBytes=1000}});
 public static string Sha256=>WorkerV2Files.Hash(Bytes);
 public static SupervisionProfile Create()=>SupervisionProfile.Read(Bytes,Sha256);
}
