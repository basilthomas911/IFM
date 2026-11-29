using FluentAssertions;
using IFM.TradeFixtureIsolation;
using Npgsql;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Framework.Serialization;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.TradeDb;

public sealed class TradeFixtureIsolationTests(TradeFlowStorageFixture fixture):IClassFixture<TradeFlowStorageFixture>
{
    [Fact]
    public void Storage_fixture_always_uses_a_dedicated_database_and_non_development_port()
    {
        var c=new NpgsqlConnectionStringBuilder(fixture.ConnectionString);
        c.Host.Should().Be("127.0.0.1");c.Port.Should().NotBe(5432);
        c.Database.Should().StartWith("ifm_storagetradeflow_");
    }

    [Theory]
    [InlineData("origin")]
    [InlineData("broker")]
    [InlineData("contract")]
    [InlineData("fill")]
    [InlineData("closed")]
    public void Correction_refuses_unrelated_trades_and_conflicting_execution_evidence(string change)
    {
        var f=Inputs(980001);
        var order=change=="origin"?f.Order with{Origin="DevelopmentTrading"}:f.Order;
        var execution=change=="broker"?f.Execution with{Channel=ExecutionChannel.Broker}:f.Execution;
        var trade=change switch {
            "contract"=>f.Trade with{Legs=[f.Trade.Legs[0] with{ContractId="NQ-980001"}]},
            "fill"=>f.Trade with{OriginalFills=[f.Trade.OriginalFills[0] with{Price=6000}]},
            "closed"=>f.Trade with{Status=EstablishedTradeStatus.Closed}, _=>f.Trade};
        Action correct=()=>FixtureCorrection.Correct(order,execution,trade,f.Position,f.Position.AsOfUtc.AddDays(1));
        correct.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData("Host=localhost;Database=ifm_application_development","Host=localhost;Database=ifm_application_development")]
    [InlineData("Host=remote;Database=ifm_application_development","Host=localhost;Database=ifm_fixture_archive_1")]
    [InlineData("Host=localhost;Database=production","Host=localhost;Database=ifm_fixture_archive_1")]
    public void Isolation_rejects_shared_or_unrecognized_database_endpoints(string source,string target)
        =>FluentActions.Invoking(()=>FixtureIsolation.ValidateEndpoints(source,target)).Should().Throw<InvalidDataException>();

    [Theory]
    [InlineData("financial",980021)]
    [InlineData("events",980031)]
    [InlineData("accepted",980041)]
    [InlineData("extra",980051)]
    public async Task Live_business_evidence_or_unrecognized_rows_block_isolation_without_source_changes(string evidence,int portfolio)
    {
        var f=Inputs(portfolio);await Seed(f);var archive=await ArchiveConnection();
        await using var db=new NpgsqlConnection(fixture.ConnectionString);await db.OpenAsync();
        var ddl=evidence switch {
            "financial"=>"CREATE SCHEMA IF NOT EXISTS portfolio_financial; CREATE TABLE IF NOT EXISTS portfolio_financial.ledger_book(portfolio_id int)",
            "events"=>"CREATE TABLE IF NOT EXISTS event_stream_id(eventstream text)",
            "accepted"=>"CREATE SCHEMA IF NOT EXISTS portfolio; CREATE TABLE IF NOT EXISTS portfolio.accepted_trade_order(portfolio_id int)",
            _=>"CREATE TABLE trade.unrecognized_fixture_route(portfolioid int)"};
        await using var command=new NpgsqlCommand(ddl,db);await command.ExecuteNonQueryAsync();
        command.CommandText=evidence switch {
            "financial"=>"INSERT INTO portfolio_financial.ledger_book VALUES($1)",
            "events"=>"INSERT INTO event_stream_id VALUES($1)",
            "accepted"=>"INSERT INTO portfolio.accepted_trade_order VALUES($1)",
            _=>"INSERT INTO trade.unrecognized_fixture_route VALUES($1)"};
        command.Parameters.AddWithValue(evidence=="events"?(object)$"Command.Trade.{portfolio}.fixture":portfolio);
        await command.ExecuteNonQueryAsync();
        await FluentActions.Awaiting(()=>FixtureIsolation.RunAsync(fixture.ConnectionString,archive,portfolio,f.Trade.Id.TradeId,false))
            .Should().ThrowAsync<InvalidDataException>();
        (await fixture.TradeDb.GetEstablishedTradeAsync(f.Trade.Id)).Should().BeEquivalentTo(f.Trade);
    }

