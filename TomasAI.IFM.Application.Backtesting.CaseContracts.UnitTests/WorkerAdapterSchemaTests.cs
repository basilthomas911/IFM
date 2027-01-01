using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

public sealed class WorkerAdapterSchemaTests
{
    static JsonObject Read()=>JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","ReplayWorkerAdapter.v1.json")))!.AsObject();

    [Theory]
    [InlineData("unknown")][InlineData("payloadCodec")][InlineData("historyCodec")][InlineData("emptyArtifacts")]
    public void Worker_adapter_wrapper_rejects_wrong_role_or_unbounded_data(string fault)
    {
        var value=Read();
        switch(fault)
        {
            case "unknown":value["runPath"]="C:/old";break;
            case "payloadCodec":value["adapterPayload"]!["schemaId"]="Binary.Dll.v1";break;
            case "historyCodec":value["historyBindings"]!["schemaId"]="Json.W01IdentityInventory.v1";break;
            case "emptyArtifacts":value["artifacts"]=new JsonArray();break;
        }
        Assert.Throws<CaseContractException>(()=>CaseContractValidator.Validate(value,"ReplayWorkerAdapter.v1"));
    }
}
