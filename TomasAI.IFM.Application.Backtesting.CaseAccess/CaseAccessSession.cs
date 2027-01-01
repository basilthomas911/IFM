using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.CaseAccess;

public sealed class CaseAccessException(string code):InvalidOperationException(code){public string Code{get;}=code;}
public sealed record CaseAccessSubject(Guid RunId,long Generation,long ControllerEpoch,string SubmittedRequestSha256,string ResolvedCaseSha256);
public sealed record CaseAccessRule(string Capability,string Mode,string Destination,bool Descendants=false,long? Bytes=null,string? Sha256=null);
public sealed record CaseAccessNatsRule(string Route,string Operation,string Pattern);
public sealed record CaseAccessPolicy(int Version,CaseAccessSubject Subject,CaseAccessRule[] Rules,int MaximumReceipts=4096,int MaximumCounters=4096,CaseAccessNatsRule[]? NatsRules=null,string[]? ReadOnlyRoots=null);
public sealed record CaseAccessReceipt(long Sequence,string Kind,string Capability,string Mode,string DestinationOrHash,bool DestinationRedacted,string? DiagnosticCode,string? OriginalResource=null);
public sealed record CaseAccessCounter(string Capability,string Mode,string DestinationOrHash,bool DestinationRedacted,long Authorized,long Observed,long Failed,long Denied,long ExpectedTerminations=0);
public sealed record CaseAccessSnapshot(int Version,CaseAccessSubject Subject,string PolicySha256,bool Sealed,bool Faulted,string? FaultCode,long TotalChecks,CaseAccessReceipt[] OriginalReceipts,CaseAccessCounter[] Counters,bool CompleteNormalEffectCoverage);