    [Fact]
    public async Task Copy_before_detach_preserves_originals_corrects_metadata_and_replays_after_archive_commit_failure()
    {
        var f=Inputs(980011);await Seed(f);
        var archive=await ArchiveConnection();
        var preview=await FixtureIsolation.RunAsync(fixture.ConnectionString,archive,f.Trade.Id.PortfolioId,f.Trade.Id.TradeId,false);
        preview.Originals.Single(t=>t.Name=="strategy_position_history").Rows.Should().HaveCount(3);
        var originalTrade=await fixture.TradeDb.GetEstablishedTradeAsync(f.Trade.Id);
        await FluentActions.Awaiting(()=>FixtureIsolation.RunAsync(fixture.ConnectionString,archive,f.Trade.Id.PortfolioId,f.Trade.Id.TradeId,true,"wrong"))
            .Should().ThrowAsync<InvalidDataException>();
        await FluentActions.Awaiting(()=>FixtureIsolation.RunAsync(fixture.ConnectionString,archive,f.Trade.Id.PortfolioId,f.Trade.Id.TradeId,true,preview.EvidenceHash,
            ()=>throw new IOException("Simulated failure after durable archive, before source commit")))
            .Should().ThrowAsync<IOException>();
        (await fixture.TradeDb.GetEstablishedTradeAsync(f.Trade.Id)).Should().BeEquivalentTo(originalTrade);
        (await fixture.TradeDb.GetStrategyPositionHistoryAsync(f.Position.Id.PositionId,f.Position.AsOfUtc.AddDays(-1),DateTime.UtcNow.AddDays(1),20)).Items.Should().HaveCount(3);

        // A durable but damaged archive cannot authorize detaching the original source.
        await using(var archiveDb=new NpgsqlConnection(archive)) {
            await archiveDb.OpenAsync();
            await using var alter=new NpgsqlCommand("SELECT payload FROM trade.established_trade",archiveDb);
            var retained=(byte[])(await alter.ExecuteScalarAsync())!;
            alter.CommandText="UPDATE trade.established_trade SET payload=$1";alter.Parameters.AddWithValue(new byte[]{0});await alter.ExecuteNonQueryAsync();
            await FluentActions.Awaiting(()=>FixtureIsolation.RunAsync(fixture.ConnectionString,archive,f.Trade.Id.PortfolioId,f.Trade.Id.TradeId,true,preview.EvidenceHash))
                .Should().ThrowAsync<InvalidDataException>();
            (await fixture.TradeDb.GetEstablishedTradeAsync(f.Trade.Id)).Should().BeEquivalentTo(originalTrade);
            alter.Parameters.Clear();alter.Parameters.AddWithValue(retained);await alter.ExecuteNonQueryAsync();
        }

        var receipt=await FixtureIsolation.RunAsync(fixture.ConnectionString,archive,f.Trade.Id.PortfolioId,f.Trade.Id.TradeId,true,preview.EvidenceHash);
        var replay=await FixtureIsolation.RunAsync(fixture.ConnectionString,archive,f.Trade.Id.PortfolioId,f.Trade.Id.TradeId,true,preview.EvidenceHash);
        replay.OperationId.Should().Be(receipt.OperationId);replay.EvidenceHash.Should().Be(preview.EvidenceHash);
        (await fixture.TradeDb.GetEstablishedTradeAsync(f.Trade.Id)).Should().BeNull();
        (await fixture.TradeDb.GetStrategyPositionAsync(f.Position.Id)).Should().BeNull();
        (await fixture.TradeDb.GetTradeOrderAsync(f.Order.Id)).Should().BeNull();
        (await fixture.TradeDb.GetOrderExecutionAsync(f.Order.Id,f.Execution.ExecutionAttemptId)).Should().BeNull();
        (await fixture.TradeDb.GetOpenPositionRouteSnapshotAsync()).Should().NotContain(r=>r.Route.StrategyPositionId==f.Position.Id.PositionId);

        await using var db=new NpgsqlConnection(archive);await db.OpenAsync();
        await using var command=new NpgsqlCommand("SELECT payload FROM trade.established_trade",db);
        var correctedTrade=MessagePackBinarySerializer.Shared.Deserialize<EstablishedTradeDefinition>((byte[])(await command.ExecuteScalarAsync())!);
        correctedTrade.Legs.Single().CashMultiplier.Should().Be(50);correctedTrade.OpeningValue.Should().Be(250000);
        correctedTrade.OriginalFills.Should().BeEquivalentTo(f.Trade.OriginalFills);correctedTrade.EvidenceRevision.Should().Be(2);
        command.CommandText="SELECT payload FROM trade.strategy_position_current";
        var correctedPosition=MessagePackBinarySerializer.Shared.Deserialize<StrategyPositionSnapshot>((byte[])(await command.ExecuteScalarAsync())!);
        correctedPosition.Legs.Single().ContractId.Should().Be(correctedTrade.Legs.Single().ContractId);
        correctedPosition.Legs.Single().TradeLegId.Should().Be(correctedTrade.Legs.Single().TradeLegId);
        correctedPosition.ContractCashMultiplier.Should().Be(50);correctedPosition.MarketValue.Should().Be(250000);
        correctedPosition.PositionSequence.Should().Be(4);correctedPosition.IsOpen.Should().BeTrue();correctedPosition.DailyPnl.Should().Be(-1.25m);
        correctedPosition.Legs[0].LastPriceAtUtc.Should().Be(f.Trade.OriginalFills[0].FilledAtUtc);
        command.CommandText="SELECT count(*) FROM trade.strategy_position_history";(await command.ExecuteScalarAsync()).Should().Be(4L);
        command.CommandText="SELECT count(*) FROM trade.established_trade_history";(await command.ExecuteScalarAsync()).Should().Be(2L);
        command.CommandText="SELECT count(*) FROM trade.order_execution_fill";(await command.ExecuteScalarAsync()).Should().Be(1L);
    }

