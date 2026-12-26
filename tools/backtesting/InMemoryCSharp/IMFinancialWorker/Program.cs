using System.Collections.Immutable;
using System.Text.Json;
using Ifm.InMemoryCSharp;
using Ifm.SnapshotFinancialAggregateAdapter;
using Ifm.SnapshotFinancialLifecycleLaunch;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

// This entry only selects the existing owning financial runner plus supplied memory data.
// It cannot create a grant, fill, account balance, fake native readiness or a new broker route.
if(args.Length==2&&args[0]=="--seal-package")
{
    var sealedCode=FinancialPretradePackageSealer.Seal(args[1]);
    var manifestBytes=WorkerV2Files.Read(Path.GetFullPath(args[1]),16*1024*1024);
    using var package=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotConsumedPackage(
        new(Path.GetFullPath(args[1]),manifestBytes.Length,WorkerV2Files.Hash(manifestBytes)),"ApplicationLifecycle.Runtime.v1","BootstrapReady");
    var corePath=package.Manifest.AssemblySelection["TomasAI.IFM.Application.Api.Server.Core"];
    var core=package.Manifest.Files.Single(p=>p.Path==corePath);
    var probe=Ifm.SnapshotFinancialNormalRoot.FinancialRootReadinessDiagnostics.ProbeCoreAbi(core,package);
    Console.WriteLine(JsonSerializer.Serialize(new{CoreAbiProbe=probe,OwnerInstantiated=false,FinancialExecutionStarted=false},WorkerV2Files.Json));
    return sealedCode;
}
if(args.Length!=4||args[0]!="--run")throw new ArgumentException("--run lifecycle-launch.json exactSHA NEW-evidence.json");
RunMeasurement? measurement=null;
try
{
    var code=await FinancialLifecycleWorkerDispatch.RunPreparedInMemoryAsync(args,(input,envelope)=>
    {
        measurement=new RunMeasurement(WorkerV2Files.Within(envelope.Worker.ProtocolDirectory,args[3]+".im-metrics.json"));
        return Prepare(input,envelope);
    });
    if(measurement is not null)measurement.ExitCode=code;
    return code;
}
finally{if(measurement is not null)await measurement.DisposeAsync();}

static Func<FinancialPreparedWaveScope,ImmutableArray<FinancialPreparedWaveItem>> Prepare(
    FinancialPretradeChildInput input,FinancialOwnedInvocationEnvelope envelope)
{
    var startup=FinancialLifecycleLaunchRules.Read<FinancialAggregateStartupInput>(input.StartupInput,1048576);
    if(!startup.InMemoryPreparedReplay||startup.PreparedConfiguration is null)
        throw new InvalidDataException("IM.FINANCIAL.EXPLICIT_PREPARED_PROFILE_REQUIRED");
    WorkerV2Files.Verify(envelope.Worker.Case);
    var casePath=Path.GetFullPath(envelope.Worker.Case.Path);var root=Path.GetDirectoryName(casePath)!;
    using var document=JsonDocument.Parse(WorkerV2Files.Read(casePath,4*1024*1024));
    var manifests=document.RootElement.GetProperty("causalSourceManifests").EnumerateArray().ToArray();
    InputPin Original(string name,int maximum)
    {
        var entry=manifests.Single(m=>m.GetProperty("id").GetString()==name);
        var locator=entry.GetProperty("locator").GetString()??throw new InvalidDataException("IM.FINANCIAL.INPUT_LOCATOR_REQUIRED");
        if(Path.IsPathRooted(locator)||locator.Split(['/', '\\']).Any(p=>p is "." or ".."))
            throw new InvalidDataException("IM.FINANCIAL.INPUT_LOCATOR_NOT_RELATIVE");
        var path=WorkerV2Files.Within(root,Path.GetFullPath(Path.Combine(root,locator)));
        return new(path,entry.GetProperty("contentSha256").GetString()!,maximum);
    }
    var context=PreparedContextLoader.Load(new InputPin(casePath,envelope.Worker.Case.Sha256,4*1024*1024),
        Original("complete-future-tape.json",8*1024*1024),
        new Dictionary<string,InputPin>{{"Raw.DBN",Original("Raw.DBN",1024*1024)},
                                      {"calibration.json",Original("calibration.json",1024*1024)}},
        e=>e.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("IM.FINANCIAL.SNAPSHOT_REQUIRED"));
    var publicationPin=startup.PreparedMarketPublications??throw new InvalidDataException("IM.FINANCIAL.PREPARED_PUBLICATIONS_REQUIRED");
    var publications=PreparedPublicationDataset.Load(new InputPin(publicationPin.Path,publicationPin.Sha256,8*1024*1024),context);
    var wave=new PreparedWave(context,publications:publications);
    return scope=>FinancialSchedule.Prepare(wave,scope);
}
