using IFM.Qualification.EsDailyLiveSource;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Framework.SequenceId;
using Xunit;
public sealed class LiveReadOnlyPreparationSourcesTests
{
 static readonly string[] Names=["ConfigurationDbConnection","SecuritiesDbConnection","EventSourceActorDbConnection","ReferenceDbConnection","MarketDataDbConnection"];
 [Fact] public void Every_admitted_connection_is_session_readonly_in_a_separate_pool()
 {
  var original=ApplicationStorageConnections.CreatePostgres("Host=127.0.0.1;Database=UnitOnly;Username=UnitOnly;Password=UnitOnly");
  var read=LiveReadOnlyPreparationSources.ReadOnlySettings(original,17);
  foreach(var name in Names){var b=new NpgsqlConnectionStringBuilder(read[name].ConnectionString);Assert.Equal("-c default_transaction_read_only=on",b.Options);Assert.Equal("IFM.IN04.ColdReadOnly.v2",b.ApplicationName);Assert.Equal(17,b.CommandTimeout);Assert.Equal("UnitOnly",b.Database);Assert.True(string.IsNullOrEmpty(new NpgsqlConnectionStringBuilder(original[name].ConnectionString).Options));}
 }
 [Fact] public void Existing_session_options_cannot_override_readonly_admission()
 {var original=ApplicationStorageConnections.CreatePostgres("Host=127.0.0.1;Database=UnitOnly;Username=UnitOnly;Options=-c default_transaction_read_only=off");Assert.Throws<InvalidDataException>(()=>LiveReadOnlyPreparationSources.ReadOnlySettings(original));}
 [Fact] public void Infinite_or_oversized_query_timeout_is_not_admitted(){var original=ApplicationStorageConnections.CreatePostgres("Host=127.0.0.1;Database=UnitOnly;Username=UnitOnly");Assert.Throws<InvalidDataException>(()=>LiveReadOnlyPreparationSources.ReadOnlySettings(original,0));Assert.Throws<InvalidDataException>(()=>LiveReadOnlyPreparationSources.ReadOnlySettings(original,121));}
 [Fact] public async Task Composition_has_no_hosted_services_or_financial_owner_and_unlisted_queries_fail_before_transport()
 {
  var settings=ApplicationStorageConnections.CreatePostgres("Host=127.0.0.1;Port=1;Database=UnitOnly;Username=UnitOnly;Timeout=1");
  var collection=LiveReadOnlyPreparationSources.Create(settings,new ConfigurationBuilder().Build(),TimeProvider.System,new CmeFuturesMarketSessionCalendar());
  EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(collection);Assert.DoesNotContain(collection,d=>d.ServiceType==typeof(IHostedService));
  await using var services=collection.BuildServiceProvider();var market=services.GetRequiredService<IMarketDataQueryApi>();
  Assert.Throws<NotSupportedException>(()=>{_ = market.GetRolloverFuturesContractsAsync("ES");});
  var sequence=services.GetRequiredService<ISequenceIdGenerator>();Assert.Throws<NotSupportedException>(()=>sequence.GetSequenceIdAsync(default));
 }
}
