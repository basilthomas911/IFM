using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NATS.Client.Core;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

public sealed record NatsAuditSocketIdentity(string ServerId,string Principal,string Account,string InboxPrefix)
{public string Endpoint {get;internal init;}="nats://127.0.0.1:14222";}
/// <summary>Bounded operational metadata only; never carries protocol content, endpoint, principal or exception text.</summary>
public sealed record NatsSocketReadFault(string Stage,string ExceptionType,string? SafeCode,int? SocketErrorCode,
 bool Authenticated,bool OwnedDisposal,bool ExpectedWait,int HeaderBytesBefore,long PayloadRemainingBefore,
 int HeaderBytesAfter,long PayloadRemainingAfter,string LastProtocolVerb);
public static class NatsAuditSocketProfile
{
 static NatsAuditSocketIdentity? selected;
 static Action<NatsSocketReadFault>? readFaultObserver;static NatsSocketReadFault? firstReadFault;static int readFaultObserverFailed;
 public static NatsSocketReadFault? FirstReadFault=>Volatile.Read(ref firstReadFault);
 public static bool ReadFaultObserverFailed=>Volatile.Read(ref readFaultObserverFailed)!=0;
 public static void ConfigureFirstReadFaultObserver(RuntimeBindingRequest request,Action<NatsSocketReadFault> observer)
 {
  ArgumentNullException.ThrowIfNull(observer);DailyFileReplayEnvironmentProfile.Require(request);var target=request.Validate();
  var identity=Volatile.Read(ref selected)??throw new CaseAccessException("ACCESS.NATS.SOCKET_PROFILE_REQUIRED");
  if(identity.Endpoint!=request.NatsUrl||identity.Principal!=target.RuntimePrincipal||identity.Account!=target.NatsAccount)throw new CaseAccessException("ACCESS.NATS.SOCKET_DIAGNOSTIC_SCOPE");
  var previous=Interlocked.CompareExchange(ref readFaultObserver,observer,null);
  if(previous is not null&&!ReferenceEquals(previous,observer))throw new CaseAccessException("ACCESS.NATS.SOCKET_DIAGNOSTIC_OWNER_CHANGED");
 }
 internal static void ObserveUnexpectedReadFault(NatsAuditSocketIdentity identity,string stage,Exception error,bool authenticated,bool ownedDisposal,bool expectedWait,int headerBefore,long payloadBefore,int headerAfter,long payloadAfter,string protocolVerb)
 {
  var observer=Volatile.Read(ref readFaultObserver);if(observer is null||Volatile.Read(ref selected)!=identity)return;
  static bool Safe(string text,int limit)=>text.Length<=limit&&text.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '.' or '+' or '`');
  var type=error.GetType().FullName??"UnknownException";if(!Safe(type,256))type="UnknownException";
  var code=error is CaseAccessException access?(access.Code is "ACCESS.ADMISSION.CLOSED" or "ACCESS.LEASE.CLOSED" or "ACCESS.LEASE.EXPECTED_TERMINATION_FORBIDDEN" or "ACCESS.NATS.ACK_IDENTITY" or "ACCESS.NATS.CONNECT_PRINCIPAL" or "ACCESS.NATS.DISCOVERED_ENDPOINT" or "ACCESS.NATS.INFO_REQUIRED" or "ACCESS.NATS.JS_API_UNDECLARED" or "ACCESS.NATS.PROTOCOL_CONTROL" or "ACCESS.NATS.PROTOCOL_CRLF" or "ACCESS.NATS.PROTOCOL_EMPTY" or "ACCESS.NATS.PROTOCOL_HEADERS" or "ACCESS.NATS.PROTOCOL_HEADER_BOUND" or "ACCESS.NATS.PROTOCOL_MSG" or "ACCESS.NATS.PROTOCOL_PAYLOAD_BOUND" or "ACCESS.NATS.PROTOCOL_PUB" or "ACCESS.NATS.PROTOCOL_SUB" or "ACCESS.NATS.PROTOCOL_UNSUB" or "ACCESS.NATS.PROTOCOL_UNSUPPORTED" or "ACCESS.NATS.SERVER_IDENTITY" or "ACCESS.NATS.SERVER_PROTOCOL_UNSUPPORTED" or "ACCESS.NATS.SOCKET_DESTINATION" or "ACCESS.NATS.SOCKET_DIAGNOSTIC_OWNER_CHANGED" or "ACCESS.NATS.SOCKET_DIAGNOSTIC_SCOPE" or "ACCESS.NATS.SOCKET_PRINCIPAL" or "ACCESS.NATS.SOCKET_PROFILE_CHANGED" or "ACCESS.NATS.SOCKET_PROFILE_INVALID" or "ACCESS.NATS.SOCKET_PROFILE_REQUIRED" or "ACCESS.NATS.SOCKET_RESOURCE_IDENTITY" or "ACCESS.NATS.SUBSCRIPTION_BOUND" or "ACCESS.NATS.TLS_PROFILE_UNSUPPORTED" or "ACCESS.NATS.UNDECLARED_RESOURCE"?access.Code:"REDACTED_CASE_ACCESS_CODE"):error is OperationCanceledException?"CANCELLED":error is ObjectDisposedException?"DISPOSED":null;
  stage=stage is "AcquireLease" or "Fence" or "SocketReceive" or "ExpectedTermination" or "ParseProtocol" or "CompleteLease"?stage:"Unknown";
  protocolVerb=protocolVerb is "None" or "Empty" or "INFO" or "MSG" or "HMSG" or "PING" or "PONG" or "+OK" or "-ERR"?protocolVerb:"Unknown";
  var fault=new NatsSocketReadFault(stage,type,code,error is SocketException socket?(int)socket.SocketErrorCode:null,authenticated,ownedDisposal,expectedWait,headerBefore,payloadBefore,headerAfter,payloadAfter,protocolVerb);
  if(Interlocked.CompareExchange(ref firstReadFault,fault,null)is not null)return;
  try{observer(fault);}catch{Interlocked.Exchange(ref readFaultObserverFailed,1);}
 }
 public static void Configure(string serverId,string principal,string account,string inboxPrefix)
 {
  ConfigureIdentity(serverId,principal,account,inboxPrefix,"nats://127.0.0.1:14222");
 }
 public static void ConfigureIsolatedQualification(string serverId,string principal,string account,string inboxPrefix)
 {
  if(!principal.StartsWith("ifm_ram_",StringComparison.Ordinal)||!Guid.TryParseExact(principal[8..],"N",out _)||account!=principal)
   throw new CaseAccessException("ACCESS.NATS.SOCKET_RESOURCE_IDENTITY");
  ConfigureIdentity(serverId,principal,account,inboxPrefix,"nats://127.0.0.1:14223");
 }
 public static void Configure(string serverId,string principal,string account,string inboxPrefix,RuntimeBindingRequest request)
 {
  DailyFileReplayEnvironmentProfile.Require(request);var target=request.Validate();
  if(principal!=target.RuntimePrincipal||account!=target.NatsAccount)throw new CaseAccessException("ACCESS.NATS.SOCKET_RESOURCE_IDENTITY");
  ConfigureIdentity(serverId,principal,account,inboxPrefix,request.NatsUrl);
 }
 static void ConfigureIdentity(string serverId,string principal,string account,string inboxPrefix,string endpoint)
 {
  if(string.IsNullOrWhiteSpace(serverId)||serverId.Length>128||!serverId.All(char.IsAsciiLetterOrDigit)||string.IsNullOrWhiteSpace(principal)||string.IsNullOrWhiteSpace(account)||!inboxPrefix.StartsWith("_INBOX.",StringComparison.Ordinal)||inboxPrefix.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||c is '*' or '>'))throw new CaseAccessException("ACCESS.NATS.SOCKET_PROFILE_INVALID");
  var identity=new NatsAuditSocketIdentity(serverId,principal,account,inboxPrefix){Endpoint=endpoint};var prior=Interlocked.CompareExchange(ref selected,identity,null);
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
  if(uri.Scheme!="nats"||uri.Host!="127.0.0.1"||uri.GetLeftPart(UriPartial.Authority)!=identity.Endpoint||uri.AbsolutePath!="/"||uri.Query.Length!=0||uri.Fragment.Length!=0||uri.UserInfo.Length!=0||options.Url!=identity.Endpoint||options.AuthOpts.Username!=identity.Principal)throw NormalEffectAccess.Reject("nats-socket","nats://"+uri.Host+":"+uri.Port+"/"+identity.Principal,"connect","ACCESS.NATS.SOCKET_DESTINATION");
  var route=identity.Endpoint+"/"+identity.Principal;using var access=NormalEffectAccess.Begin("nats-socket",route,"connect");access?.Fence();
  var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
  try{await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback,new Uri(identity.Endpoint).Port),cancellationToken).ConfigureAwait(false);access?.Complete();return new AuditedConnection(socket,identity,route);}catch{socket.Dispose();throw;}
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
  readonly SemaphoreSlim sendGate=new(1,1);WireState sent=new(),received=new();bool authenticatedInfo;int ownedDisposal;string lastProtocolVerb="None";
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
   lastProtocolVerb=parts.Length==0?"Empty":parts[0] is "INFO" or "MSG" or "HMSG" or "PING" or "PONG" or "+OK" or "-ERR"?parts[0]:"Unknown";
   if(parts.Length==0)throw new CaseAccessException("ACCESS.NATS.PROTOCOL_EMPTY");
   if(parts[0]=="INFO")
   {
    using var json=JsonDocument.Parse(string.Join(' ',parts.Skip(1)));var info=json.RootElement;
    if(info.GetProperty("server_id").GetString()!=identity.ServerId)throw new CaseAccessException("ACCESS.NATS.SERVER_IDENTITY");
    if(info.TryGetProperty("connect_urls",out var urls)&&urls.EnumerateArray().Any(u=>u.GetString()!=new Uri(identity.Endpoint).Authority))throw new CaseAccessException("ACCESS.NATS.DISCOVERED_ENDPOINT");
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
   var expectedWait=authenticatedInfo&&received.Header.Count==0&&received.Payload==0;
   var headerBefore=received.Header.Count;var payloadBefore=received.Payload;var stage="AcquireLease";
   CaseAccessLease? lease;
   try{lease=expectedWait?NormalEffectAccess.BeginExpectedEventWait("nats-socket",route,"read"):NormalEffectAccess.Begin("nats-socket",route,"read");}
   catch(Exception error){ObserveReadFault(stage,error,expectedWait,headerBefore,payloadBefore);throw;}
   using var access=lease;
   stage="Fence";try{access?.Fence();}catch(Exception error){ObserveReadFault(stage,error,expectedWait,headerBefore,payloadBefore);throw;}
   var expectedTermination=false;
   try
   {
    stage="SocketReceive";int count;
    try{count=await socket.ReceiveAsync(buffer,SocketFlags.None).ConfigureAwait(false);}
    catch(Exception error)when(IsExpectedDisconnect(error))
    {
     stage="ExpectedTermination";access?.ExpectedTermination(Volatile.Read(ref ownedDisposal)!=0?"NatsOwnedSocketDisposed":"NatsVerifiedServerDisconnect");expectedTermination=true;throw;
    }
    if(count==0&&authenticatedInfo){stage="ExpectedTermination";access?.ExpectedTermination("NatsVerifiedServerDisconnect");return count;}
    stage="ParseProtocol";received.Parse(buffer.Span[..count],Incoming);
    stage="CompleteLease";access?.Complete();return count;
   }
   catch(Exception error){if(!expectedTermination)ObserveReadFault(stage,error,expectedWait,headerBefore,payloadBefore);Interlocked.Exchange(ref ownedDisposal,1);socket.Dispose();throw;}
  }
  void ObserveReadFault(string stage,Exception error,bool expectedWait,int headerBefore,long payloadBefore)
   =>NatsAuditSocketProfile.ObserveUnexpectedReadFault(identity,stage,error,authenticatedInfo,Volatile.Read(ref ownedDisposal)!=0,expectedWait,headerBefore,payloadBefore,received.Header.Count,received.Payload,lastProtocolVerb);
  bool IsExpectedDisconnect(Exception error)=>Volatile.Read(ref ownedDisposal)!=0&&error is ObjectDisposedException or SocketException||authenticatedInfo&&error is SocketException socketError&&socketError.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown or SocketError.NotConnected or SocketError.OperationAborted;
  public ValueTask DisposeAsync(){Interlocked.Exchange(ref ownedDisposal,1);socket.Dispose();return ValueTask.CompletedTask;}
 }
}
