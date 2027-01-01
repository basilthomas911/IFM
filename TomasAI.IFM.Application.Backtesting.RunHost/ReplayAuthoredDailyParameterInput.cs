using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Explicit source-only draft chain to a pinned original final profile. Intermediate drafts are authored inputs,
/// not claimed historical versions. The final ordinary typed payload retains the original identity/version/values.</summary>
public static class ReplayAuthoredDailyParameterInput
{
    public static ReplayParameterImportPlan Create(ReplayRegimeProfileInput original,DateTimeOffset startupCut)
    {
        if(original.Parameters.TargetHorizon!=TimeFrameType.Daily||original.Parameters.Version is <1 or >32
            ||startupCut.Offset!=TimeSpan.Zero||original.EffectiveFromUtc>startupCut.UtcDateTime
            ||RegimeDiscoveryParameterPayload.ComputeSha256(original.Parameters)!=original.PayloadSha256)
            throw new InvalidDataException("HARNESS.DAILY_PARAMETERS.ORIGINAL_OR_CUT_INVALID");
        var scope=WorkflowParameterScopeModel.Create(IntrinsicTimeStrategyWorkflowDefinition.Id,TimeFrameType.Daily);
        ParameterSetVersion Version(int number)
        {
            var values=ParameterSetValue.From(original.Parameters).WithIdentity(original.Parameters.ParameterSetId,number);
            return new(new(values.SetId,number,values.ComponentCode,ParameterValueCodec.Hash(values)),"Authored Daily workflow profile",
                number==original.Parameters.Version?"Original final profile; values and identity retained":"Explicit harness-authored intermediate draft; not a recovered historical version",
                values.SchemaVersion,ParameterVersionStatus.Published,"",startupCut.UtcDateTime,"Harness.CaseAuthor"){Parameters=values};
        }
        var steps=new List<ReplayParameterImportStep>();
        for(var version=1;version<=original.Parameters.Version;version++)steps.Add(new("draft-v"+version,
            version==1?ReplayParameterImportOperation.CreateDraft:ReplayParameterImportOperation.SaveDraft,version-1,Version(version),startupCut));
        var final=Version(original.Parameters.Version);steps.Add(new("publish-original-final",ReplayParameterImportOperation.Publish,original.Parameters.Version,final,startupCut));
        steps.Add(new("assign-daily-final",ReplayParameterImportOperation.Assign,0,final,startupCut,scope));
        return new(1,steps.ToArray());
    }
    public static HarnessPublication Publication(ReplayParameterImportPlan plan,DateTimeOffset startupCut)
    {
        var final=plan.Steps.Single(step=>step.Operation==ReplayParameterImportOperation.Assign);
        return new(final.Version.Reference.ComponentCode,final.Version.Reference.SetId,final.Version.Reference.Version,
            final.Version.Reference.PayloadSha256,startupCut,startupCut,final.Scope!.ScopeSha256,1);
    }
}
