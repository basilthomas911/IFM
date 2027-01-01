using TomasAI.IFM.Application.Backtesting.Control;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ifm.SnapshotRamQualificationAuthoring;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseResources;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 internal static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true,Converters={new JsonStringEnumConverter(allowIntegerValues:true)}};
 static CaseAccessSession? access;
 static RamQualificationInvocation invocation=null!;
 static bool financialEntered;
 static object? retainedOwner;
 public static async Task<int> Main(string[] args)
 {
  if(args.Length==10&&args[0]=="--author")return Author(args);
  if(args.Length==10&&args[0]=="--author-stonex")return AuthorStoneX(args);
  if(args.Length==10&&args[0]=="--author-stonex-reentry")return AuthorStoneX(args);
  if(args.Length==4&&args[0]=="--preview-stonex")return await PreviewStoneXAsync(args[1],args[2],args[3]);
  if(args.Length==4&&args[0]=="--preview-morning-bull")return await PreviewStoneXAsync(args[1],args[2],args[3],morningBull:true);
  if(args.Length==4&&args[0]=="--prepare-current-morning-bull")return PrepareCurrentMorningBull(args[1],args[2],args[3]);
  if(args.Length==3&&args[0]=="--inspect-runtime")return await InspectRuntimeAsync(args[1],args[2]);
  if(args.Length!=2)throw new ArgumentException("invocation.json sha256");
  var input=WorkerV2Files.Read(Path.GetFullPath(args[0]),1048576);
  if(WorkerV2Files.Hash(input)!=args[1])throw new InvalidDataException("RAM.INVOCATION_PIN_CHANGED");
  invocation=JsonSerializer.Deserialize<RamQualificationInvocation>(input,Json)??throw new InvalidDataException("Invocation required.");
  if(invocation.Version!=1||invocation.Mode is not("setup" or "recover" or "profit" or "stonex-monitor" or "stonex-reentry")||invocation.RunId==Guid.Empty||invocation.SourceEpoch==Guid.Empty||
   invocation.Generation<1||invocation.PreparedSessionId==Guid.Empty||invocation.MaximumSeconds is <1 or >120||!Path.IsPathFullyQualified(invocation.OutputDirectory))
   throw new InvalidDataException("RAM.EXACT_BOUNDED_INVOCATION_REQUIRED");
  WorkerV2Files.Verify(invocation.AccessPolicy);
  var policy=WorkerV2Files.ReadJson<CaseAccessPolicy>(invocation.AccessPolicy.Path,1048576);
  if(policy.Subject.RunId!=invocation.RunId||policy.Subject.Generation!=invocation.Generation)throw new InvalidDataException("RAM.ACCESS_SUBJECT_MISMATCH");
  using var ownerLifetime=new CancellationTokenSource();
  access=new(policy,()=>ownerLifetime.Token.ThrowIfCancellationRequested());NormalEffectAccess.Install(access);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  NormalEffectAccess.Run("owned-file",invocation.OutputDirectory,"write",()=>CaseOwnedResourceBackend.EnsurePrivateDirectory(invocation.OutputDirectory));
  ConfigureNatsAudit();
  using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(invocation.MaximumSeconds));
  try{return invocation.Mode switch{"setup"=>await SetupAsync(deadline.Token),"profit"=>await ProfitAsync(deadline.Token),"recover"=>await RecoverAsync(deadline.Token),"stonex-monitor" or "stonex-reentry"=>await StoneXMonitorAsync(deadline.Token),_=>throw new InvalidDataException()};}
  catch(Exception error){
   if(error is BacktestingResidentFinancialScopeCreationFailure failed)retainedOwner=failed.Scope;
   object? status=null;object? audit=null;
   try{status=(retainedOwner as IBacktestingResidentFinancialScope)?.FinancialStatus;}catch(Exception diagnostic){try{Console.Error.WriteLine("RAM_PRIVATE_STATUS_DIAGNOSTIC_FAILURE "+diagnostic);}catch{}}
   try{audit=access?.Snapshot();}catch(Exception diagnostic){try{Console.Error.WriteLine("RAM_PRIVATE_AUDIT_DIAGNOSTIC_FAILURE "+diagnostic);}catch{}}
   var failure=new{Contract="RAM.QualificationFailure.v1",invocation.Mode,invocation.RunId,FinancialStartEntered=financialEntered,
    Failure=error.ToString(),FinancialStatus=status,Access=audit,ResourcesRetained=financialEntered,DevelopmentStarted=false,StrategyReplay=false};
   // stderr is already redirected to the parent's private owned launch log. A denied actuator
   // closes guarded file admission; failure reporting must not terminate or dispose a material owner.
   try{Console.Error.WriteLine("RAM_PRIVATE_ORIGINAL_FAILURE "+JsonSerializer.Serialize(failure,Json));Console.Error.Flush();}catch{}
   try{Write("failure.json",failure);}catch(Exception diagnostic){try{Console.Error.WriteLine("RAM_PRIVATE_FAILURE_PACKET_WRITE_DENIED "+diagnostic);Console.Error.Flush();}catch{}}
   if(financialEntered){await Task.Delay(Timeout.InfiniteTimeSpan);GC.KeepAlive(retainedOwner);}return 2;
  }
 }
}

