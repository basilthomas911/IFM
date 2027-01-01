using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Cold execution-profile publication from an exact clean prepared deployment.
/// This does not authorize creating, advancing or replacing the original deployment.</summary>
public interface IEsDailyPreparedExecutionPublicationScope
{
 void RequireExecutionPublication(EsDailyDeploymentDefinition deployment,EsDailyPortfolioParameterSet profile);
}
