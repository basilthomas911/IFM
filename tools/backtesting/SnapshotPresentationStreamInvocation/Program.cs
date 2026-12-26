using Ifm.SnapshotPresentationStreamOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length!=4||args[0]!="--execute"||File.Exists(args[3]))throw new ArgumentException("--execute exact-invocation.json SHA256 NEW-evidence.json");
var path=Path.GetFullPath(args[1]);var bytes=WorkerV2Files.Read(path,1048576);var pin=new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes));if(pin.Sha256!=args[2])throw new InvalidDataException("PRESENTATION.INVOCATION.PIN");
var result=await PresentationInvocationRunner.ExecuteAsync(pin,CancellationToken.None);WorkerV2Files.WriteImmutable(Path.GetFullPath(args[3]),result);return PresentationInvocationRunner.Successful(result)?0:2;
