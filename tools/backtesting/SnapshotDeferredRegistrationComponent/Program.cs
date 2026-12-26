using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

if (args.Length != 1 || File.Exists(args[0])) throw new ArgumentException("New receipt required");
var output = Path.GetFullPath(args[0]);
var ledgerDirectory = Path.Combine(Path.GetDirectoryName(output)!, "must-not-be-created-ledger");
if (Directory.Exists(ledgerDirectory)) throw new InvalidOperationException("Fresh absent ledger root required");
var config = new ConfigurationManager();
config["TradeBroker:Emulator:LedgerPath"] = Path.Combine(ledgerDirectory, "ledger.json");
config["TradeBroker:Emulator:AccountAlias"] = "IFM-EMULATOR-TEST-REGISTRATION-ONLY";
var services = new ServiceCollection();
using var injector = new Container();
var passed = new List<string>();
void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); passed.Add(name); }
var flags = BindingFlags.NonPublic | BindingFlags.Static;
var cacheMethod = typeof(CoreServiceRegistration).GetMethod("RegisterCachingAndSerialization", flags)!;
var brokerMethod = typeof(CoreServiceRegistration).GetMethod("RegisterTradeBrokerEmulator", flags)!;
cacheMethod.Invoke(null, [services, config, NullLogger.Instance, null, injector, false]);
var cache = services.Single(d => d.ServiceType == typeof(IDistributedCache));
Check(cache.Lifetime == ServiceLifetime.Singleton, "cache_original_singleton_lifetime");
Check(cache.ImplementationFactory is not null && cache.ImplementationInstance is null, "actual_cache_registration_retains_factory_not_instance");
Check(cache.ImplementationType is null, "cache_constructor_not_run_during_registration");
brokerMethod.Invoke(null, [injector, config, NullLogger.Instance]);
var ledger = injector.GetCurrentRegistrations().Single(p => p.ServiceType == typeof(IEmulatorLedgerStore));
Check(ledger.Lifestyle == Lifestyle.Singleton, "ledger_original_singleton_lifetime");
Check(!Directory.Exists(ledgerDirectory), "actual_broker_registration_did_not_create_ledger_directory_or_owner_lock");
Check(!injector.IsLocked, "inspection_did_not_resolve_or_verify_container");
Check(injector.GetCurrentRegistrations().Any(p => p.ServiceType == typeof(EmulatorScenario)), "original_scenario_registration_retained");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output, JsonSerializer.Serialize(new { schema = "IFM.SP11b.DeferredInfrastructureRegistration.v1", passed, count = passed.Count,
    ledgerDirectoryStillAbsent = !Directory.Exists(ledgerDirectory),
    scope = "Invoked actual private normal cache+broker registration methods. No public root, cache/ledger resolution, host, network client, financial action, database, strategy or lifecycle. Constructor arguments unchanged; construction deferred to singleton resolution." }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"PASS {passed.Count}");