/// <summary>Closed, owner-fenced actuator admission. Counters cover every call; immutable first receipts cover each bounded capability/destination/outcome class.</summary>
public sealed partial class CaseAccessSession:IDisposable
{
    static readonly HashSet<string> Modes=new(["read","write","connect","publish","subscribe","provision","retire","observe"],StringComparer.Ordinal);
    readonly ICaseEffectObserver? observer;readonly object gate=new();readonly CaseAccessPolicy policy;readonly Action ownerFence;readonly List<CaseAccessReceipt> receipts=[];
    readonly Dictionary<string,CaseAccessCounter> counters=new(StringComparer.Ordinal);readonly HashSet<string> firstReceipts=new(StringComparer.Ordinal);
    readonly Dictionary<string,FileStream> pinnedSources=new(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
    long checks;bool sealedAdmission,faulted;string? faultCode;
    public string PolicySha256{get;}public CaseAccessSubject Subject=>policy.Subject;
    public CaseAccessSession(CaseAccessPolicy policy,Action ownerFence):this(policy,ownerFence,null){}
    public CaseAccessSession(CaseAccessPolicy policy,Action ownerFence,ICaseEffectObserver? observer)
    {
        this.observer=observer;
        ArgumentNullException.ThrowIfNull(policy);ArgumentNullException.ThrowIfNull(ownerFence);
        if(policy.Version!=1||policy.Subject.RunId==Guid.Empty||policy.Subject.Generation<1||policy.Subject.ControllerEpoch<1||!Hash(policy.Subject.SubmittedRequestSha256)||!Hash(policy.Subject.ResolvedCaseSha256)||policy.Rules is null||policy.Rules.Length is <1 or >4096||policy.MaximumReceipts is <4 or >65536||policy.MaximumCounters is <1 or >65536)throw new CaseAccessException("ACCESS.POLICY.INVALID");
        var rules=policy.Rules.Select(r=>r with{Mode=Mode(r.Mode),Destination=Canonical(r.Destination)}).ToArray();
        if(rules.Select(r=>(r.Capability,r.Mode,r.Destination,r.Descendants)).Distinct().Count()!=rules.Length)throw new CaseAccessException("ACCESS.POLICY.DUPLICATE");
        foreach(var rule in rules)if(!Identifier(rule.Capability)||rule.Descendants&&!Path.IsPathFullyQualified(rule.Destination)||rule.Bytes is <0||rule.Sha256 is not null&&!Hash(rule.Sha256)||rule.Sha256 is not null&&(!Path.IsPathFullyQualified(rule.Destination)||rule.Mode!="read"||rule.Descendants||rule.Bytes is null))throw new CaseAccessException("ACCESS.POLICY.RULE_INVALID");
        if(rules.Where(r=>r.Sha256 is not null).GroupBy(r=>r.Destination,OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal)
            .Any(group=>group.Select(r=>(r.Bytes,r.Sha256)).Distinct().Count()!=1))throw new CaseAccessException("ACCESS.POLICY.CONFLICTING_SOURCE_PIN");
        var nats=policy.NatsRules?.Select(r=>r with{Route=Canonical(r.Route)}).ToArray();
        if(nats is {Length:>4096}||nats?.Any(r=>!r.Route.StartsWith("nats://",StringComparison.Ordinal)||!Identifier(r.Operation)||!NatsPatternValid(r.Pattern))==true)throw new CaseAccessException("ACCESS.NATS.POLICY_INVALID");
        var readOnly=policy.ReadOnlyRoots?.Select(p=>Path.IsPathFullyQualified(p)&&!p.Contains("://",StringComparison.Ordinal)?Path.GetFullPath(p):throw new CaseAccessException("ACCESS.POLICY.READONLY_ROOT")).Distinct(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal).ToArray();
        if(readOnly is{Length:>4096})throw new CaseAccessException("ACCESS.POLICY.READONLY_BOUND");
        this.policy=policy with{Rules=rules,NatsRules=nats,ReadOnlyRoots=readOnly};this.ownerFence=ownerFence;PolicySha256=Digest(JsonSerializer.SerializeToUtf8Bytes(this.policy));
    }
    public void RequireNats(string route,string operation,string resource)
    {
        var canonical=Canonical(route);var target=canonical+"/"+operation+"/"+Uri.EscapeDataString(resource??"");
        lock(gate)
        {
            if(sealedAdmission||faulted)throw Reject("nats-resource",target,"observe","ACCESS.ADMISSION.CLOSED");
            if(string.IsNullOrWhiteSpace(resource)||resource.Length>1024||resource.Any(char.IsControl)){ownerFence();throw Reject("nats-resource",target,"observe","ACCESS.NATS.UNDECLARED_RESOURCE");}
            var matched=(policy.NatsRules??[]).Where(r=>r.Route==canonical&&MatchesNatsRule(r,operation,resource)).OrderByDescending(r=>r.Pattern.Length).FirstOrDefault();
            if(matched is null){ownerFence();throw Reject("nats-resource",target,"observe","ACCESS.NATS.UNDECLARED_RESOURCE");}
            var scope=canonical+"/"+operation+"/"+Uri.EscapeDataString(matched.Pattern);
            // Lookup and receipt bookkeeping are synchronous and do not perform I/O.
            // One final fresh check is sufficient here; actual actuator fences remain separate.
            ownerFence();Record("Authorized","nats-resource","observe",scope,false,null,resource);
        }
    }
    static bool NatsPatternValid(string pattern)
    {
        if(string.IsNullOrWhiteSpace(pattern)||pattern.Length>1024||pattern.Any(char.IsControl))return false;
        var tokens=pattern.Split('.');return tokens.All(t=>t.Length>0)&&tokens[0] is not("*" or ">")&&tokens.Take(tokens.Length-1).All(t=>t!=">")&&tokens.All(t=>!t.Contains('*')||t=="*")&&tokens.All(t=>!t.Contains('>')||t==">");
    }
    internal static bool MatchesNatsRule(CaseAccessNatsRule r,string operation,string resource)
    {
        var actorOperation=operation is "publish" or "request" or "deliver" or "stream-subject";
        if(r.Operation is "event-actor" or "command-actor")
        {
            if(!actorOperation)return false;
            var split=resource.IndexOf('.');if(split<0)return false;
            var kind=resource[..split];var canonical=r.Operation=="event-actor"?"Event":"Command";
            if(r.Operation=="event-actor"&&kind is not("Event" or "Notify" or "Realtime")||r.Operation=="command-actor"&&kind is not("Command" or "Function"))return false;
            return NatsMatches(r.Pattern,canonical+resource[split..]);
        }
        var accepted=r.Operation==operation||r.Operation=="actor"&&actorOperation||r.Operation=="queue-subject"&&operation is "publish" or "subscribe" or "deliver" or "stream-subject"||r.Operation=="stream"&&operation is "stream-write" or "stream-read" or "consumer-list"||r.Operation=="consumer"&&operation is "consumer-write" or "consumer-read" or "consume" or "ack";
        return accepted&&NatsMatches(r.Pattern,resource);
    }
    static bool NatsMatches(string pattern,string resource)
    {
        var expected=pattern.Split('.');var actual=resource.Split('.');if(actual.Any(x=>x.Length==0))return false;
        for(var i=0;i<expected.Length;i++)
        {if(expected[i]==">")return i<actual.Length;if(i>=actual.Length||actual[i]==">"||expected[i]!="*"&&expected[i]!=actual[i])return false;}
        return expected.Length==actual.Length;
    }
    public void Require(string capability,string destination,string mode)=>Begin(capability,destination,mode).AuthorizationOnly();
    public CaseAccessException Reject(string capability,string destination,string mode,string code)
    {if(!Identifier(code))code="ACCESS.REJECTED";Record("Denied",SafeCapability(capability),Modes.Contains(mode.ToLowerInvariant())?mode.ToLowerInvariant():"invalid",Digest(Encoding.UTF8.GetBytes(destination??"")),true,code);return new(code);}
    public CaseAccessLease Begin(string capability,string destination,string mode)=>Begin(capability,destination,mode,CaseEffectKind.Io);
    public CaseAccessLease Begin(string capability,string destination,string mode,CaseEffectKind kind)
    {
        string normalizedMode,canonical;
        try{normalizedMode=Mode(mode);canonical=Canonical(destination);}catch{Record("Denied","invalid", "invalid",Digest(Encoding.UTF8.GetBytes(destination??"")),true,"ACCESS.REQUEST.INVALID");throw new CaseAccessException("ACCESS.REQUEST.INVALID");}
        if(kind==CaseEffectKind.ExpectedEventWait&&!(capability=="nats-socket"&&normalizedMode=="read"||capability=="nats-wire"&&normalizedMode=="subscribe"))throw new CaseAccessException("ACCESS.EXPECTED_WAIT.FORBIDDEN");
        var activity=observer?.Begin(capability,canonical,normalizedMode,false,kind);
        try{lock(gate)
        {
            if(faulted||sealedAdmission){Record("Denied",SafeCapability(capability),normalizedMode,Digest(Encoding.UTF8.GetBytes(canonical)),true,"ACCESS.ADMISSION.CLOSED");throw new CaseAccessException("ACCESS.ADMISSION.CLOSED");}
            void RequireOriginalOwner(){try{ownerFence();}catch{Record("Denied",SafeCapability(capability),normalizedMode,Digest(Encoding.UTF8.GetBytes(canonical)),true,"ACCESS.OWNER_FENCED");throw;}}
            var rule=Find(capability,canonical,normalizedMode);
            if(rule is null){RequireOriginalOwner();Record("Denied",SafeCapability(capability),normalizedMode,Digest(Encoding.UTF8.GetBytes(canonical)),true,"ACCESS.UNDECLARED");throw new CaseAccessException("ACCESS.UNDECLARED");}
            var fileMutation=normalizedMode is "write" or "retire"||normalizedMode=="provision"&&capability is not("native-process" or "nats-process" or "postgres-dump");
            if(fileMutation&&Path.IsPathFullyQualified(canonical)&&!canonical.Contains("://",StringComparison.Ordinal)
                &&((policy.ReadOnlyRoots??[]).Any(root=>Within(root,canonical))||policy.Rules.Any(r=>r.Sha256 is not null&&SameDestination(r.Destination,canonical))))
                {RequireOriginalOwner();throw Reject(capability,canonical,normalizedMode,"ACCESS.FILE.IMMUTABLE_MUTATION");}
            // No await or external effect occurs during the pure lookup above.
            // Validate once at its end; pinned-source reads and all lease/actuator
            // fences still perform their own fresh before/after owner checks.
            RequireOriginalOwner();Record("Authorized",rule.Capability,normalizedMode,canonical,false,null);
            var pinned=rule.Sha256 is not null?rule:normalizedMode=="read"||normalizedMode=="provision"&&capability is "native-process" or "nats-process" or "postgres-dump"?policy.Rules.FirstOrDefault(r=>r.Sha256 is not null&&SameDestination(r.Destination,canonical)):null;
            if(pinned is not null)RequirePinnedSource(pinned with{Capability=rule.Capability},canonical);
            return new(this,rule,canonical,activity);
        }}catch{activity?.Dispose();throw;}
    }
    public async Task<T> ObserveAsync<T>(string capability,string destination,string mode,Func<Action,CancellationToken,Task<T>> action,CancellationToken token=default)
    {
        using var lease=Begin(capability,destination,mode);try{token.ThrowIfCancellationRequested();lease.Fence();var value=await action(lease.Fence,token).ConfigureAwait(false);lease.Complete();return value;}catch{lease.Fail();throw;}
    }
    public async Task ObserveAsync(string capability,string destination,string mode,Func<Action,CancellationToken,Task> action,CancellationToken token=default)
        =>_=await ObserveAsync(capability,destination,mode,async(fence,ct)=>{await action(fence,ct).ConfigureAwait(false);return true;},token).ConfigureAwait(false);
    public void Seal(){lock(gate)sealedAdmission=true;}
    public void RequireNoViolations(){lock(gate){if(faulted)throw new CaseAccessException(faultCode??"ACCESS.ACTUAL_EFFECT_FAILED");}}
    public void Dispose(){lock(gate){disposed=true;sealedAdmission=true;foreach(var file in pinnedSources.Values)file.Dispose();pinnedSources.Clear();}}
    internal IDisposable? ObserveHandleCleanup(string path,string mode)
    {var canonical=Canonical(path);lock(gate){if(Find("owned-file",canonical,Mode(mode)) is null)throw new CaseAccessException("ACCESS.CLEANUP.UNOWNED_HANDLE");}return observer?.Begin("owned-file",canonical,Mode(mode),true);}
    internal void RetainedHandleCleanup(string path,string outcome)
    {try{Record("Cleanup"+outcome,"owned-file-cleanup","retire",path,false,null);}catch(Exception e)when(e is CaseAccessException or OverflowException){lock(gate)faulted=true;}}
    internal IDisposable? ObserveCleanup(string destination)=>observer?.Begin("postgres-cleanup",destination,"retire",true);
    internal IDisposable? ObserveActivity(CaseAccessRule rule,string destination)=>observer?.Begin(rule.Capability,destination,rule.Mode);
    internal void RetainedCleanup(string destination,string outcome)
    {
        try{Record("Cleanup"+outcome,"postgres-cleanup","retire",destination,false,null);}
        catch(Exception error)when(error is CaseAccessException or OverflowException){lock(gate)faulted=true;} // Audit exhaustion cannot prevent an owned rollback; qualification still fails.
    }
    public CaseAccessSnapshot Snapshot(){lock(gate)return new(1,policy.Subject,PolicySha256,sealedAdmission,faulted,faultCode,checks,receipts.ToArray(),counters.Values.ToArray(),false);}
    internal void Fence(CaseAccessRule rule,string destination)
    {lock(gate){if(sealedAdmission||faulted)throw new CaseAccessException("ACCESS.ADMISSION.CLOSED");ownerFence();if(Find(rule.Capability,destination,rule.Mode)!=rule)throw new CaseAccessException("ACCESS.POLICY.CHANGED");}}
    internal void Outcome(CaseAccessRule rule,string destination,string kind){lock(gate)Record(kind,rule.Capability,rule.Mode,destination,false,null);}
    internal void ExpectedTransportTermination(CaseAccessRule rule,string destination,string code){lock(gate)Record("ExpectedTermination",rule.Capability,rule.Mode,destination,false,code);}
    CaseAccessRule? Find(string capability,string destination,string mode)=>policy.Rules.Where(r=>r.Capability==capability&&r.Mode==mode&&(!r.Descendants?SameDestination(r.Destination,destination):Within(r.Destination,destination)))
        .OrderBy(r=>r.Descendants?1:0).ThenByDescending(r=>r.Destination.Length).FirstOrDefault();
    static bool SameDestination(string left,string right)=>left.Equals(right,Path.IsPathFullyQualified(left)&&!left.Contains("://",StringComparison.Ordinal)&&OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    void RequirePinnedSource(CaseAccessRule rule,string path)
    {
        if(pinnedSources.ContainsKey(path))return;
        FileStream? file=null;
        try
        {
            CaseAccessFiles.RequireNoLinks(path);file=new(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
            CaseAccessFiles.RequireHandlePath(file,path);CaseAccessFiles.RequireNoLinks(path);
            if(file.Length!=rule.Bytes)throw new CaseAccessException("ACCESS.FILE.LENGTH_MISMATCH");
            if(Convert.ToHexStringLower(SHA256.HashData(file))!=rule.Sha256)throw new CaseAccessException("ACCESS.FILE.HASH_MISMATCH");
            ownerFence();pinnedSources.Add(path,file);file=null;Record("Observed",rule.Capability,"read",path,false,"ACCESS.FILE.PIN_VERIFIED");
        }
        catch(CaseAccessException error){faulted=true;faultCode=error.Code;Record("Failed",rule.Capability,"read",path,false,error.Code);throw;}
        finally{file?.Dispose();}
    }
    void Record(string kind,string capability,string mode,string destination,bool redacted,string? code,string? originalResource=null)
    {
        lock(gate)
        {
            if(kind is "Denied" or "Failed" or "CleanupFailed"){faulted=true;faultCode??=code??"ACCESS.ACTUAL_EFFECT_FAILED";}
            var key=capability+"\n"+mode+"\n"+destination+"\n"+redacted;
            if(!counters.TryGetValue(key,out var count)){if(counters.Count>=policy.MaximumCounters){faulted=true;faultCode="ACCESS.COUNTER.CAPACITY";throw new CaseAccessException(faultCode);}count=new(capability,mode,destination,redacted,0,0,0,0);}
            var receiptKey=key+"\n"+kind+"\n"+code;
            if(!firstReceipts.Contains(receiptKey)&&receipts.Count>=policy.MaximumReceipts){faulted=true;faultCode="ACCESS.RECEIPT.CAPACITY";throw new CaseAccessException(faultCode);}
            checks=checked(checks+1);counters[key]=kind switch{"Authorized" or "CleanupAuthorized"=>count with{Authorized=checked(count.Authorized+1)},"Observed" or "CleanupObserved"=>count with{Observed=checked(count.Observed+1)},"Failed" or "CleanupFailed"=>count with{Failed=checked(count.Failed+1)},"ExpectedTermination"=>count with{ExpectedTerminations=checked(count.ExpectedTerminations+1)},_=>count with{Denied=checked(count.Denied+1)}};
            if(firstReceipts.Add(receiptKey))receipts.Add(new(checks,kind,capability,mode,destination,redacted,code,originalResource));
        }
    }
    internal static string Canonical(string destination)
    {
        if(string.IsNullOrWhiteSpace(destination)||destination.Length>4096||destination.Any(char.IsControl))throw new CaseAccessException("ACCESS.DESTINATION.INVALID");
        if(destination.StartsWith("sha256:",StringComparison.Ordinal))
        {var parts=destination.Split(':');if(parts.Length!=3||!Hash(parts[1])||!long.TryParse(parts[2],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var length)||length<1)throw new CaseAccessException("ACCESS.DESTINATION.INVALID");return destination;}
        if(Path.IsPathFullyQualified(destination)&&!destination.Contains("://",StringComparison.Ordinal))return Path.GetFullPath(destination);
        if(!Uri.TryCreate(destination,UriKind.Absolute,out var uri)||uri.Scheme is not("postgres" or "nats")||uri.UserInfo.Length!=0||uri.Query.Length!=0||uri.Fragment.Length!=0)throw new CaseAccessException("ACCESS.DESTINATION.INVALID");
        return destination; // Exact authenticated endpoint/account/principal identity. No DNS/port canonicalization hides a changed destination.
    }
    internal static bool Within(string root,string path)=>Path.IsPathFullyQualified(path)&&(path.Equals(root,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)||path.StartsWith(Path.TrimEndingDirectorySeparator(root)+Path.DirectorySeparatorChar,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal));
    internal static string Digest(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    static bool Hash(string? text)=>text is{Length:64}&&text.All(char.IsAsciiHexDigitLower);
    static bool Identifier(string? value)=>value is{Length:>0 and <=128}&&value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '-' or '_' or ':' or '/');
    string SafeCapability(string? value)=>Identifier(value)&&policy.Rules.Any(r=>r.Capability==value)?value!:"undeclared";
    static string Mode(string? mode){var value=mode?.ToLowerInvariant();if(value is null||!Modes.Contains(value))throw new CaseAccessException("ACCESS.MODE.INVALID");return value;}
}
public sealed class CaseAccessLease:IDisposable
{
 readonly CaseAccessSession session;readonly CaseAccessRule rule;readonly string destination;IDisposable? activity;bool ended;
 internal CaseAccessLease(CaseAccessSession session,CaseAccessRule rule,string destination):this(session,rule,destination,null){}
 internal CaseAccessLease(CaseAccessSession session,CaseAccessRule rule,string destination,IDisposable? activity)=>(this.session,this.rule,this.destination,this.activity)=(session,rule,destination,activity);
 public void EndActivity()=>Interlocked.Exchange(ref activity,null)?.Dispose();
 public IDisposable? BeginActivity(){Fence();return session.ObserveActivity(rule,destination);}
 public void Fence(){if(ended)throw new CaseAccessException("ACCESS.LEASE.CLOSED");session.Fence(rule,destination);}
 public void Complete(){if(ended)throw new CaseAccessException("ACCESS.LEASE.CLOSED");try{session.Outcome(rule,destination,"Observed");try{Fence();ended=true;}catch{ended=true;session.Outcome(rule,destination,"Failed");throw;}}finally{EndActivity();}}
 public void Fail(){if(!ended){ended=true;try{session.Outcome(rule,destination,"Failed");}finally{EndActivity();}}}
 static bool OwnedNatsSocketRoute(string value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.Scheme=="nats"&&uri.Host=="127.0.0.1"&&uri.Port is >1023 and <=65535&&uri.Port is not(5432 or 4222)&&uri.UserInfo.Length==0&&uri.Query.Length==0&&uri.Fragment.Length==0&&uri.AbsolutePath.Length>1&&!uri.AbsolutePath[1..].Contains('/');
 public void ExpectedTermination(string code){if(ended)throw new CaseAccessException("ACCESS.LEASE.CLOSED");if(rule.Capability!="nats-socket"||rule.Descendants||rule.Destination!=destination||!OwnedNatsSocketRoute(destination)||code is not("NatsOwnedSocketDisposed" or "NatsVerifiedServerDisconnect")){Fail();throw new CaseAccessException("ACCESS.LEASE.EXPECTED_TERMINATION_FORBIDDEN");}ended=true;try{session.ExpectedTransportTermination(rule,destination,code);}finally{EndActivity();}}
 internal void AuthorizationOnly(){ended=true;EndActivity();}
 internal CaseAccessRule Rule=>rule;
 public void Dispose(){if(!ended)Fail();else EndActivity();}
}
