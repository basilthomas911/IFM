using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotNativeEpochSdkProbe;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length==2&&args[0]=="--author"){Console.WriteLine(NativeEpochSdkAuthor.Write(args[1]));return 0;}
if(args.Length!=4)throw new ArgumentException("<invocation.json> <rawSHA> <root-admission.json> <NEW result.json>");
var raw=WorkerV2Files.Read(Path.GetFullPath(args[0]),1048576);if(WorkerV2Files.Hash(raw)!=args[1])throw new InvalidDataException("NATIVE.SDK.REQUEST_PIN");WorkerV2Files.RejectDuplicateProperties(raw);
var input=JsonSerializer.Deserialize<NativeEpochSdkInvocation>(raw,WorkerV2Files.Json)??throw new InvalidDataException("NATIVE.SDK.REQUEST_NULL");
var ab=WorkerV2Files.Read(Path.GetFullPath(args[2]),65536);WorkerV2Files.RejectDuplicateProperties(ab);var admission=JsonSerializer.Deserialize<NativeEpochSdkAdmission>(ab,WorkerV2Files.Json)??throw new InvalidDataException("NATIVE.SDK.ADMISSION_NULL");NativeEpochSdkGuards.Require(input,admission,args[1]);
var pin=new WorkerPinnedFile(Path.GetFullPath(args[2]),ab.Length,WorkerV2Files.Hash(ab));var output=Path.GetFullPath(args[3]);WorkerV2Files.Within(input.Request.MutableDirectory,output);if(File.Exists(output))throw new IOException("NATIVE.SDK.FRESH_OUTPUT_REQUIRED");
var result=await NativeEpochSdkOperation.RunAsync(input,pin);await using(var f=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){await JsonSerializer.SerializeAsync(f,result,new JsonSerializerOptions{WriteIndented=true});await f.FlushAsync();f.Flush(true);}return result.Passed?0:2;
