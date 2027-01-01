using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
public static class EsDailyPresentationEncoding
{
 public static EsDailyPresentationTime Time(string? status,string? exact,string? type,string? unit,string? clock)
 {
  var number=status=="Present"&&type=="Int64"&&unit=="nanoseconds"&&long.TryParse(exact,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out _)?exact:null;
  var known=clock is "Original.UTC" or "UTC" or "UTC.UnixNanoseconds" or "Original completion DateTime UTC only; native exchange clock unavailable";
  return new(status??"NotCaptured",number,number is not null&&known?"UnixNanoseconds.v1":"Uninterpreted",clock,null);
 }
 public static EsDailyPresentationEnvelope Envelope<T>(T data,string kind,int maximum)
 {
  if(maximum is <1024 or >EsDailyPresentationContract.MaximumDetailBytes)throw new ArgumentOutOfRangeException(nameof(maximum));
  using var stream=new Bounded(maximum);JsonSerializer.Serialize(stream,data,EsDailyPresentationContract.Json());var bytes=stream.ToArray();
  var value=new EsDailyPresentationEnvelope{PayloadKind=kind,BodyUtf8=bytes,BodySha256=Convert.ToHexStringLower(SHA256.HashData(bytes))};
  if(MessagePackSerializer.Serialize(value).Length>EsDailyPresentationContract.MaximumEnvelopeBytes)throw new InvalidDataException("Snapshot presentation envelope exceeds normal transport budget.");return value;
 }
 sealed class Bounded(int maximum):Stream
 {
  readonly MemoryStream bytes=new();public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;
  public override long Length=>bytes.Length;public override long Position{get=>bytes.Position;set=>throw new NotSupportedException();}
  public override void Write(byte[] b,int o,int c)=>Write(b.AsSpan(o,c));public override void Write(ReadOnlySpan<byte> value){if(value.Length>maximum-Length)throw new InvalidDataException("Snapshot presentation response exceeds declared byte budget; narrow the page.");bytes.Write(value);}
  public byte[] ToArray()=>bytes.ToArray();public override void Flush()=>bytes.Flush();public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long l)=>throw new NotSupportedException();protected override void Dispose(bool disposing){if(disposing)bytes.Dispose();base.Dispose(disposing);}
 }
}
