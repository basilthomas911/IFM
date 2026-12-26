using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NATS.Client.Core;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

public sealed record NatsAuditSocketIdentity(string ServerId,string Principal,string Account,string InboxPrefix);
public static class NatsAuditSocketProfile
{
 static NatsAuditSocketIdentity? selected;
 public static void Configure(string serverId,string principal,string account,string inboxPrefix)
 {
  if(string.IsNullOrWhiteSpace(serverId)||serverId.Length>128||!serverId.All(char.IsAsciiLetterOrDigit)||string.IsNullOrWhiteSpace(principal)||string.IsNullOrWhiteSpace(account)||!inboxPrefix.StartsWith("_INBOX.",StringComparison.Ordinal)||inboxPrefix.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||c is '*' or '>'))throw new CaseAccessException("ACCESS.NATS.SOCKET_PROFILE_INVALID");
  var identity=new NatsAuditSocketIdentity(serverId,principal,account,inboxPrefix);var prior=Interlocked.CompareExchange(ref selected,identity,null);
  if(prior is not null&&prior!=identity)throw new CaseAccessException("ACCESS.NATS.SOCKET_PROFILE_CHANGED");
 }
 public static NatsOpts Apply(NatsOpts options)
 {
  if(!NormalEffectAccess.Active)return options;
  var identity=Volatile.Read(ref selected)??throw new CaseAccessException("ACCESS.NATS.SOCKET_PROFILE_REQUIRED");
  if(options.AuthOpts.Username!=identity.Principal)throw new CaseAccessException("ACCESS.NATS.SOCKET_PRINCIPAL");
  return options with{SocketConnectionFactory=new NatsAuditedSocketFactory(identity),InboxPrefix=identity.InboxPrefix};
 }
}
/// <summary>Closed plaintext replay endpoint. Does not change reconnect, delivery, cancellation or returned byte counts.</summary>
public sealed class NatsAuditedSocketFactory(NatsAuditSocketIdentity identity):INatsSocketConnectionFactory
{
 public async ValueTask<INatsSocketConnection> ConnectAsync(Uri uri,NatsOpts options,CancellationToken cancellationToken)
 {
  if(uri.Scheme!="nats"||uri.Host!="127.0.0.1"||uri.Port!=14222||uri.UserInfo.Length!=0||options.AuthOpts.Username!=identity.Principal)throw NormalEffectAccess.Reject("nats-socket","nats://"+uri.Host+":"+uri.Port+"/"+identity.Principal,"connect","ACCESS.NATS.SOCKET_DESTINATION");
  var route="nats://127.0.0.1:14222/"+identity.Principal;using var access=NormalEffectAccess.Begin("nats-socket",route,"connect");access?.Fence();
  var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
  try{await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback,14222),cancellationToken).ConfigureAwait(false);access?.Complete();return new AuditedConnection(socket,identity,route);}catch{socket.Dispose();throw;}
 }
 sealed class WireState
 {
  public List<byte> Header=[];public long Payload;public ImmutableDictionary<string,string> Subscriptions=ImmutableDictionary<string,string>.Empty;
  public WireState Copy()=>new(){Header=[..Header],Payload=Payload,Subscriptions=Subscriptions};
  public void Parse(ReadOnlySpan<byte> bytes,Action<string[],WireState> command)
  {
   var offset=0;while(offset<bytes.Length)
   {
    if(Payload>0){var skip=(int)Math.Min(Payload,bytes.Length-offset);Payload-=skip;offset+=skip;continue;}
    var next=bytes[offset++];
    if(next==10)
    {
     if(Header.Count==0||Header[^1]!=13)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_CRLF");
     Header.RemoveAt(Header.Count-1);var line=new UTF8Encoding(false,true).GetString(Header.ToArray());Header.Clear();
     command(line.Split(' ',StringSplitOptions.RemoveEmptyEntries),this);
    }
    else{if(Header.Count>=16384)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_HEADER_BOUND");Header.Add(next);}
   }
  }
 }
 sealed class AuditedConnection(Socket socket,NatsAuditSocketIdentity identity,string route):INatsSocketConnection
 {
  readonly SemaphoreSlim sendGate=new(1,1);WireState sent=new(),received=new();bool authenticatedInfo;int ownedDisposal;
  void Resource(string operation,string name,bool validate){if(validate)NormalEffectAccess.RequireNats(route,operation,name);}
  static long Length(string text){if(!long.TryParse(text,out var n)||n<0||n>536870912)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_PAYLOAD_BOUND");return n;}
  void Outgoing(string[] parts,WireState state,bool validate)
  {
   if(parts.Length==0)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_EMPTY");var verb=parts[0];
   if(verb=="CONNECT")
   {
    if(!authenticatedInfo)throw new CaseAccessException("ACCESS.NATS.INFO_REQUIRED");
    using var json=JsonDocument.Parse(string.Join(' ',parts.Skip(1)));
    if(!json.RootElement.TryGetProperty("user",out var user)||user.GetString()!=identity.Principal)throw new CaseAccessException("ACCESS.NATS.CONNECT_PRINCIPAL");return;
   }
   if(verb is "PING" or "PONG"){if(parts.Length!=1)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_CONTROL");Resource("maintenance",verb,validate);return;}
   if(verb=="SUB")
   {
    if(parts.Length is not(3 or 4))throw new CaseAccessException("ACCESS.NATS.PROTOCOL_SUB");Resource("subscribe",parts[1],validate);
    if(state.Subscriptions.Count>=4096&&!state.Subscriptions.ContainsKey(parts[^1]))throw new CaseAccessException("ACCESS.NATS.SUBSCRIPTION_BOUND");state.Subscriptions=state.Subscriptions.SetItem(parts[^1],parts[1]);return;
   }
   if(verb=="UNSUB")
   {
    if(parts.Length is not(2 or 3))throw new CaseAccessException("ACCESS.NATS.PROTOCOL_UNSUB");
    if(state.Subscriptions.TryGetValue(parts[1],out var subject))Resource("subscribe",subject,validate);else Resource("maintenance","UNSUB",validate);
    state.Subscriptions=state.Subscriptions.Remove(parts[1]);return;
   }
   if(verb is "PUB" or "HPUB")
   {
    if(verb=="PUB"&&parts.Length is not(3 or 4)||verb=="HPUB"&&parts.Length is not(4 or 5))throw new CaseAccessException("ACCESS.NATS.PROTOCOL_PUB");
    var size=Length(parts[^1]);if(verb=="HPUB"&&Length(parts[^2])>size)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_HEADERS");
    Publish(parts[1],validate);if(parts.Length==(verb=="PUB"?4:5))Resource("subscribe",parts[2],validate);state.Payload=checked(size+2);return;
   }
   throw new CaseAccessException("ACCESS.NATS.PROTOCOL_UNSUPPORTED");
  }
  void Publish(string subject,bool validate)
  {
   var tokens=subject.Split('.');
   if(subject.StartsWith("$JS.ACK.",StringComparison.Ordinal))
   {if(tokens.Length is not(9 or 11)||tokens.Skip(tokens.Length-5).Any(t=>!ulong.TryParse(t,out _)))throw new CaseAccessException("ACCESS.NATS.ACK_IDENTITY");Resource("ack",tokens[^7]+"."+tokens[^6],validate);return;}
   if(subject.StartsWith("$JS.API.",StringComparison.Ordinal))
   {
    var suffix=string.Join('.',tokens.Skip(2));
    if(suffix is "STREAM.LIST" or "STREAM.NAMES"){Resource("stream-list","account",validate);return;}
    if(suffix.StartsWith("STREAM.",StringComparison.Ordinal)&&tokens.Length==5){Resource(tokens[3] is "INFO" or "NAMES"?"stream-read":"stream-write",tokens[4],validate);return;}
    if(suffix.StartsWith("CONSUMER.LIST.",StringComparison.Ordinal)&&tokens.Length==5){Resource("consumer-list",tokens[4],validate);return;}
    if(suffix.StartsWith("CONSUMER.MSG.NEXT.",StringComparison.Ordinal)&&tokens.Length==7){Resource("consume",tokens[5]+"."+tokens[6],validate);return;}
    if(suffix.StartsWith("CONSUMER.DURABLE.CREATE.",StringComparison.Ordinal)&&tokens.Length==7){Resource("consumer-write",tokens[5]+"."+tokens[6],validate);return;}
    if(tokens.Length>=6&&tokens[2]=="CONSUMER"&&tokens[3] is "CREATE" or "INFO" or "DELETE")
    {Resource(tokens[3]=="INFO"?"consumer-read":"consumer-write",tokens[4]+"."+tokens[5],validate);return;}
    throw new CaseAccessException("ACCESS.NATS.JS_API_UNDECLARED");
   }
   Resource(subject.StartsWith(identity.InboxPrefix+".",StringComparison.Ordinal)?"reply":"publish",subject,validate);
  }
  void Incoming(string[] parts,WireState state)
  {
   if(parts.Length==0)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_EMPTY");
   if(parts[0]=="INFO")
   {
    using var json=JsonDocument.Parse(string.Join(' ',parts.Skip(1)));var info=json.RootElement;
    if(info.GetProperty("server_id").GetString()!=identity.ServerId)throw new CaseAccessException("ACCESS.NATS.SERVER_IDENTITY");
    if(info.TryGetProperty("connect_urls",out var urls)&&urls.EnumerateArray().Any(u=>u.GetString()!="127.0.0.1:14222"))throw new CaseAccessException("ACCESS.NATS.DISCOVERED_ENDPOINT");
    if(info.TryGetProperty("tls_required",out var tls)&&tls.GetBoolean())throw new CaseAccessException("ACCESS.NATS.TLS_PROFILE_UNSUPPORTED");authenticatedInfo=true;return;
   }
   if(!authenticatedInfo)throw new CaseAccessException("ACCESS.NATS.INFO_REQUIRED");
   if(parts[0] is "MSG" or "HMSG")
   {
    if(parts[0]=="MSG"&&parts.Length is not(4 or 5)||parts[0]=="HMSG"&&parts.Length is not(5 or 6))throw new CaseAccessException("ACCESS.NATS.PROTOCOL_MSG");
    Resource("deliver",parts[1],true);state.Payload=checked(Length(parts[^1])+2);return;
   }
   if(parts[0] is "PING" or "PONG" or "+OK" or "-ERR")return;
   throw new CaseAccessException("ACCESS.NATS.SERVER_PROTOCOL_UNSUPPORTED");
  }
  public async ValueTask<int> SendAsync(ReadOnlyMemory<byte> buffer)
  {
   await sendGate.WaitAsync().ConfigureAwait(false);
   try
   {
    if(!authenticatedInfo)throw new CaseAccessException("ACCESS.NATS.INFO_REQUIRED");
    using var access=NormalEffectAccess.Begin("nats-socket",route,"write");access?.Fence();var offered=sent.Copy();offered.Parse(buffer.Span,(parts,state)=>Outgoing(parts,state,true));
    // Validate the complete offered prefix before any command's terminating CRLF reaches the broker.
    // Advance state only by the actual Socket.SendAsync byte count; never report buffered bytes as sent.
    int count;try{count=await socket.SendAsync(buffer,SocketFlags.None).ConfigureAwait(false);}catch(Exception error)when(IsExpectedDisconnect(error)){access?.ExpectedTermination(Volatile.Read(ref ownedDisposal)!=0?"NatsOwnedSocketDisposed":"NatsVerifiedServerDisconnect");throw;}
    sent.Parse(buffer.Span[..count],(parts,state)=>Outgoing(parts,state,false));access?.Complete();return count;
   }
   catch{Interlocked.Exchange(ref ownedDisposal,1);socket.Dispose();throw;}finally{sendGate.Release();}
  }
  public async ValueTask<int> ReceiveAsync(Memory<byte> buffer)
  {
   using var access=authenticatedInfo&&received.Header.Count==0&&received.Payload==0?NormalEffectAccess.BeginExpectedEventWait("nats-socket",route,"read"):NormalEffectAccess.Begin("nats-socket",route,"read");access?.Fence();
   try{int count;try{count=await socket.ReceiveAsync(buffer,SocketFlags.None).ConfigureAwait(false);}catch(Exception error)when(IsExpectedDisconnect(error)){access?.ExpectedTermination(Volatile.Read(ref ownedDisposal)!=0?"NatsOwnedSocketDisposed":"NatsVerifiedServerDisconnect");throw;}
    if(count==0&&authenticatedInfo){access?.ExpectedTermination("NatsVerifiedServerDisconnect");return count;}received.Parse(buffer.Span[..count],Incoming);access?.Complete();return count;}catch{Interlocked.Exchange(ref ownedDisposal,1);socket.Dispose();throw;}
  }
  bool IsExpectedDisconnect(Exception error)=>Volatile.Read(ref ownedDisposal)!=0&&error is ObjectDisposedException or SocketException||authenticatedInfo&&error is SocketException socketError&&socketError.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown or SocketError.NotConnected or SocketError.OperationAborted;
  public ValueTask DisposeAsync(){Interlocked.Exchange(ref ownedDisposal,1);socket.Dispose();return ValueTask.CompletedTask;}
 }
}
