using Ifm.FinancialPretradeOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length>0&&args[0]=="--validate-lifecycle-packages")
{
 if(args.Length!=4)throw new ArgumentException("--validate-lifecycle-packages reviewed-admission.json exactSHA privatePG-owner.json");
 var admission=Path.GetFullPath(args[1]);var a=WorkerV2Files.Read(admission,1048576);if(WorkerV2Files.Hash(a)!=args[2])throw new InvalidDataException("FINANCIAL.LIFECYCLE.OWNER.ADMISSION_PIN");
 var configuration=Path.GetFullPath(args[3]);var c=WorkerV2Files.Read(configuration,65536);
 _=Ifm.SnapshotFinancialLifecycleOwner.FinancialLifecycleOwnerRunner.Validate(new(admission,a.Length,args[2]),new(configuration,c.Length,WorkerV2Files.Hash(c)));
 Console.WriteLine("Lifecycle packages and infrastructure metadata validated; no infrastructure, application or financial owner started.");return 0;
}
if(args.Length>0&&args[0]=="--lifecycle")
{
 if(args.Length!=5)throw new ArgumentException("--lifecycle reviewed-admission.json exactSHA privatePG-owner.json NEW-evidence.json");
 var admission=Path.GetFullPath(args[1]);var a=WorkerV2Files.Read(admission,1048576);if(WorkerV2Files.Hash(a)!=args[2])throw new InvalidDataException("FINANCIAL.LIFECYCLE.OWNER.ADMISSION_PIN");
 var configuration=Path.GetFullPath(args[3]);var c=WorkerV2Files.Read(configuration,65536);
 return await Ifm.SnapshotFinancialLifecycleOwner.FinancialLifecycleOwnerRunner.RunAsync(new(admission,a.Length,args[2]),new(configuration,c.Length,WorkerV2Files.Hash(c)),Path.GetFullPath(args[4]),CancellationToken.None,PretradeAccessAuthor.Author);
}
if(args.Length==3&&args[0]=="--validate-packages"){var p=Path.GetFullPath(args[1]);var b=WorkerV2Files.Read(p,1048576);if(WorkerV2Files.Hash(b)!=args[2])throw new InvalidDataException("PRETRADE.OWNER.ADMISSION_PIN");FinancialPretradeOwnerRunner.ValidatePackages(new(p,b.Length,args[2]));Console.WriteLine("Pretrade packages validated; no configuration, infrastructure or application started.");return 0;}
if(args.Length!=4)throw new ArgumentException("admission.json exactSHA privatePG-owner.json NEW-evidence.json");var path=Path.GetFullPath(args[0]);var bytes=WorkerV2Files.Read(path,1048576);if(WorkerV2Files.Hash(bytes)!=args[1])throw new InvalidDataException("PRETRADE.OWNER.ADMISSION_PIN");var config=Path.GetFullPath(args[2]);var input=WorkerV2Files.Read(config,65536);return await FinancialPretradeOwnerRunner.RunAsync(new(path,bytes.Length,args[1]),new(config,input.Length,WorkerV2Files.Hash(input)),Path.GetFullPath(args[3]),CancellationToken.None);
