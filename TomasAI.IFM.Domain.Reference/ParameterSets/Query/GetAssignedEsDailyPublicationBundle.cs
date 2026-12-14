using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.Query;

/// <summary>Owns ES graph derivation and phase-specific rejection; storage hydrates only bounded exact data.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1031",Justification="Owning query maps data-read failures to the existing bounded phase-specific rejection protocol; cancellation always propagates.")]
public static class GetAssignedEsDailyPublicationBundle
{
    extension(GetAssignedEsDailyPublicationBundleQuery query)
    {
        public async ValueTask<AssignedEsDailyPublicationBundle> ExecuteAsync(IParameterSetQueryContext context,ILogger<ParameterSetQueryActor> logger,CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(query);ArgumentNullException.ThrowIfNull(context);ArgumentNullException.ThrowIfNull(logger);
            context.AccessPolicy.Demand(ParameterCapability.Read);token.ThrowIfCancellationRequested();
            var scope=query.Scope??throw new ArgumentException("PARAM.ES_DAILY.SCOPE_INVALID");
            var ownership=EsDailyParameterScopeModel.Validate(scope);
            AssignedParameterRootRead head;
            try{head=await context.ConfigurationDb.GetAssignedParameterRootAsync(new(EsDailyParameterScopeModel.AssignmentId(scope)),scope,token).ConfigureAwait(false);}
            catch(OperationCanceledException){throw;}
            catch(Exception){return new(null,null,[],AssignedEsDailyBundleFailure.AssignmentOwnerUnavailable);}
            var assignment=head.Assignment;
            if(assignment is not null&&(assignment.Scope!=scope||assignment.AssignmentId!=EsDailyParameterScopeModel.AssignmentId(scope)))
                return new(assignment,null,[],AssignedEsDailyBundleFailure.AssignedOwnershipMismatch);
            if(assignment is not{Enabled:true})return new(assignment,null,[]);
            if(head.RootUnavailable)return new(assignment,null,[],AssignedEsDailyBundleFailure.ParameterOwnerUnavailable);
            var root=head.Root;
            if(root is null||root.Reference!=assignment.Reference)return new(assignment,root,[],AssignedEsDailyBundleFailure.ExactPublicationMissing);
            if(root.Parameters is not EsDailyPortfolioParameterValue value||!value.Value.Enabled)return new(assignment,root,[]);
            var portfolio=value.Value;
            if(portfolio.AccountAlias!=ownership.AccountAlias||portfolio.FundId!=ownership.FundId||portfolio.PortfolioId!=ownership.PortfolioId)
                return new(assignment,root,[],AssignedEsDailyBundleFailure.AssignedOwnershipMismatch);
            var references=portfolio.Strategies.Concat([portfolio.Filter!,portfolio.Guard!]).ToArray();
            if(portfolio.Strategies.Length is not (3 or 4)||references.Length>6||references.Distinct().Count()!=references.Length||references.Any(reference=>reference is null||reference.SetId==Guid.Empty||reference.Version<=0))
                return new(assignment,root,[],AssignedEsDailyBundleFailure.ParameterOwnerUnavailable);
            ParameterSetVersion?[] children;
            try{children=await context.ConfigurationDb.GetExactParameterVersionsAsync(references,token).ConfigureAwait(false);}
            catch(OperationCanceledException){throw;}
            catch(Exception){return new(assignment,root,[],AssignedEsDailyBundleFailure.ParameterOwnerUnavailable);}
            if(children.Length!=references.Length||children.Where((child,index)=>child is null||child.Reference!=references[index]).Any())
                return new(assignment,root,[],AssignedEsDailyBundleFailure.ExactPublicationMissing);
            return new(assignment,root,children.Select(child=>child!).ToArray());
        }
    }
}
