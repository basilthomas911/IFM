using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

/// <summary>Reads the actual normal reconciliation/checkpoint; consistency is deliberately distinct from flatness.</summary>
internal sealed record WorkerFinancialCutFacts(bool Reconciled,bool UnexpectedExposure,int PendingOperations,string EvidenceSha256,string BrokerIdentity)
{
    public static WorkerFinancialCutFacts Read(byte[] bytes,WorkerV2Invocation invocation,WorkerV2Reply reply)
    {
        var root=JsonNode.Parse(bytes)!.AsObject();var financial=root["Financial"]?.AsObject();var checkpoint=root["Checkpoint"]?.AsObject();
        if(root["Version"]?.GetValue<int>()!=2||root["RunId"]?.GetValue<Guid>()!=invocation.RunId||root["Generation"]?.GetValue<long>()!=invocation.Generation
            ||root["SubmittedRequestSha256"]?.GetValue<string>()!=invocation.SubmittedRequestSha256||root["ResolvedCaseSha256"]?.GetValue<string>()!=invocation.ResolvedCaseSha256
            ||root["ReadOnlyReconciliation"]?.GetValue<bool>()!=true||financial is null||checkpoint is null)WorkerBridgeFiles.Fail("WORKER.BRIDGE.FINANCIAL_ORIGINAL_IDENTITY");
        var f=financial!;var c=checkpoint!;
        var reportedCut=root["Cut"]?.Deserialize<WorkerV2FinalCut>(WorkerBridgeFiles.Json);
        if(System.Text.Json.JsonSerializer.Serialize(reportedCut,WorkerBridgeFiles.Json)!=System.Text.Json.JsonSerializer.Serialize(reply.FinalCut,WorkerBridgeFiles.Json))WorkerBridgeFiles.Fail("WORKER.BRIDGE.FINANCIAL_ORIGINAL_CUT");
        int Count(string key){var value=f[key]?.GetValue<int>()??throw new InvalidDataException("WORKER.BRIDGE.FINANCIAL_COUNT_MISSING");if(value<0)WorkerBridgeFiles.Fail("WORKER.BRIDGE.FINANCIAL_COUNT_INVALID");return value;}
        var exposure=Count("OpenPositions")>0|Count("HeldCapacityRows")>0|Count("WorkingCapacityRows")>0|Count("PositionCapacityRows")>0;
        foreach(var name in new[]{"CashFundingReservedUsd","FinancialMarginReservedUsd","MarginHeldUsd"})
            if(f[name] is{} value&&value.GetValue<decimal>()!=0)exposure=true;
        var differences=f["Differences"] as JsonArray;
        if(f["FinancialRevision"]?.GetValue<long>() is not >=0||f["Reconciled"] is null||differences is null)WorkerBridgeFiles.Fail("WORKER.BRIDGE.FINANCIAL_REVISION_OR_DIFFERENCES");
        var positions=c["Positions"] as JsonArray??throw new InvalidDataException("WORKER.BRIDGE.CHECKPOINT_POSITIONS_MISSING");
        var orders=c["Orders"] as JsonArray??throw new InvalidDataException("WORKER.BRIDGE.CHECKPOINT_ORDERS_MISSING");
        if(positions.Any(row=>row?["SignedQuantity"]?.GetValue<int>() is not 0))exposure=true;
        if(orders.Any(row=>row?["Filled"]?.GetValue<bool>()!=true&&row?["Cancelled"]?.GetValue<bool>()!=true))exposure=true;
        var pending=(root["PendingReplayOperations"] as JsonArray)?.Count??0;
        pending=Math.Max(pending,(c["PendingReplayOperations"] as JsonArray)?.Count??0);
        if(root["PendingReplayOperationCount"]?.GetValue<int>()!=pending)WorkerBridgeFiles.Fail("WORKER.BRIDGE.FINANCIAL_PENDING_COUNT_CHANGED");
        exposure|=root["UnexpectedExposure"]?.GetValue<bool>()??throw new InvalidDataException("WORKER.BRIDGE.FINANCIAL_EXPOSURE_MISSING");
        var reconciled=f["Reconciled"]!.GetValue<bool>()&&differences!.Count==0&&reply.FinancialReconciled
            &&root["FinancialReconciled"]?.GetValue<bool>()==true&&root["SubscriptionsQualified"]?.GetValue<bool>()==true
            &&root["RequiredProjectionsQualified"]?.GetValue<bool>()==true&&root["OriginalsPreserved"]?.GetValue<bool>()==true;
        return new(reconciled,exposure,pending,WorkerBridgeFiles.Hash(bytes),c["AccountAlias"]?.GetValue<string>()??"Emulator/UnknownAccount");
    }
}
