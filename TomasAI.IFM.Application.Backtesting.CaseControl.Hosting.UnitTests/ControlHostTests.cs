using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

public sealed class ControlHostTests
{
    const string Token="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    [Fact] public async Task Capability_scope_and_loopback_are_checked_before_parsing_or_preparation()
    {
        var authorization=new ControlCapabilityAuthorization(Token,[ControlPermission.Read]);var calls=0;
        var context=Context("not-json",Token);var denied=await CaseControlHttp.Execute(context,authorization,ControlPermission.Start,(_,_)=>{calls++;return Task.FromResult<IResult>(Results.Ok());});
        Assert.Equal(403,((IStatusCodeHttpResult)denied).StatusCode);Assert.Equal(0,calls);
        context=Context("not-json",new string('b',64));denied=await CaseControlHttp.Execute(context,authorization,ControlPermission.Read,(_,_)=>{calls++;return Task.FromResult<IResult>(Results.Ok());});
        Assert.Equal(401,((IStatusCodeHttpResult)denied).StatusCode);
        context=Context("not-json",Token);context.Connection.RemoteIpAddress=IPAddress.Parse("192.0.2.1");denied=await CaseControlHttp.Execute(context,authorization,ControlPermission.Read,(_,_)=>{calls++;return Task.FromResult<IResult>(Results.Ok());});
        Assert.Equal(401,((IStatusCodeHttpResult)denied).StatusCode);Assert.Equal(0,calls);
    }
    [Theory][InlineData("{\"x\":1,\"x\":2}")][InlineData("{\"nested\":{\"x\":1,\"x\":2}}")][InlineData("[]")]
    public void Strict_request_parser_rejects_duplicate_or_nonobject_inputs(string text)=>Assert.ThrowsAny<Exception>(()=>StrictControlJson.Parse(Encoding.UTF8.GetBytes(text)));
    [Fact] public async Task Catalog_verifies_exact_stage_identities_and_never_accepts_a_changed_pin()
    {
        using var fixture=new Fixture();var input=new JsonObject{["schemaVersion"]=2,["caseSha256"]=fixture.CatalogEntry.CaseSha256};
        var catalog=new QualifiedCaseCatalog([fixture.CatalogEntry]);var qualified=await catalog.VerifyAsync(input,default);Assert.Equal(fixture.CatalogEntry.QualifiedResolved.Sha256,qualified.ResolvedCaseSha256);
        File.AppendAllText(fixture.CatalogEntry.CoverageReceipt.Path," ");
        var failure=await Assert.ThrowsAsync<CaseControlException>(()=>catalog.VerifyAsync(input,default));Assert.Equal("CATALOG.PIN_CHANGED",failure.Code);
    }
    [Fact] public async Task Unknown_case_never_opens_an_unavailable_catalog_file()
    {
        using var fixture=new Fixture();var entry=fixture.CatalogEntry with{CaseManifest=new(Path.Combine(fixture.Root,"missing.json"),fixture.CatalogEntry.CaseSha256)};
        var catalog=new QualifiedCaseCatalog([entry]);var failure=await Assert.ThrowsAsync<CaseControlException>(()=>catalog.VerifyAsync(new(){["schemaVersion"]=2,["caseSha256"]=new string('b',64)},default));Assert.Equal("CONTROL.CASE.NOT_QUALIFIED",failure.Code);
    }
    [Fact] public async Task Actual_endpoint_mapping_returns_safe_protocol_errors_without_starting_a_server_or_worker()
    {
        using var fixture=new Fixture();var authorization=new ControlCapabilityAuthorization(Token,[ControlPermission.Read,ControlPermission.Start]);
        var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="IsolatedHostFixture",coverage="Complete",exportRevision="FixtureOnly",sourceSchemaSha256=new string('1',64),sourceSnapshotSha256=new string('2',64),writerAdmissionClosed=true,operations=Array.Empty<object>()}));
        var store=VersionedControlStore.Open(Path.Combine(fixture.Root,"control"),inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);
        var controller=new CaseController(store,lease,new QualifiedCaseCatalog([fixture.CatalogEntry]),new UnavailableNormalWorkerBoundary(),authorization);
        var builder=WebApplication.CreateSlimBuilder();await using var app=builder.Build();app.MapCaseControlV2(controller,authorization,store);
        var routes=((IEndpointRouteBuilder)app).DataSources.SelectMany(source=>source.Endpoints).OfType<RouteEndpoint>().ToArray();
        Assert.DoesNotContain(routes,row=>row.RoutePattern.RawText!.Contains("advance",StringComparison.OrdinalIgnoreCase)||row.RoutePattern.RawText!.Contains("report",StringComparison.OrdinalIgnoreCase));
        var route=routes.Single(row=>row.RoutePattern.RawText=="/api/backtesting/v2/start");
        var context=Context(JsonSerializer.Serialize(new{operationId=Guid.NewGuid(),expectedRevision=0,submittedInputs=new{schemaVersion=2,caseSha256=fixture.CatalogEntry.CaseSha256}}),Token);
        context.RequestServices=app.Services;await route.RequestDelegate!(context);Assert.Equal(503,context.Response.StatusCode);
        var state=await controller.ReadStatusAsync(Token);Assert.Null(state.Current);Assert.Equal(0,state.LastGeneration);
        Assert.Contains(state.Journal!,row=>row.Kind=="StartRejected");
        context=Context("{\"operationId\":1,\"operationId\":2}",Token);context.RequestServices=app.Services;await route.RequestDelegate!(context);Assert.Equal(400,context.Response.StatusCode);
        var legacy=routes.Single(row=>row.RoutePattern.RawText=="/api/backtesting/start");
        context=Context(JsonSerializer.Serialize(new{operationId=Guid.NewGuid(),startDate="2026-11-04",endDateInclusive="2026-11-04",initialCapitalUsd=50000,sourceManifestSha256=new string('1',64),strategyPresetSha256=new string('2',64)}),Token);context.RequestServices=app.Services;
        await legacy.RequestDelegate!(context);Assert.Equal(426,context.Response.StatusCode);Assert.Null((await controller.ReadStatusAsync(Token)).Current);
        context=Context("{\"operationId\":\"bad\",\"OperationId\":\"bad\"}",Token);context.RequestServices=app.Services;await legacy.RequestDelegate!(context);Assert.Equal(400,context.Response.StatusCode);
    }
    [Fact] public async Task New_run_reservations_are_disjoint_and_never_reinitialize_an_existing_namespace()
    {
        using var fixture=new Fixture();var config=new ControlRuntimeConfiguration(new string('f',32),Path.Combine(fixture.Root,"runtime"),"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-role","nats-role","emulator-account");
        ControlAttempt Attempt(long generation)=>new(Guid.NewGuid(),generation,Guid.NewGuid(),new string('1',64),new string('2',64),new string('3',64),1,1,ControlPhase.Accepted,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.Parse("2026-11-04T14:25:00Z"),DateTimeOffset.Parse("2026-11-04T14:38:00Z"),new());
        var first=Attempt(1);var second=Attempt(2);var one=await FreshAttemptRuntimeBindings.ReserveFreshAsync(first,config);var two=await FreshAttemptRuntimeBindings.ReserveFreshAsync(second,config);Assert.NotEqual(one,two);
        Assert.NotEqual(FreshAttemptRuntimeBindings.Create(first,config).Validate().PostgresDatabase,FreshAttemptRuntimeBindings.Create(second,config).Validate().PostgresDatabase);
        await Assert.ThrowsAsync<CaseControlException>(()=>FreshAttemptRuntimeBindings.ReserveFreshAsync(first,config));
        Assert.False(JsonNode.Parse(File.ReadAllText(one))!["ResourcesProvisioned"]!.GetValue<bool>());
    }
    static DefaultHttpContext Context(string text,string capability)
    {var http=new DefaultHttpContext();http.Connection.RemoteIpAddress=IPAddress.Loopback;http.Request.Method="POST";http.Request.Headers.Authorization="Bearer "+capability;http.Request.Body=new MemoryStream(Encoding.UTF8.GetBytes(text));http.Response.Body=new MemoryStream();return http;}
    sealed class Fixture:IDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"ifm-w03-host-tests-"+Guid.NewGuid().ToString("N"));public ControlCaseCatalogEntry CatalogEntry{get;}
        public Fixture()
        {
            Directory.CreateDirectory(Root);var manifest=JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","ApplicationBacktestCase.v1.json")))!.AsObject();var m=Write("case",manifest);
            var schema=Write("schema",new JsonObject{["caseId"]=manifest["caseId"]!.DeepClone()});
            var coverage=new JsonObject{["coverageValidated"]=true,["coverageScope"]="OfflineSourceAndOwner.v1",["packageSha256"]=m.Sha256,["resolvedSha256"]=schema.Sha256,["gates"]=new JsonArray(new JsonObject{["status"]="Validated"})};var c=Write("coverage",coverage);
            var q=Write("qualified",new JsonObject{["caseId"]=manifest["caseId"]!.DeepClone(),["resolutionStatus"]="CoverageValidated",["coverageValidated"]=true,["schemaResolvedSha256"]=schema.Sha256,["coverageReceiptSha256"]=CanonicalJson.Hash(coverage)});
            var o=Write("oracle",new JsonObject{["Complete"]=true,["ExactCaseSha256"]=m.Sha256,["AssertionsSha256"]=manifest["assertions"]!["sha256"]!.DeepClone()});CatalogEntry=new(m.Sha256,m,schema,q,c,o);
        }
        ControlPinnedFile Write(string name,JsonObject node){var path=Path.Combine(Root,name+".json");var bytes=CanonicalJson.Serialize(node);File.WriteAllBytes(path,bytes);return new(path,Convert.ToHexStringLower(SHA256.HashData(bytes)));}
        public void Dispose(){var path=Path.GetFullPath(Root);if(!path.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(path).StartsWith("ifm-w03-host-tests-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture cleanup target");Directory.Delete(path,true);}
    }
}
