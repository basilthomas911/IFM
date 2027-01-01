using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;


namespace TomasAI.IFM.Application.Backtesting.Worker.Trading.Native;

/// <summary>A declared input dataset, not a fabricated indicator publication or a readiness declaration.</summary>
public sealed record BacktestingResidentSourceFile(string Path,long Bytes,string Sha256);
public sealed class HeldNativeFactCalibration:IDisposable
{
 readonly FileStream held;readonly Dictionary<ulong,double> atr=[];bool disposed;
 public string ReceiptSha256{get;}public string OriginalSourceSha256{get;}
 public HeldNativeFactCalibration(BacktestingResidentSourceFile pin,string allowedInputRoot,NativeJournalBinding binding,string actualOriginalSourceSha256,int maximumBytes,int maximumRows)
 {
  if(maximumBytes is <1 or >33554432||maximumRows is <1 or >1000000)throw new ArgumentOutOfRangeException(nameof(maximumBytes));
  if(pin.Bytes is <1||pin.Bytes>maximumBytes)throw new InvalidDataException("NATIVE.CALIBRATION.ENCODED_BOUND");
  if(actualOriginalSourceSha256 is not{Length:64}||actualOriginalSourceSha256.Any(c=>c is not(>='0' and <='9') and not(>='a' and <='f')))
   throw new InvalidDataException("NATIVE.CALIBRATION.ORIGINAL_SOURCE_PIN_REQUIRED");
  RequireSourcePath(allowedInputRoot,pin.Path);
  held=new(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
  try
  {
   if(held.Length!=pin.Bytes||held.Length>maximumBytes)throw new InvalidDataException("NATIVE.CALIBRATION.ENCODED_BOUND");
   var bytes=new byte[checked((int)held.Length)];held.ReadExactly(bytes);
   if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new InvalidDataException("NATIVE.CALIBRATION.PIN_CHANGED");
   using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=16});var root=doc.RootElement;
   if(root.GetProperty("schema").GetString()!="ES.Daily.NativeFactCalibrationInput.v1"||root.GetProperty("classification").GetString()!="SyntheticControlled"||
    root.GetProperty("contract").GetString()!=binding.Session.Contract||root.GetProperty("valueDate").GetString()!=binding.Session.Date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)||
    root.GetProperty("originalSourceSha256").GetString()!=actualOriginalSourceSha256||actualOriginalSourceSha256.Length!=64)
    throw new InvalidDataException("NATIVE.CALIBRATION.DECLARED_SOURCE_SCOPE");
   var rows=root.GetProperty("rows");if(rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength() is <1||rows.GetArrayLength()>maximumRows)throw new InvalidDataException("NATIVE.CALIBRATION.ROW_BOUND");
   ulong previous=0;foreach(var row in rows.EnumerateArray()){
    var ordinal=row.GetProperty("rawOrdinal").GetUInt64();var value=row.GetProperty("atr14").GetDouble();
    if(ordinal<=previous||!double.IsFinite(value)||value<=0)throw new InvalidDataException("NATIVE.CALIBRATION.ORIGINAL_ROW_INVALID");
    atr.Add(ordinal,value);previous=ordinal;
   }
   ReceiptSha256=pin.Sha256;OriginalSourceSha256=actualOriginalSourceSha256;
  }catch{held.Dispose();throw;}
 }
 static void RequireSourcePath(string root,string path)
 {
  if(!Path.IsPathFullyQualified(root)||!Path.IsPathFullyQualified(path))throw new InvalidDataException("NATIVE.CALIBRATION.ABSOLUTE_SOURCE_PATH_REQUIRED");
  var full=Path.GetFullPath(path);var relative=Path.GetRelativePath(Path.GetFullPath(root),full);
  if(Path.IsPathRooted(relative)||relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))throw new InvalidDataException("NATIVE.CALIBRATION.SOURCE_OUTSIDE_ROOT");
  for(var current=full;current is not null;current=Path.GetDirectoryName(current))if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("NATIVE.CALIBRATION.REPARSE_SOURCE_FORBIDDEN");
 }
 public double ReadOriginalRawOrdinal(ulong actualRawOrdinal)
 {ObjectDisposedException.ThrowIf(disposed,this);return atr.TryGetValue(actualRawOrdinal,out var value)?value:throw new InvalidDataException("NATIVE.CALIBRATION.ORIGINAL_RAW_ROW_MISSING");}
 public void Dispose(){if(disposed)return;disposed=true;held.Dispose();}
}
