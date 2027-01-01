using System.Text.Json.Nodes;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Shared.MarketData.Definitions;
namespace TomasAI.IFM.Application.Backtesting.CaseCoverage.UnitTests;
public sealed class NormalDefinitionSelectionTests
{
    static readonly DateTimeOffset Cut=DateTimeOffset.Parse("2026-11-04T14:25:00.100Z");
    static JsonArray OriginalRows()
    {
        var directory=new DirectoryInfo(AppContext.BaseDirectory);
        while(directory is not null&&!Directory.Exists(Path.Combine(directory.FullName,".artifacts","w02-contracts")))directory=directory.Parent;
        var receipt=JsonNode.Parse(File.ReadAllBytes(Path.Combine(directory!.FullName,".artifacts","w02-contracts","qualified-morning-bull-profit-v3","coverage-receipt.json")))!;
        return (JsonArray)receipt["sources"]!.AsArray().Single(row=>row!["sourceId"]?.GetValue<string>()=="es-definitions")["definitions"]!.DeepClone();
    }
    static JsonObject Select(JsonArray rows)=>PortableSourceCoverageQualifier.SelectDefinitionAt(rows,"GLBX.MDP3",10252,1,"ESZ6",Cut);
    [Fact]
    public void Actual_53_historical_ES_snapshots_select_normal_causal_definition_and_fifty_dollar_economics()
    {
        var rows=OriginalRows();Assert.Equal(53,rows.Count(row=>row!["instrument"]!.GetValue<uint>()==10252&&row["publisher"]!.GetValue<ushort>()==1));
        var selected=Select(rows);var exact=ExactInstrumentDefinition.Parse("GLBX.MDP3",selected["sourceJson"]!.GetValue<string>());
        Assert.True(exact.EventNanoseconds<=1793802300100000000UL&&exact.ReceivedNanoseconds<=1793802300100000000UL);
        Assert.Equal(50m,InstrumentDefinitionSelectionMapper.PricePointMultiplier(exact));Assert.Equal(250000000,exact.Summary.MinimumPriceIncrement);
    }
    [Fact]
    public void Future_snapshot_cannot_replace_causal_economics()
    {
        var rows=OriginalRows();var expected=Select(rows);var future=(JsonObject)expected.DeepClone();var json=JsonNode.Parse(future["sourceJson"]!.GetValue<string>())!;
        json["ts_recv"]="1793802300100000001";json["min_price_increment_amount"]="125000001";future["sourceJson"]=json.ToJsonString();rows.Add(future);
        Assert.True(JsonNode.DeepEquals(expected,Select(rows)));
    }
    [Fact]
    public void Same_causal_identity_with_conflicting_definition_is_rejected()
    {
        var rows=OriginalRows();var first=(JsonObject)rows[0]!.DeepClone();var json=JsonNode.Parse(first["sourceJson"]!.GetValue<string>())!;json["min_price_increment_amount"]="125000001";first["sourceJson"]=json.ToJsonString();rows.Insert(1,first);
        Assert.Throws<InvalidDataException>(()=>Select(rows));
    }
    [Fact]
    public void Causal_deletion_does_not_resurrect_an_earlier_definition()
    {
        var rows=OriginalRows();var last=Select(rows);var json=JsonNode.Parse(last["sourceJson"]!.GetValue<string>())!;json["security_update_action"]="D";json["ts_recv"]="1793802300099999999";json["hd"]!["ts_event"]="1793802300099999999";last["sourceJson"]=json.ToJsonString();
        var causal=new JsonArray(rows.Where(row=>Math.Max(row!["eventNs"]!.GetValue<long>(),row["receiveNs"]!.GetValue<long>())<=1793802300100000000).Select(row=>row!.DeepClone()).ToArray());causal.Add(last);
        Assert.Throws<InvalidDataException>(()=>Select(causal));
    }
}
