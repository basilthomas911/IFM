using Npgsql;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
public sealed class ObserverAdapterTests
{
 static string H=>new('a',64);
 static SupervisionProfile Profile()=>new(H,"W10Fixture",600,30,60,300,30,120,20,10,1024,1048576,64,4294967296,64,10737418240,5368709120,4294967296,1073741824,1000,2097152,4096,new(1,2,2048,1000,16,64,16384,65536,2097152,262144)){StartupCausalReceiptLimit=10000,DefaultCausalReceiptLimit=10000};
 sealed class Clock:TimeProvider
 {
  DateTimeOffset utc=DateTimeOffset.UtcNow;long tick;
  public override DateTimeOffset GetUtcNow()=>utc;public override long GetTimestamp()=>tick;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
  public void Advance(int ms){utc=utc.AddMilliseconds(ms);tick+=TimeSpan.FromMilliseconds(ms).Ticks;}
  public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)=>new Timer();
  sealed class Timer:ITimer{public bool Change(TimeSpan dueTime,TimeSpan period)=>true;public void Dispose(){}public ValueTask DisposeAsync()=>ValueTask.CompletedTask;}
 }
 sealed class Fixture:IDisposable
 {
  public readonly Guid Run=Guid.NewGuid(),Worker=Guid.NewGuid();public readonly Clock Time=new();public readonly AttemptSupervisor Owner;public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-w10-observer-"+Guid.NewGuid().ToString("N"));
  public Fixture(SupervisionProfile? profile=null){profile??=Profile();Owner=new(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),H,Time.GetUtcNow(),profile,Time).BindRun(Run,1),_=>{},Time);}
  public BacktestingChartReadContext Context=>new(Run,1,Worker,Guid.Parse("453b9c7e-3243-4d0d-a960-ed6bbbecb4d1"),"ES20261218",new(2026,11,4),DateTimeOffset.Parse("2026-11-04T14:34:00Z"));
  public BacktestingChartPublisher Publisher(Reader reader){var value=new BacktestingChartPublisher(Run,1,Worker,()=>[Context],reader,Root);value.BindSupervision(Owner);return value;}
  public void Dispose(){Owner.Dispose();if(Directory.Exists(Root))Directory.Delete(Root,true);}
 }
 sealed class Reader: IBacktestingChartProjectionReader
 {
  public int Calls,Limit,Confirmed,Resets;public TaskCompletionSource? Block;public BacktestingChartPoint[] Points=[];
  public void ConfirmPublished(BacktestingChartProjectionBatch batch)=>Confirmed++;
  public void Reset()=>Resets++;
  public async Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context,CommittedMarketChartCursor? after,int limit,CancellationToken token){Calls++;Limit=limit;if(Block is not null)await Block.Task.WaitAsync(token);return new(null,false,Points,SourceRows:1);}
 }
 static IDbConnectionSettings Settings(string second="Host=127.0.0.1;Port=15432;Database=owned;Timeout=5;Command Timeout=30")=>new DbConnectionSettings().Add("MarketDataDbConnection","Host=127.0.0.1;Port=15432;Database=owned;Timeout=5;Command Timeout=30","System.Data.Postgres").Add("PortfolioDbConnection",second,"System.Data.Postgres");
 [Fact]public void Normal_and_chart_per_DSN_caps_preserve_the_existing_W04_guard()
 {
  using var f=new Fixture();using var access=new CaseAccessSession(new(1,new(f.Run,1,1,H,H),[new("postgres-application","connect","postgres://127.0.0.1:15432/owned/runtime")]),()=>{});
  var guarded=CaseAccessNamedConnectionSettings.Create(Settings(),access,"owned","runtime",()=>"runtime",["MarketDataDbConnection","PortfolioDbConnection"]);var policy=new W10ConnectionPoolPolicy(f.Owner);var normal=policy.WrapNormal(guarded);var chart=policy.WrapCharts(normal,["PortfolioDbConnection"]);
  var n=new NpgsqlConnectionStringBuilder(normal["MarketDataDbConnection"].ConnectionString);var c=new NpgsqlConnectionStringBuilder(chart["PortfolioDbConnection"].ConnectionString);Assert.Equal(62,n.MaxPoolSize);Assert.Equal(2,c.MaxPoolSize);Assert.Equal(W10ConnectionPoolPolicy.ChartOptions,c.Options);n.Username=c.Username="runtime";n.Password=c.Password="synthetic-only";policy.RequireResolvedConnectionString(n.ConnectionString);policy.RequireResolvedConnectionString(c.ConnectionString);Assert.Equal(2,policy.Snapshot().FinalResolvedSettingsValidated);Assert.Contains("independent readback required",policy.Snapshot().AggregateBoundAuthority);
 }
 [Fact]public void Original_W04_rejection_cannot_be_bypassed_by_pool_adaptation()
 {using var f=new Fixture();using var access=new CaseAccessSession(new(1,new(f.Run,1,1,H,H),[new("postgres-application","connect","postgres://127.0.0.1:15432/foreign/runtime")]),()=>{});var guarded=CaseAccessNamedConnectionSettings.Create(Settings(),access,"owned","runtime",()=>"runtime",["MarketDataDbConnection"]);Assert.Throws<CaseAccessException>(()=>new W10ConnectionPoolPolicy(f.Owner).WrapNormal(guarded)["MarketDataDbConnection"].ConnectionString);}
 [Fact]public void Real_financial_timeout_and_nonpooled_subscription_variants_remain_unchanged()
 {
  using var f=new Fixture();var p=new W10ConnectionPoolPolicy(f.Owner);var normal=p.WrapNormal(Settings());var value=new NpgsqlConnectionStringBuilder(normal["MarketDataDbConnection"].ConnectionString){Username="runtime",Password="synthetic"};p.RequireResolvedConnectionString(value.ConnectionString);value.CommandTimeout=120;p.RequireResolvedConnectionString(value.ConnectionString);value.Pooling=false;value.KeepAlive=1;p.RequireResolvedConnectionString(value.ConnectionString);Assert.Equal(3,p.Snapshot().ObservedNormalDsnVariants);Assert.Equal(120,value.CommandTimeout);Assert.False(value.Pooling);
 }
 [Fact]public void Unknown_transformed_variant_is_rejected_before_open()
 {using var f=new Fixture();var p=new W10ConnectionPoolPolicy(f.Owner);var value=new NpgsqlConnectionStringBuilder(p.WrapNormal(Settings())["MarketDataDbConnection"].ConnectionString){CommandTimeout=60};Assert.Throws<SupervisionException>(()=>p.RequireResolvedConnectionString(value.ConnectionString));}
 [Fact]public void Pool_widening_is_rejected_before_the_caller_can_open()
 {using var f=new Fixture();var p=new W10ConnectionPoolPolicy(f.Owner);var value=new NpgsqlConnectionStringBuilder(p.WrapNormal(Settings())["MarketDataDbConnection"].ConnectionString){MaxPoolSize=100};Assert.Throws<SupervisionException>(()=>p.RequireResolvedConnectionString(value.ConnectionString));Assert.Equal(0,p.Snapshot().FinalResolvedSettingsValidated);}
 [Fact]public void Other_DSN_semantics_are_not_silently_coalesced()
 {using var f=new Fixture();var p=new W10ConnectionPoolPolicy(f.Owner);var value=new NpgsqlConnectionStringBuilder(p.WrapNormal(Settings())["MarketDataDbConnection"].ConnectionString){SearchPath="foreign_schema"};Assert.Throws<SupervisionException>(()=>p.RequireResolvedConnectionString(value.ConnectionString));}
 [Fact]public void Equivalent_keyword_order_is_canonicalized()
 {using var f=new Fixture();var s=new W10ConnectionPoolPolicy(f.Owner).WrapNormal(Settings("Command Timeout=30;Database=owned;Port=15432;Host=127.0.0.1;Timeout=5"));Assert.Equal(s["MarketDataDbConnection"].ConnectionString,s["PortfolioDbConnection"].ConnectionString);}
 [Fact]public void Chart_named_settings_do_not_expand_the_original_roster()
 {using var f=new Fixture();var charts=new W10ConnectionPoolPolicy(f.Owner).WrapCharts(Settings(),["MarketDataDbConnection"]);Assert.Throws<SupervisionException>(()=>charts["PortfolioDbConnection"]);}
 [Fact]public async Task Slow_reads_are_single_flight_and_missed_ticks_do_not_catch_up()
 {using var f=new Fixture();var reader=new Reader{Block=new(TaskCreationOptions.RunContinuationsAsynchronously)};var p=f.Publisher(reader);var first=p.PollOnceAsync(default);Assert.False(await p.PollOnceAsync(default));Assert.Equal(1,reader.Calls);reader.Block.SetResult();Assert.True(await first);Assert.False(await p.PollOnceAsync(default));f.Time.Advance(1000);Assert.True(await p.PollOnceAsync(default));Assert.Equal(2,reader.Calls);}
 [Fact]public async Task Actual_page_and_serialized_wire_bytes_are_bounded()
 {using var f=new Fixture(Profile() with{PageItems=1});var reader=new Reader{Points=[Point("1","price"),Point("2","price")]};var p=f.Publisher(reader);await p.PollOnceAsync(default);Assert.Equal(1,reader.Limit);var page=await p.GetAsync();Assert.NotNull(page);Assert.Single(page.Charts["price"].Series[0].Points);Assert.True(page.History.HasMore);var bytes=p.SerializeResponse(page);Assert.True(bytes.Length<=f.Owner.Profile.ResponseBytes);Assert.Contains("\"charts\"",System.Text.Encoding.UTF8.GetString(bytes));}
 static BacktestingChartPoint Point(string id,string chart)=>new(id,chart,"Series","blue",DateTimeOffset.Parse("2026-11-04T14:33:00Z"),1);
 [Theory][InlineData("plot")][InlineData("metadata")][InlineData("response")]
 public async Task Oversized_actual_serialized_plot_metadata_and_response_fail_closed(string cap)
 {var profile=Profile();profile=cap switch{"plot"=>profile with{Chart=profile.Chart with{PlotBytes=8}},"metadata"=>profile with{Chart=profile.Chart with{MetadataBytes=8}},_=>profile with{ResponseBytes=8}};using var f=new Fixture(profile);var p=f.Publisher(new Reader{Points=[Point("1","price")]});await p.PollOnceAsync(default);await Assert.ThrowsAsync<SupervisionException>(()=>p.GetAsync());Assert.NotNull(f.Owner.Snapshot().Failure);}
 [Fact]public async Task Too_many_charts_are_not_silently_dropped()
 {using var f=new Fixture(Profile() with{Chart=Profile().Chart with{Charts=1}});var p=f.Publisher(new Reader{Points=[Point("1","price"),Point("2","vx")]});await p.PollOnceAsync(default);await Assert.ThrowsAsync<SupervisionException>(()=>p.GetAsync());}
 [Fact]public async Task Admission_seal_stops_new_database_observation()
 {using var f=new Fixture();var reader=new Reader();var p=f.Publisher(reader);f.Owner.SealAdmission();await Assert.ThrowsAsync<SupervisionException>(()=>p.PollOnceAsync(default));Assert.Equal(0,reader.Calls);}
 [Fact]public void A_publisher_cannot_bind_another_attempts_budget()
 {using var f=new Fixture();var p=new BacktestingChartPublisher(Guid.NewGuid(),1,f.Worker,()=>[f.Context],new Reader(),f.Root);Assert.Throws<SupervisionException>(()=>p.BindSupervision(f.Owner));}
 [Fact]public async Task Sealed_normal_reader_is_wrapped_without_altering_its_batch_or_acknowledgement()
 {using var f=new Fixture();var inner=new Reader{Points=[Point("1","price")]};var wrapper=new W10BoundedChartProjectionReader(inner,f.Owner);var batch=await wrapper.ReadAsync(f.Context,null,10,default);Assert.Same(inner.Points,batch.Points);wrapper.ConfirmPublished(batch);wrapper.Reset();Assert.Equal(1,inner.Confirmed);Assert.Equal(1,inner.Resets);}
 [Fact]public async Task Oversized_source_metadata_fails_before_publisher_acknowledgement()
 {using var f=new Fixture(Profile() with{Chart=Profile().Chart with{MetadataBytes=8}});var inner=new Reader();var wrapper=new W10BoundedChartProjectionReader(inner,f.Owner);await Assert.ThrowsAsync<SupervisionException>(()=>wrapper.ReadAsync(f.Context,null,10,default));Assert.Equal(0,inner.Confirmed);}
 [Fact]public async Task A_source_page_over_the_profile_limit_is_rejected_before_reading()
 {using var f=new Fixture(Profile() with{PageItems=1});var inner=new Reader();await Assert.ThrowsAsync<SupervisionException>(()=>new W10BoundedChartProjectionReader(inner,f.Owner).ReadAsync(f.Context,null,2,default));Assert.Equal(0,inner.Calls);}
 sealed class Routes(IServiceProvider provider):IEndpointRouteBuilder
 {public IServiceProvider ServiceProvider=>provider;public ICollection<EndpointDataSource> DataSources{get;}=new List<EndpointDataSource>();public IApplicationBuilder CreateApplicationBuilder()=>new ApplicationBuilder(provider);}
 static async Task<DefaultHttpContext> InvokeEndpoint(Fixture fixture,BacktestingChartPublisher publisher,IServiceProvider services)
 {
  var routes=new Routes(services);routes.MapBacktestingReadonlyCharts(()=>publisher,fixture.Run,1,new TomasAI.IFM.Application.Backtesting.Control.BacktestingControlHttpAccess(H));
  var http=new DefaultHttpContext{RequestServices=services};http.Connection.RemoteIpAddress=IPAddress.Loopback;http.Request.Method="GET";http.Request.Headers.Authorization="Bearer "+H;http.Request.Headers["X-IFM-Backtesting-Run"]=fixture.Run.ToString();http.Request.Headers["X-IFM-Backtesting-Generation"]="1";http.Request.QueryString=new("?limit=1");http.Response.Body=new MemoryStream();
  await routes.DataSources.SelectMany(source=>source.Endpoints).OfType<RouteEndpoint>().Single().RequestDelegate!(http);return http;
 }
 [Fact]public async Task Actual_endpoint_writes_the_exact_checked_bytes_without_starting_a_server()
 {using var f=new Fixture();var publisher=f.Publisher(new Reader{Points=[Point("1","price")]});await publisher.PollOnceAsync(default);using var services=new ServiceCollection().AddLogging().AddRouting().BuildServiceProvider();var http=await InvokeEndpoint(f,publisher,services);Assert.Equal(200,http.Response.StatusCode);Assert.Equal("application/json; charset=utf-8",http.Response.ContentType);var page=(await publisher.GetAsync(limit:1))!;var expected=publisher.SerializeResponse(page);Assert.Equal(expected,((MemoryStream)http.Response.Body).ToArray());var ordinary=new DefaultHttpContext{RequestServices=services};ordinary.Response.Body=new MemoryStream();await Results.Json(page).ExecuteAsync(ordinary);Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(((MemoryStream)ordinary.Response.Body).ToArray()),System.Text.Json.Nodes.JsonNode.Parse(((MemoryStream)http.Response.Body).ToArray())));}
 [Fact]public async Task Actual_endpoint_resource_rejection_has_no_oversized_error_body()
 {using var f=new Fixture(Profile() with{ResponseBytes=8});var publisher=f.Publisher(new Reader{Points=[Point("1","price")]});await publisher.PollOnceAsync(default);using var services=new ServiceCollection().AddLogging().AddRouting().BuildServiceProvider();var http=await InvokeEndpoint(f,publisher,services);Assert.Equal(413,http.Response.StatusCode);Assert.Equal(0,http.Response.Body.Length);}
}