    async Task<string> ArchiveConnection()
    {
        var connection=new NpgsqlConnectionStringBuilder(fixture.ConnectionString);
        var database="ifm_fixture_archive_"+Guid.NewGuid().ToString("N");connection.Database="postgres";
        await using var admin=new NpgsqlConnection(connection.ConnectionString);await admin.OpenAsync();
        await using var create=new NpgsqlCommand("CREATE DATABASE "+database,admin);await create.ExecuteNonQueryAsync();
        connection.Database=database;return connection.ConnectionString;
    }
    async Task Seed(CorrectedFixture f)
    {
        await fixture.TradeDb.UpsertTradeOrderAsync(f.Order,f.Position.AsOfUtc);
        await fixture.TradeDb.UpsertOrderExecutionAsync(f.Execution);
        await fixture.TradeDb.UpsertEstablishedTradeAsync(f.Trade);
        for(var n=1;n<=3;n++)await fixture.TradeDb.UpsertStrategyPositionAsync(f.Position with{PositionSequence=n,RouteGeneration=n,
            IsOpen=n<3,Phase=n<3?StrategyPositionPhase.Open:StrategyPositionPhase.Close,AsOfUtc=f.Position.AsOfUtc.AddSeconds(n-3)});
    }
    static CorrectedFixture Inputs(int portfolio)
    {
        var id=new TradeEntityId(portfolio,portfolio+1,portfolio+2,portfolio+3);var at=DateTime.UtcNow.AddDays(-2);
        var leg=new TradeLegDefinition{TradeLegId=Guid.NewGuid(),ContractId=$"ES-{portfolio}",ContractKey=$"ES-{portfolio}",SignedQuantity=1,AssetFamily=TradeAssetFamily.Futures,CashMultiplier=0};
        var component=new TradeOrderComponentDefinition{ComponentId=Guid.NewGuid(),ReservedTradeId=id.TradeId,StrategyKind=TradeStrategyKind.FuturesOutright,Legs=[leg]};
        var fill=new ExecutionFillEvidence{ExecutionFillId=Guid.NewGuid(),ExecutionAttemptId=Guid.NewGuid(),ComponentId=component.ComponentId,
            TradeLegId=leg.TradeLegId,ContractId=leg.ContractId,SignedQuantity=1,Price=5000,Commission=1.25m,FilledAtUtc=at,ExternalExecutionId=$"manual-{portfolio}"};
        var order=new TradeOrderDefinition{Id=new(portfolio,id.FundId,id.OrderId),Origin="TradeFlowStorageTests",Revision=1,Components=[component],ValueDate=DateOnly.FromDateTime(at)};
        var execution=new OrderExecutionDefinition{TradeOrderId=order.Id,Channel=ExecutionChannel.Manual,Status=OrderExecutionStatus.Filled,
            ExecutionAttemptId=fill.ExecutionAttemptId,Components=[component],Fills=[fill],StartedAtUtc=at,CompletedAtUtc=at};
        var trade=new EstablishedTradeDefinition{Id=id,AssetFamily=TradeAssetFamily.Futures,StrategyKind=TradeStrategyKind.FuturesOutright,Status=EstablishedTradeStatus.Open,
            Legs=[leg],OriginalFills=[fill],ExecutionAttemptId=fill.ExecutionAttemptId,SourceComponentId=component.ComponentId,EstablishedAtUtc=at,EvidenceRevision=1,OpeningValue=5000,OpeningCommission=1.25m};
        var position=new StrategyPositionSnapshot{Id=new(id,Guid.NewGuid()),StrategyKind=trade.StrategyKind,Phase=StrategyPositionPhase.Close,PositionSequence=3,RouteGeneration=3,
            Legs=[new(){TradeLegId=Guid.NewGuid(),ContractId=$"NQ-{portfolio}",SignedQuantity=1,OpeningPrice=5000,CurrentPrice=5000,LastPriceAtUtc=at}],AsOfUtc=at.AddSeconds(1),IsOpen=false};
        return new(order,execution,trade,position);
    }
}
