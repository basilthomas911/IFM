using System;
using System.Collections.Generic;
using System.Linq;
using MessagePack;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.ConfigurationDb;

public sealed class TypedParameterMappingTests
{
    public static IEnumerable<object[]> Variants() => typeof(ParameterSetValue).GetCustomAttributes(typeof(UnionAttribute), false)
        .Cast<UnionAttribute>().Select(x=>new object[]{x.SubType});

    [Theory][MemberData(nameof(Variants))]
    public void Every_concrete_contract_round_trips_through_typed_relational_rows(Type variant)
    {
        var concrete=Activator.CreateInstance(variant.GetProperty("Value")!.PropertyType)!;
        var value=((ParameterSetValue)Activator.CreateInstance(variant,concrete)!).WithIdentity(Guid.NewGuid(),3);
        var rows=ParameterValueMapping.Write(value);
        var restored=ParameterValueMapping.Read(value.ComponentCode,rows);
        Assert.Equal(ParameterValueCodec.Encode(value),ParameterValueCodec.Encode(restored));
        Assert.All(rows.SelectMany(x=>x.Values),x=>Assert.False(x is byte[],"Relational values must not be encoded documents"));
    }

    [Fact]
    public void Ordered_children_and_exact_decimals_survive_relational_round_trip()
    {
        var value=ParameterSetValue.From(new IronCondorMarketSelectionParameterSet
        {
            ParameterSetId=Guid.NewGuid(),Version=5,Symbols=[
                new(){Symbol="ES",CallSpreadWidth=12345678901234567890.123456789m},
                new(){Symbol="MES",CallSpreadWidth=50.000000000000000000000000001m}]
        });
        var rows=ParameterValueMapping.Write(value);
        var restored=ParameterValueMapping.Read(value.ComponentCode,rows.Reverse().ToArray());
        Assert.Equal(ParameterValueCodec.Encode(value),ParameterValueCodec.Encode(restored));
        var symbols=rows.Where(x=>x.Table.Name.EndsWith("_symbols",StringComparison.Ordinal)).ToArray();
        var bad=rows.Where(x=>x!=symbols[0]).ToArray();
        Assert.Throws<InvalidOperationException>(()=>ParameterValueMapping.Read(value.ComponentCode,bad));
    }

    [Fact]
    public void Sql_identifiers_are_unique_and_within_postgres_limit()
    {
        var tables=ParameterValueMapping.Tables.ToArray();
        Assert.True(tables.Length>8);
        Assert.Equal(tables.Length,tables.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(tables,x=>
        {
            Assert.InRange(x.Name.Length,1,63);
            Assert.Equal(x.Columns.Count,x.Columns.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count());
            Assert.All(x.Columns,c=>Assert.DoesNotContain("json",ParameterValueMapping.SqlType(c.Type)));
        });
    }

    [Fact]
    public void Every_ES_Daily_typed_table_is_created_after_its_parent()
    {
        var definitions = TomasAI.IFM.Application.Storage.ConfigurationDb.Schema.ConfigurationSchemaDb.GetDefinitions(false);
        var names = definitions.Select(value => value.Name).ToList();
        var tables = ParameterValueMapping.Tables.Where(value => value.Name.StartsWith("parameter_es_daily_", StringComparison.Ordinal)).ToArray();
        Assert.True(tables.Length > 4);
        foreach (var table in tables)
        {
            var definition = Assert.Single(definitions, value => value.Name == table.Name);
            Assert.True(names.IndexOf("parameter_value_version") < names.IndexOf(table.Name));
            if (table.Parent is not null) Assert.True(names.IndexOf(table.Parent.Name) < names.IndexOf(table.Name));
            Assert.All(table.Columns, column => Assert.Contains($"{column.Name} {ParameterValueMapping.SqlType(column.Type)}", definition.CreateStatement));
        }
    }

    [Fact]
    public void Default_and_empty_immutable_collections_remain_distinct()
    {
        var empty = ParameterSetValue.From(new TomasAI.IFM.Domain.MarketData.Shared.OptionChainCache.StrategyOptionChainParameterSet
            {ParameterSetId=Guid.NewGuid(),Version=1,BiasRows=[]});
        var missing = ParameterSetValue.From(empty.Get<TomasAI.IFM.Domain.MarketData.Shared.OptionChainCache.StrategyOptionChainParameterSet>() with{BiasRows=default});
        Assert.NotEqual(ParameterValueCodec.Hash(empty),ParameterValueCodec.Hash(missing));
        foreach(var value in new[]{empty,missing})
            Assert.Equal(ParameterValueCodec.Encode(value),ParameterValueCodec.Encode(ParameterValueMapping.Read(value.ComponentCode,ParameterValueMapping.Write(value))));
    }
}
