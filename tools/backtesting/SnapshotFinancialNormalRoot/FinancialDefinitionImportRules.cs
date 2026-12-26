using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;
internal static class FinancialDefinitionImportRules
{
 internal static void Validate(FinancialDefinitionImport input)
 {
  if(input is null||input.Version!=1||input.OnTheRun.HasValue!=input.Rollover.HasValue||input.ValueDate==default||input.Contract is not{Length:10}||!input.Contract.StartsWith("ES",StringComparison.Ordinal)||!DateOnly.TryParseExact(input.Contract[2..],"yyyyMMdd",out _)||string.IsNullOrWhiteSpace(input.ProviderSymbol)||input.Instrument==0||input.Publisher==0||input.Prepared is null||input.Prepared.Dataset!="GLBX.MDP3"||input.Original is null||input.Prepared.SourceSha256!=input.Original.Sha256||input.Original.Bytes is <1 or >67108864||input.Prepared.PreparedLength is <1 or >67108864||input.NativeExecutable is null||input.NativeExecutable.Bytes is <1 or >536870912)
   throw new InvalidDataException("PREPARED.ROOT.GENUINE_DEFINITION_SCOPE_REQUIRED");
  foreach(var pin in new[]{input.Original,input.NativeExecutable,new WorkerPinnedFile(input.Prepared.PreparedPath,input.Prepared.PreparedLength,input.Prepared.PreparedSha256)})
   if(!Path.IsPathFullyQualified(pin.Path)||pin.Sha256 is not{Length:64}||!pin.Sha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("PREPARED.ROOT.EXACT_DEFINITION_PIN_REQUIRED");
 }
}
