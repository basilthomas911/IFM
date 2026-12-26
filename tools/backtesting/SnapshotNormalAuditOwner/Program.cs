using System.Security.Cryptography;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
if(args.Length!=5||args[0]!="--run"||File.Exists(args[4]))throw new ArgumentException("--run Root-admission.json exactSHA private-PG-owner.json NEW-evidence.json");
WorkerPinnedFile Pin(string p,long max){p=Path.GetFullPath(p);var b=WorkerV2Files.Read(p,max);return new(p,b.Length,Convert.ToHexStringLower(SHA256.HashData(b)));}
var admission=Pin(args[1],1048576);if(admission.Sha256!=args[2])throw new InvalidDataException("NORMAL.OWNER.ADMISSION_PIN");
return await NormalAuditOwnerRunner.ExecuteAsync(admission,Pin(args[3],65536),Path.GetFullPath(args[4]),CancellationToken.None);
