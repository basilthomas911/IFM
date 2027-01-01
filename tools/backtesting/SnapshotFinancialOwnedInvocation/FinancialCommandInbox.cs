using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialOwnedInvocation;

/// <summary>Finite immutable-operation inbox. A repeated operation can never replace its original bytes.</summary>
internal sealed class FinancialCommandInbox(int maximum)
{
 readonly Dictionary<Guid,string> seen=[];
 public string[] ReadPaths(string directory)
 {
  if(maximum<1)throw new InvalidDataException("FINANCIAL.CONTROL.COMMAND_BOUND");
  var paths=Directory.EnumerateFiles(directory,"*.json").Take(checked(maximum+1)).ToArray();
  if(paths.Length>maximum)throw new InvalidDataException("FINANCIAL.CONTROL.COMMAND_BOUND");
  return paths;
 }
 public bool Observe(Guid operation,ReadOnlySpan<byte> originalBytes)
 {
  var hash=WorkerV2Files.Hash(originalBytes);
  if(seen.TryGetValue(operation,out var previous))
  {
   if(previous!=hash)throw new InvalidDataException("FINANCIAL.CONTROL.OPERATION_BYTES_CHANGED");
   return false;
  }
  if(operation==Guid.Empty||seen.Count>=maximum)throw new InvalidDataException("FINANCIAL.CONTROL.COMMAND_BOUND");
  seen.Add(operation,hash);return true;
 }
}
