using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Keeps startup provisioning consistent with an explicit new bundle, including when that bundle is disabled.</summary>
public sealed class EsDailyDevelopmentPermissions(IParameterSetsApi parameters, IConfiguration config, ITradeBroker broker)
    : IEsDailyDevelopmentPermissions
{
    public async Task<CatalogKey[]> GetAsync(int portfolioId, CancellationToken token)
    {
        if(broker.Environment!=BrokerEnvironment.Emulator)return [];
        var owner=config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId",0);
        var fund=config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:FundId",0);
        if(owner!=portfolioId||fund<=0)return [];
        var result=await parameters.AssignmentAsync(EsDailyParameterScopeModel.Create(broker.AccountAlias,fund,portfolioId),token).ConfigureAwait(false);
        if(!result.Success)throw new InvalidOperationException("ES_DAILY.DEVELOPMENT_PERMISSION_ASSIGNMENT_UNAVAILABLE");
        if(result.Value?.Assignment is not { } assignment)return [];
        var root=await parameters.StateAsync(assignment.Reference.SetId,token).ConfigureAwait(false);
        if(!root.Success||root.Value?.Versions.SingleOrDefault(v=>v.Reference==assignment.Reference)?.Parameters is not EsDailyPortfolioParameterValue value
            ||value.Value.AccountAlias!=broker.AccountAlias||value.Value.FundId!=fund||value.Value.PortfolioId!=portfolioId)
            throw new InvalidOperationException("ES_DAILY.DEVELOPMENT_PERMISSION_PUBLICATION_INVALID");
        var keys=new List<CatalogKey>();
        foreach(var reference in value.Value.Strategies)
        {
            var child=await parameters.StateAsync(reference.SetId,token).ConfigureAwait(false);
            if(!child.Success||child.Value?.Versions.SingleOrDefault(v=>v.Reference==reference)?.Parameters is not EsDailyStrategyParameterValue strategy
                ||strategy.Value.Workflow is not { } workflow)
                throw new InvalidOperationException("ES_DAILY.DEVELOPMENT_PERMISSION_DEPENDENCY_INVALID");
            keys.Add(workflow.Deployment);
        }
        if(keys.Distinct().Count()!=value.Value.Strategies.Length || keys.Count is not (3 or 4))throw new InvalidOperationException("ES_DAILY.THREE_EXECUTION_DEPLOYMENTS_REQUIRED");
        return keys.ToArray();
    }
}
