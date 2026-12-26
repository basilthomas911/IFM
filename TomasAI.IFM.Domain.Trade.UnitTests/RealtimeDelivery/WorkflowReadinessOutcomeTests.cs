using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.Trade.UnitTests.RealtimeDelivery;

public sealed class WorkflowReadinessOutcomeTests
{
    [Theory]
    [InlineData("ConfigurationUnavailable","RD.INIT.PARAMETER_CACHE_NOT_READY",true)]
    [InlineData("RegimeDiscoveryCalculation","RD.CALC.FAILED",false)]
    public async Task Only_explicit_configuration_readiness_ends_as_explained_no_trade(string type,string code,bool noTrade)
    {
        var source=WorkflowDispatchDeliveryFixture.RegimeFunctionInput(representative:true);
        var view=source.State;
        await using var fixture=new WorkflowDispatchDeliveryFixture();fixture.Time.At=view.UpdatedAtUtc;
        var context=Substitute.For<IIntrinsicTimeStrategyWorkflowCommandContext>();
        context.TimeProvider.Returns(fixture.Time);context.Logger.Returns(NullLogger<IntrinsicTimeStrategyWorkflowCommandActor>.Instance);
        var state=new IntrinsicTimeStrategyWorkflowCommandState();Assert.True(state.Apply(source,addEvent:false));
        var command=new FailRegimeDiscoveryCommand { CommandId=Guid.NewGuid(),EntityId=view.EntityId,WorkflowId=view.WorkflowId,
            InputWorkflowRevision=view.WorkflowRevision,SourceEventId=Guid.NewGuid(),
            Failure=new() { ErrorCode=23102,ErrorType=type,ErrorData=code,ErrorMessage="The published parameter generation is not ready." } };
        Assert.True(command.Execute(context,state).Success);
        var result=state.CurrentView!;
        Assert.Equal(noTrade ? StrategyWorkflowOutcome.NoTrade : StrategyWorkflowOutcome.PipelineFailed,result.Outcome);
        Assert.Equal(noTrade ? WorkflowStrategyMachineStatus.Completed : WorkflowStrategyMachineStatus.Failed,result.Status);
        if(noTrade) {
            Assert.Equal(StrategyActorProcessingStatus.Completed,result.RegimeDiscovery.ProcessingStatus);
            Assert.Equal(StrategyWorkflowContinuationDecision.Stop,result.RegimeDiscovery.ContinuationDecision);
            Assert.Equal("Regime Discovery: The published parameter generation is not ready.",result.RegimeDiscovery.ReasonSentence);
            Assert.Equal(code,result.StopReasonCode);
        }
    }
}
