using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialNormalRoot;
internal static class FinancialRootProfileConfiguration
{
 public static void Install(IServiceCollection services,ConfigurationManager config,SnapshotRuntimeProfileBinding profile,
  WorkerPinnedFile originalClock,SnapshotFinancialClock businessClock,TimeProvider physicalClock)
 {
  var audit=profile.Manifest.Audit??throw new InvalidDataException("FINANCIAL.ROOT.EXPLICIT_AUDIT_LIMITS_REQUIRED");
  var payload=profile.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.ROOT.EXPLICIT_PAYLOAD_LIMITS_REQUIRED");
  if(audit.MaximumItems<=0||audit.MaximumBytes<=0||audit.MaximumEvaluations<=0||audit.MaximumTrackingBytes<=0||audit.MaximumDiagnostics<=0||
   audit.AppendTimeoutMilliseconds<=0||audit.AppendTimeoutMilliseconds>profile.Resources.IoSeconds*1000||audit.AppendJoinTimeoutMilliseconds<=0||
   audit.AppendJoinTimeoutMilliseconds>profile.Resources.JoinSeconds*1000||audit.ShutdownTimeoutMilliseconds<=audit.AppendJoinTimeoutMilliseconds||
   audit.ShutdownTimeoutMilliseconds>profile.Resources.CleanupSeconds*1000||audit.MaximumBytes>profile.Resources.ProcessMemoryBytes/2)
   throw new InvalidDataException("FINANCIAL.ROOT.ORIGINAL_AUDIT_BUDGET_REQUIRED");
  foreach(var pair in new Dictionary<string,long>{["MaximumItems"]=audit.MaximumItems,["MaximumBytes"]=audit.MaximumBytes,["MaximumEvaluations"]=audit.MaximumEvaluations,
   ["MaximumTrackingBytes"]=audit.MaximumTrackingBytes,["MaximumDiagnostics"]=audit.MaximumDiagnostics,["AppendTimeoutMilliseconds"]=audit.AppendTimeoutMilliseconds,
   ["AppendJoinTimeoutMilliseconds"]=audit.AppendJoinTimeoutMilliseconds,["ShutdownTimeoutMilliseconds"]=audit.ShutdownTimeoutMilliseconds})
   config["AppSettings:EsDailySnapshot:Audit:"+pair.Key]=pair.Value.ToString(CultureInfo.InvariantCulture);
  services.AddSingleton(new EsDailyCanonicalLimits(payload.MaximumDepth,payload.MaximumSnapshotBytes,payload.MaximumCollectionCount));
  var bytes=WorkerV2Files.Read(originalClock.Path,1048576);if(bytes.LongLength!=originalClock.Bytes||WorkerV2Files.Hash(bytes)!=originalClock.Sha256)throw new InvalidDataException("FINANCIAL.ROOT.CLOCK_PIN_CHANGED");
  WorkerV2Files.RejectDuplicateProperties(bytes);var mapping=JsonSerializer.Deserialize<EsDailyClockMapping>(bytes,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.ROOT.CLOCK_REQUIRED");
  new SnapshotScenarioClock(mapping).RequireFinancialIdentity();
  if(physicalClock is TomasAI.IFM.Shared.Time.IMessageClockIdentity||businessClock.ClockDomainId!=mapping.ScenarioDomain)
   throw new InvalidDataException("FINANCIAL.ROOT.PHYSICAL_AND_BUSINESS_CLOCKS_MUST_REMAIN_DISTINCT");
  services.AddSingleton<IEsDailySnapshotPhysicalClock>(new PhysicalClock(physicalClock,mapping));
 }
 sealed class PhysicalClock(TimeProvider physical,EsDailyClockMapping mapping):IEsDailySnapshotPhysicalClock
 {public string PhysicalClockDomain=>mapping.PhysicalDomain;public long PhysicalNowNs()=>checked((physical.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);public EsDailyClockMapping Mapping=>mapping;}
}
