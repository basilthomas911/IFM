using Ifm.SnapshotFinancialRamRecoveryHost;
using TomasAI.IFM.Application.Backtesting.Messaging;

public sealed class RamRetainedTransportProfileTests
{
 static readonly Guid Run=Guid.Parse("5fce6c67-7d89-4854-83b2-2fc8bfe68713");
 static Dictionary<string,string?> Configuration(int port,string url)=>new()
 {
  ["Storage:PostgresConnection"]=$"Host=127.0.0.1;Port={port};Database=ifm_ram_{Run:N}",
  ["IFM_TEST_NATS_URL"]=url,["Nats:Username"]=$"ifm_ram_{Run:N}",["Nats:Password"]="nonsecret-test-only"
 };
 [Theory]
 [InlineData(15432,BacktestingNatsOptions.DedicatedUrl)]
 [InlineData(64082,BacktestingNatsOptions.IsolatedQualificationUrl)]
 public void Exact_existing_isolated_pair_preserves_run_principal(int port,string url)
 {
  var selected=RamRetainedTransportProfile.Require(Configuration(port,url),Run);
  Assert.Equal(port,selected.PostgresPort);Assert.Equal(url,selected.NatsUrl);Assert.Equal($"ifm_ram_{Run:N}",selected.Principal);
 }
 [Theory]
 [InlineData("mixed-pair")][InlineData("normal-nats")][InlineData("remote")][InlineData("foreign-database")]
 [InlineData("foreign-principal")][InlineData("missing-password")][InlineData("missing-connection")]
 public void No_fallback_to_foreign_or_development_endpoint(string fault)
 {
  var c=Configuration(64082,BacktestingNatsOptions.IsolatedQualificationUrl);
  switch(fault){
   case "mixed-pair":c["IFM_TEST_NATS_URL"]=BacktestingNatsOptions.DedicatedUrl;break;
   case "normal-nats":c["IFM_TEST_NATS_URL"]="nats://127.0.0.1:4222";break;
   case "remote":c["Storage:PostgresConnection"]=$"Host=example.invalid;Port=64082;Database=ifm_ram_{Run:N}";break;
   case "foreign-database":c["Storage:PostgresConnection"]="Host=127.0.0.1;Port=64082;Database=ifm";break;
   case "foreign-principal":c["Nats:Username"]="ifm_dev";break;
   case "missing-password":c["Nats:Password"]=null;break;
   default:c.Remove("Storage:PostgresConnection");break;
  }
  Assert.Throws<InvalidDataException>(()=>RamRetainedTransportProfile.Require(c,Run));
 }
}
