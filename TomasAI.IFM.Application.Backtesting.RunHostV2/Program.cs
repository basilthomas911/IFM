using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

if(args.Length==1&&args[0]=="--inspect-platform-runtime")return PlatformRuntimeInspection.Run();
if(args.Length!=2||args[0]!="--backtesting-worker-v2")throw new ArgumentException("Expected --backtesting-worker-v2 <owned invocation>.");
using var kernel=new WorkerV2Kernel(Path.GetFullPath(args[1]));
if(!string.Equals(Path.GetFullPath(kernel.Invocation.WorkerAssembly.Path),Path.GetFullPath(typeof(ReplayWorkerRun).Assembly.Location),StringComparison.OrdinalIgnoreCase))
    throw new InvalidDataException("WORKER.V2.ACTUAL_ASSEMBLY_PIN_REQUIRED");
using var binding=WorkerEpochProtocolScope.Install(kernel);
using var controlLifetime=new CancellationTokenSource();
var commands=kernel.RunCommandsAsync(controlLifetime.Token);
_ = commands.ContinueWith(_=>kernel.Seal("CONTROL_CHANNEL_FAILED"),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
int result=1;
try
{
    if(kernel.Invocation.ExecutionMode==WorkerV2ExecutionMode.ProtocolQualificationOnly)
    {
        // This branch never constructs normal DI, the application, a native child, or a financial store.
        var evidence=JsonSerializer.SerializeToUtf8Bytes(new{Version=2,kernel.RunId,kernel.Generation,Scope="ProtocolQualificationOnly",NormalApplicationStarted=false,RuntimeServicesStarted=false,NativeReplayStarted=false});
        WorkerV2Files.WriteImmutableBytes(kernel.FileAt("protocol-readiness.json"),evidence);
        kernel.MarkReady(WorkerV2Files.Hash(evidence));await kernel.WaitForShutdownAsync(CancellationToken.None);kernel.ProtocolJoined();result=0;
    }
    else
    {
        using var effectAccess=await CaseAccessComposition.LoadAsync(kernel.Invocation,()=>kernel.RequireAsync(WorkerEpochEffect.DispatchEstablished,CancellationToken.None).GetAwaiter().GetResult(),kernel.StartupCancellation,kernel.PhysicalSupervision?.Owner??throw new InvalidDataException("WORKER.V2.SUPERVISION_REQUIRED"));
        effectAccess.InstallProcessOwner();
        var invocation=await ReplayWorkerInvocationGuard.ValidateAsync(kernel.Invocation.NormalInvocation.Path);
        var options=new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,Converters={new HarnessCaseConverter()}};
        var preset=JsonSerializer.Deserialize<ReplayApplicationPreset>(WorkerV2Files.Read(invocation.StrategyPresetPath),options)??throw new InvalidDataException("WORKER.V2.PRESET_REQUIRED");
        var sources=await ReplayFrozenSessionSource.ReadAsync(invocation.SourceManifestPath,kernel.StartupCancellation);
        await using var history=await VerifiedReplayArchive.OpenAsync(preset.HistoricalManifest.Path,preset.HistoricalManifest.Bytes,preset.HistoricalManifest.Sha256,kernel.StartupCancellation);
        using var channel=new ReplayWorkerCommandChannel(invocation);
        var run=new ReplayWorkerRun(invocation,preset,sources,channel);
        result=await ReplayApplicationHost.RunAsync(invocation.SourceManifestPath,invocation.TargetManifestPath,invocation.GenerationMetadataPath,
            Path.Combine(invocation.MutableDirectory,"worker-execution.json"),preset.HistoricalManifest.Path,run);
        WorkerV2Files.WriteImmutable(kernel.FileAt("environment-access-final.json"),effectAccess.Session.Snapshot());
        effectAccess.Session.RequireNoViolations();
        var physical=kernel.PhysicalSupervision??throw new InvalidDataException("WORKER.V2.SUPERVISION_REQUIRED");
        if(!await physical.Owner.JoinAsync())throw new InvalidDataException("WORKER.V2.SUPERVISION_EFFECT_UNJOINED");
        if(physical.Owner.Snapshot().Failure is{} failed)throw new TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionException(failed.Code);
        kernel.NormalCompleted(result==0);
        using var linger=CancellationTokenSource.CreateLinkedTokenSource(physical.Owner.CleanupToken);
        linger.CancelAfter(TimeSpan.FromSeconds(physical.Owner.Profile.CleanupSeconds));
        try{await kernel.WaitForShutdownAsync(linger.Token);}catch(OperationCanceledException)when(linger.IsCancellationRequested){result=1;}
    }
}
catch(Exception error)
{
    kernel.Seal("WORKER_FAILURE");
    try{var audit=CaseAccessComposition.RequireProcessOwner(kernel.Invocation);WorkerV2Files.WriteImmutable(kernel.FileAt("environment-access-failure.json"),audit.Session.Snapshot());}
    catch(TomasAI.IFM.Application.Backtesting.CaseAccess.CaseAccessException missing)when(missing.Code=="ACCESS.NORMAL_POLICY.PROCESS_NOT_BOUND"){}
    WorkerV2Files.WriteImmutable(kernel.FileAt("worker-failure.json"),new{Version=2,kernel.RunId,kernel.Generation,Code=error is TomasAI.IFM.Application.Backtesting.CaseAccess.CaseAccessException accessFailure?accessFailure.Code:error is TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionException budgetFailure?budgetFailure.Code:kernel.PhysicalSupervision?.Owner.Snapshot().Failure?.Code??"WORKER.V2.FAILURE",Type=error.GetType().Name});result=1;
}
finally
{
    await controlLifetime.CancelAsync();
    try{await commands.WaitAsync(TimeSpan.FromSeconds(kernel.PhysicalSupervision?.Owner.Profile.JoinSeconds??5));}catch(OperationCanceledException)when(controlLifetime.IsCancellationRequested){}catch{result=1;}
    kernel.PublishExit(result==0?"WORKER.V2.EXITED":"WORKER.V2.FAILED");
}
return result;

