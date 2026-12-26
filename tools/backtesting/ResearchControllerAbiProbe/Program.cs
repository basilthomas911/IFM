using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
if(args.Length!=2)throw new ArgumentException("<controller entry.dll> <NEW-proof.json>");
var path=Path.GetFullPath(args[0]);using var context=new RoleContext(path);var assembly=context.LoadFromAssemblyPath(path);var type=assembly.GetType("Ifm.SnapshotControllerProbe.PrivateControllerRun",true)!;var prepared=new List<string>();
foreach(var name in new[]{"ExecuteAsync","RunOwnedAsync","DriveAsync"}){
 var method=type.GetMethod(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)??throw new MissingMethodException(name);
 RuntimeHelpers.PrepareMethod(method.MethodHandle);prepared.Add(type.FullName+"."+method.Name);
 if(method.GetCustomAttribute<AsyncStateMachineAttribute>()is{} async){var move=async.StateMachineType.GetMethod("MoveNext",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)??throw new MissingMethodException(name+".MoveNext");RuntimeHelpers.PrepareMethod(move.MethodHandle);prepared.Add(async.StateMachineType.FullName+".MoveNext");}
}
var result=new{Schema="SP15.ActualControllerAsyncAbiPreparation.v1",Controller=path,Sha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))),PreparedMethods=prepared,MethodsInvoked=0,PrivateInfrastructureStarted=false,StrategyInvoked=false,Scope="Actual role dependency resolution and JIT member binding only; no controller method invoked"};
using(var output=new FileStream(Path.GetFullPath(args[1]),FileMode.CreateNew,FileAccess.Write))JsonSerializer.Serialize(output,result);Console.WriteLine("Actual controller async state-machine member preparation PASS; no methods invoked.");
sealed class RoleContext(string entry):AssemblyLoadContext(true),IDisposable{
 readonly AssemblyDependencyResolver resolver=new(entry);
 protected override Assembly? Load(AssemblyName name){var path=resolver.ResolveAssemblyToPath(name);return path is null?null:LoadFromAssemblyPath(path);}
 public void Dispose()=>Unload();
}
