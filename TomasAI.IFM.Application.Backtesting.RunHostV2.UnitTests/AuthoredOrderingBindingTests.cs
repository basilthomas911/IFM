using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost;
public sealed class AuthoredOrderingBindingTests
{
 [Fact]public void Actual_authored_profile_binds_exact_three_materialized_market_owners_and_rejects_foreign_source()
 {
  var root=FindRoot();var p=Path.Combine(root,".artifacts/w05/profiles/morning-bull-profit-v6-ordering-v1/ordering-profile.json");var bytes=File.ReadAllBytes(p);var dataset=JsonSerializer.Deserialize<ReplayEsDataset>(File.ReadAllBytes(Path.Combine(root,".artifacts/w04/private/materialization-new-case-v6/runs/a7968af94a51d2518061c8ef167dc5dd/inputs/source.json")))!;
  var schemas=ReplayQualifiedOrderingBinding.RuntimeMarketSourceSchemas(dataset);Assert.Equal(3,schemas.Count);var gen=new ReplayGeneration(Guid.NewGuid(),1);var clock=new ReplayTimeProvider(DateTimeOffset.Parse("2026-11-04T14:25:00Z"),gen);var barrier=new ReplayCausalBarrier(gen);var registry=new ReplayCausalWorkRegistry(clock,barrier);
  using var doc=JsonDocument.Parse(bytes);var r=doc.RootElement;var source=r.GetProperty("SourcesSha256").GetString()!;var timer=r.GetProperty("TimerProfileSha256").GetString()!;var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
  var bound=ReplayQualifiedOrderingBinding.Bind(bytes,hash,source,timer,clock,barrier,registry,schemas);Assert.Equal(hash,bound.ProfileAuthoritySha256);Assert.Equal(18,bound.Profile.Sources.Count(s=>s.Stage=="Preparation"));Assert.Equal(31,bound.Profile.Timers.Length);
  var otherGen=new ReplayGeneration(Guid.NewGuid(),1);var otherClock=new ReplayTimeProvider(clock.GetUtcNow(),otherGen);var otherBarrier=new ReplayCausalBarrier(otherGen);var foreign=schemas.ToDictionary(p=>p.Key,p=>p.Value);foreign[foreign.Keys.First()]=new string('f',64);
  Assert.Throws<InvalidDataException>(()=>ReplayQualifiedOrderingBinding.Bind(bytes,hash,source,timer,otherClock,otherBarrier,new(otherClock,otherBarrier),foreign));
 }
 static string FindRoot(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null){if(File.Exists(Path.Combine(d.FullName,"tools/backtesting/AuthorMorningBullOrderingProfile.py")))return d.FullName;d=d.Parent;}throw new DirectoryNotFoundException();}
}
