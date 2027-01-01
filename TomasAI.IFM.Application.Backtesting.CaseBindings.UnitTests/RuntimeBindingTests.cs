using System.IO.Compression;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

public sealed class RuntimeBindingTests
{
    static RuntimeBindingRequest Request()=>new(Guid.Parse("11111111-2222-3333-4444-555555555555"),3,new string('a',64),new string('b',32),Path.Combine(Path.GetTempPath(),"ifm-binding-components"),"127.0.0.1",15432,"nats://127.0.0.1:14222","private-pg-role","private-nats-role","emulator-account");
    [Fact] public void Runtime_names_are_deterministic_and_distinct_per_generation_and_infrastructure()
    {
        var request=Request();var first=request.Validate();Assert.Equal(first,request.Validate());Assert.NotEqual(first,(request with{Generation=4}).Validate());Assert.NotEqual(first,(request with{InfrastructureInstance=new string('c',32)}).Validate());
        Assert.StartsWith("ifm_backtest_",first.PostgresDatabase);Assert.Equal("BACKTEST_RUN_"+first.NamespaceKey,first.NatsAccount);Assert.Equal("ifm_bt_rt_"+first.NamespaceKey,first.RuntimePrincipal);Assert.EndsWith(Path.Combine("runs",first.NamespaceKey,"inputs"),first.InputDirectory);
    }
    [Theory][InlineData("postgresql://user:password@host")][InlineData("host;Password=secret")][InlineData("")]
    public void Connection_strings_cannot_be_disguised_as_hosts(string host)=>Assert.Throws<CaseContractException>(()=>(Request() with{PostgresHost=host}).Validate());
    [Theory][InlineData("nats://user:password@127.0.0.1:14222")][InlineData("http://127.0.0.1:14222")][InlineData("nats://127.0.0.1:14222/account")]
    public void Endpoints_cannot_embed_secrets_or_select_a_different_transport(string endpoint)=>Assert.Throws<CaseContractException>(()=>(Request() with{NatsUrl=endpoint}).Validate());
    [Fact] public void Credential_roles_and_logical_owner_identity_are_required()
    {Assert.Throws<CaseContractException>(()=>(Request() with{NatsCredentialHandle="private-pg-role"}).Validate());Assert.Throws<CaseContractException>(()=>(Request() with{RunId=Guid.Empty}).Validate());Assert.Throws<CaseContractException>(()=>(Request() with{RequestSha256="latest"}).Validate());Assert.Throws<CaseContractException>(()=>(Request() with{StateRoot="relative"}).Validate());}
    [Theory][InlineData("../escape")][InlineData("sub/file")][InlineData("C:/escape")][InlineData("directory/")]
    public void ZIP_paths_are_never_used_as_filesystem_destinations(string name)
    {using var memory=Zip((name,new byte[]{1}));using var zip=new ZipArchive(memory);Assert.Throws<CaseContractException>(()=>PreparedHistoryBundle.ValidateArchive(zip,new Dictionary<string,(long,string)>(),new string('b',64)));}
    [Fact] public void ZIP_roster_requires_exact_name_length_unique_regular_entries()
    {
        var bytes=new byte[]{1,2,3};var hash=Hash(bytes);var bundle=new string('b',64);var expected=new Dictionary<string,(long,string)>{{hash,(3,bundle)}};
        using(var memory=Zip((hash,bytes)))using(var zip=new ZipArchive(memory))PreparedHistoryBundle.ValidateArchive(zip,expected,bundle);
        using(var memory=Zip((hash,bytes),(hash,bytes)))using(var zip=new ZipArchive(memory))Assert.Throws<CaseContractException>(()=>PreparedHistoryBundle.ValidateArchive(zip,expected,bundle));
        using(var memory=Zip((hash,new byte[]{1})))using(var zip=new ZipArchive(memory))Assert.Throws<CaseContractException>(()=>PreparedHistoryBundle.ValidateArchive(zip,expected,bundle));
        using(var memory=new MemoryStream()){using(var write=new ZipArchive(memory,ZipArchiveMode.Create,true)){var entry=write.CreateEntry(hash);entry.ExternalAttributes=0xA000<<16;using var stream=entry.Open();stream.Write(bytes);}memory.Position=0;using var zip=new ZipArchive(memory);Assert.Throws<CaseContractException>(()=>PreparedHistoryBundle.ValidateArchive(zip,expected,bundle));}
    }
    [Fact] public async Task Actual_decompressed_bytes_are_hash_checked_and_bounded_including_short_overlong_and_tampered_payloads()
    {
        var bytes=new byte[]{1,2,3};using var valid=new MemoryStream(bytes);using var destination=new MemoryStream();Assert.Equal(3,await PreparedHistoryBundle.CopyVerifiedPayloadAsync(valid,destination,3,Hash(bytes),default));Assert.Equal(bytes,destination.ToArray());
        foreach(var (data,length,hash) in new[]{(new byte[]{1,2},3L,Hash(bytes)),(new byte[]{1,2,3,4},3L,Hash(bytes)),(new byte[]{3,2,1},3L,Hash(bytes))})
        {using var input=new MemoryStream(data);using var output=new MemoryStream();await Assert.ThrowsAsync<CaseContractException>(()=>PreparedHistoryBundle.CopyVerifiedPayloadAsync(input,output,length,hash,default));}
    }
    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    static MemoryStream Zip(params (string Name,byte[] Bytes)[] entries)
    {var memory=new MemoryStream();using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true))foreach(var item in entries){var entry=zip.CreateEntry(item.Name);using var output=entry.Open();output.Write(item.Bytes);}memory.Position=0;return memory;}
}
