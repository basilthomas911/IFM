using Ifm.SnapshotNormalQualification;
using System.Security.Cryptography;
using Ifm.SnapshotPresentationStreamOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length==3&&args[0]=="--validate-components"){var raw=WorkerV2Files.Read(args[1],1048576);var p=new WorkerPinnedFile(Path.GetFullPath(args[1]),raw.Length,WorkerV2Files.Hash(raw));if(p.Sha256!=args[2])throw new InvalidDataException("PRESENTATION.VALIDATION.ADMISSION_PIN");Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(PresentationComponentValidation.Validate(p)));return 0;}
if(args.Length==3&&args[0]=="--qualify-execute-prefix"){var raw=WorkerV2Files.Read(args[1],1048576);var p=new WorkerPinnedFile(Path.GetFullPath(args[1]),raw.Length,WorkerV2Files.Hash(raw));if(p.Sha256!=args[2])throw new InvalidDataException("PRESENTATION.EXECUTE_PREFIX.ADMISSION_PIN");return await PresentationOwnerRunner.ExecuteAsync(p,new(Path.GetFullPath("PREFIX_ONLY_NEVER_READ_OWNER_CONFIG"),1,new('a',64)),Path.GetFullPath("PREFIX_ONLY_NEVER_CREATE_EVIDENCE"),CancellationToken.None,true);}
if(args.Length!=5||args[0]!="--run"||File.Exists(args[4]))throw new ArgumentException("--run Root-admission.json exactSHA private-PG-owner.json NEW-evidence.json");
WorkerPinnedFile Pin(string p,long max){p=Path.GetFullPath(p);var b=WorkerV2Files.Read(p,max);return new(p,b.Length,Convert.ToHexStringLower(SHA256.HashData(b)));}
var admission=Pin(args[1],1048576);if(admission.Sha256!=args[2])throw new InvalidDataException("NORMAL.OWNER.ADMISSION_PIN");
return await PresentationOwnerRunner.ExecuteAsync(admission,Pin(args[3],65536),Path.GetFullPath(args[4]),CancellationToken.None);
