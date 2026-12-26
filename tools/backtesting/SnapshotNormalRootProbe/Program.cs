using System.Text.Json;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Shared.Workloads;

if (args.Length is not (1 or 2 or 3) || File.Exists(args[0]) || args.Length == 3 && args[2] != "ClosedAuditRoot") throw new ArgumentException("New receipt path, optional sealed profile, optional ClosedAuditRoot required.");
var config = new ConfigurationManager();
config[TradingWorkloadPolicy.ConfigurationKey] = TradingWorkloadPolicy.DailyFuturesProfile;
NormalAuditComponentConfiguration.ApplyProviders(config,new(false));
object? profilePin = new { ExternalProviderMode="Disabled", FmpCredentialPresent=!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FMP_API_KEY")) };
if (args.Length >= 2)
{
    var bytes = File.ReadAllBytes(args[1]);
    using var profile = JsonDocument.Parse(bytes);
    var audit = profile.RootElement.GetProperty("audit");
    string[] keys = ["MaximumItems", "MaximumBytes", "MaximumEvaluations", "MaximumTrackingBytes", "MaximumDiagnostics", "AppendTimeoutMilliseconds", "AppendJoinTimeoutMilliseconds", "ShutdownTimeoutMilliseconds"];
    foreach (var key in keys) config["AppSettings:EsDailySnapshot:Audit:" + key] = audit.GetProperty(char.ToLowerInvariant(key[0]) + key[1..]).GetRawText();
    var transport = profile.RootElement.GetProperty("transportLimits");
    config["AppSettings:EsDailySnapshot:MaximumBytes"] = transport.GetProperty("maximumSnapshotBytes").GetRawText();
    config["AppSettings:EsDailySnapshot:MaximumDepth"] = transport.GetProperty("maximumDepth").GetRawText();
    config["AppSettings:EsDailySnapshot:MaximumCollectionCount"] = transport.GetProperty("maximumCollectionCount").GetRawText();
    profilePin = new { Path = Path.GetFullPath(args[1]), Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), Bytes = bytes.Length };
}
var services = new ServiceCollection();
using var injector = new Container();
services.AddSimpleInjector(injector, options => options.DisposeContainerWithServiceProvider = false);
services.AddSingleton<IConfiguration>(config); services.AddSingleton(config); services.AddLogging();
var now = TimeProvider.System.GetUtcNow();
services.AddEsDailySnapshotNonfinancialRole(new("Controlled.NormalRoot.Component.v1", "IFM.Controlled", "Scope.1",
    "ES20270319", new DateOnly(2026, 12, 21), "UTC.Physical", now.AddMinutes(2), TimeSpan.FromMinutes(2),
    TimeSpan.FromSeconds(1), 8, 8, 4, 4 * 1024 * 1024), TimeProvider.System, _ => throw new InvalidOperationException("No evaluation authorized"));
string phase = "PublicRootRegistration"; object? resolved = null; string? error = null; string? stack = null;
object? idleAudit = null;
object? auditReadRestriction = null;
NormalQualificationBoundary? boundary = null;
try
{
    boundary = args.Length == 3
        ? NormalQualificationBoundary.RegisterNormalAuditRoot(services, config, NullLogger.Instance, new ControlledEnvironment(), TimeProvider.System, injector)
        : NormalQualificationBoundary.RegisterNormalRoot(services, config, NullLogger.Instance, new ControlledEnvironment(), TimeProvider.System, injector);
    phase = "RestrictedFacadeConstruction";
    await using var facade = boundary.Build(services);
    phase = "ActualNormalConsumerResolution";
    var consumer = facade.Consumer;
    phase = "ActualNormalIngressResolution";
    var ingress = facade.Ingress;
    phase = "TypedNormalBindingInspection";
    resolved = facade.InspectBindings();
    auditReadRestriction = new { Bound = facade.HasClosedAuditReadRestriction, Attempts = facade.DeniedPortfolioReadAttempts };
    if (args.Length >= 2)
    {
        phase = "ActualNormalIdleAuditLifecycle";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        idleAudit = await facade.ProbeIdleAuditLifecycleAsync(deadline.Token);
    }
    phase = "ResolvedWithoutEvaluation";
}
catch (Exception failure) { error = failure.GetType().FullName + ": " + failure.Message; stack = failure.StackTrace; }
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
File.WriteAllText(args[0], JsonSerializer.Serialize(new { schema = "IFM.SP11b.NormalPublicRootProbe.v1", phase, resolved, idleAudit, auditReadRestriction, profilePin, error, stack,
    workload = config[TradingWorkloadPolicy.ConfigurationKey], configurationKeys = config.AsEnumerable().Select(x => x.Key).ToArray(),
    deferred = boundary?.Deferred, denied = boundary?.Denied, descriptors = services.Count,
    hostedDescriptorsRemaining = services.Count(s => typeof(IHostedService).IsAssignableFrom(s.ServiceType)),
    scope = "Actual public normal root, controlled workload-only configuration; no environment/secrets/host start/Evaluate/DB/feed/financial/lifecycle invocation. Failures remain explicit, never replaced with fake subroot." }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(phase + (error is null ? ": PASS" : ": " + error));
return error is null ? 0 : 2;

sealed class ControlledEnvironment : IHostEnvironment
{
    public string EnvironmentName { get; set; } = "Development";
    public string ApplicationName { get; set; } = "IFM.NormalRoot.Component";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
