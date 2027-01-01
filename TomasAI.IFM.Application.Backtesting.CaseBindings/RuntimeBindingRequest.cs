using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

/// <summary>External caller-owned deployment data; never an authored portable case field.</summary>
public sealed record RuntimeBindingRequest(Guid RunId,long Generation,string RequestSha256,string InfrastructureInstance,
    string StateRoot,string PostgresHost,int PostgresPort,string NatsUrl,string PostgresCredentialHandle,
    string NatsCredentialHandle,string AccountRole)
{
    // Optional host capability selection; the original constructor/default profile is unchanged.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EndpointProfile { get; init; }
    public RuntimeBindingTargets Validate()
    {
        if(RunId==Guid.Empty||Generation<1||!Hash(RequestSha256)||InfrastructureInstance is not {Length:32}||!InfrastructureInstance.All(char.IsAsciiHexDigitLower))Fail("BIND.IDENTITY","A full run/generation/request/infrastructure identity is required.");
        if(!Path.IsPathFullyQualified(StateRoot)||StateRoot.Any(char.IsControl)||StateRoot.Contains('"'))Fail("BIND.PATH","An explicit absolute owned state root is required.");
        if(string.IsNullOrWhiteSpace(PostgresHost)||PostgresHost.Length>253||!Regex.IsMatch(PostgresHost,"^[A-Za-z0-9.:-]+$")||PostgresPort is <1 or >65535)Fail("BIND.POSTGRES","An explicit host/port is required; connection strings and credentials are forbidden.");
        if(!Uri.TryCreate(NatsUrl,UriKind.Absolute,out var nats)||nats.Scheme!="nats"||!string.IsNullOrEmpty(nats.UserInfo)||nats.AbsolutePath!="/"||!string.IsNullOrEmpty(nats.Query)||!string.IsNullOrEmpty(nats.Fragment)||nats.Port is <1 or >65535)Fail("BIND.NATS","An explicit credential-free NATS endpoint is required.");
        foreach(var value in new[]{PostgresCredentialHandle,NatsCredentialHandle,AccountRole})if(!Regex.IsMatch(value??"","^[A-Za-z0-9][A-Za-z0-9._:-]{0,127}$"))Fail("BIND.ROLE","Bound roles and credential handles must be explicit bounded identifiers, never secret material.");
        if(PostgresCredentialHandle==NatsCredentialHandle)Fail("BIND.CREDENTIAL_ROLE","Storage and transport credential roles must be distinct.");
        // This is precisely BacktestingRunTargets' bounded name derivation. It does not claim those resources exist.
        var key=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(InfrastructureInstance+":"+RunId.ToString("N")+":"+Generation.ToString(CultureInfo.InvariantCulture))))[..32];
        var mutable=Path.GetFullPath(Path.Combine(StateRoot,"runs",key));
        return new(key,"ifm_backtest_"+key,"ifm_ticks_bt_"+key,"ifm_bt_rt_"+key,"BACKTEST_RUN_"+key,mutable,Path.Combine(mutable,"inputs"));
    }
    internal static bool Hash(string? value)=>value is {Length:64}&&value.All(char.IsAsciiHexDigitLower);
    internal static void Fail(string code,string message)=>throw new CaseContractException(code,"/runtimeBindings",message);
}
public sealed record RuntimeBindingTargets(string NamespaceKey,string PostgresDatabase,string ScyllaKeyspace,string RuntimePrincipal,
    string NatsAccount,string MutableDirectory,string InputDirectory);
