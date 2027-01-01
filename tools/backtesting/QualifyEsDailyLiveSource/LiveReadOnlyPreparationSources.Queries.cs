using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.MarketData.DownloadLog.Query;
using TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.Queries;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventSourcing;
namespace IFM.Qualification.EsDailyLiveSource;
public static partial class LiveReadOnlyPreparationSources
{
 public static IMarketDataQueryApi MarketDataQueries(IDbContextFactory factory)=>LiveReadOnlyQueryProxy.Create<IMarketDataQueryApi>((method,args)=>method.Name switch{
  nameof(IMarketDataQueryApi.GetOnTheRunFuturesContractAsync)=>Current(factory,(string)args![0]!),
  nameof(IMarketDataQueryApi.GetFuturesContractAsync)=>Exact(factory,(string)args![0]!),
  _=>throw new NotSupportedException("IN04.LIVE.MARKET_QUERY_NOT_ADMITTED: "+method.Name)
  });
 // These local delegates invoke the unchanged normal query processors and normal ServiceResult reply shape.
 static async Task<ServiceResult<FuturesContractV3ReadModel>> Current(IDbContextFactory db,string symbol)=>new((await new GetOnTheRunFuturesContractQuery{Symbol=symbol}.ExecuteAsync(db).ConfigureAwait(false))!);
 static async Task<ServiceResult<FuturesContractV3ReadModel>> Exact(IDbContextFactory db,string contract)=>new((await new GetFuturesContractQuery{ContractId=contract}.ExecuteAsync(db).ConfigureAwait(false))!);
 public static IParameterSetsApi ParameterQueries(IConfigurationDbContext database)
 {
  var access=new ColdReadAccess();var context=LiveReadOnlyQueryProxy.Create<IParameterSetQueryContext>((method,args)=>method.Name switch{
   "get_AccessPolicy"=>access,"get_ConfigurationDb"=>database,
   _=>throw new NotSupportedException("IN04.LIVE.PARAMETER_CONTEXT_NOT_ADMITTED: "+method.Name)});
  return LiveReadOnlyQueryProxy.Create<IParameterSetsApi>((method,args)=>method.Name==nameof(IParameterSetsApi.AssignedEsDailyBundleAsync)
   ?ReadAssigned((ParameterAssignmentScope)args![0]!,args.Length>1&&args[1] is CancellationToken token?token:default)
   :throw new NotSupportedException("IN04.LIVE.PARAMETER_QUERY_NOT_ADMITTED: "+method.Name));
  async Task<ServiceResult<AssignedEsDailyPublicationBundle>> ReadAssigned(ParameterAssignmentScope scope,CancellationToken token)
   =>new(await new GetAssignedEsDailyPublicationBundleQuery{Scope=scope}.ExecuteAsync(context,NullLogger<ParameterSetQueryActor>.Instance,token).ConfigureAwait(false));
 }
 sealed class ColdReadAccess:IParameterAccessPolicy
 {public void Demand(ParameterCapability capability){if(capability!=ParameterCapability.Read)throw new UnauthorizedAccessException("IN04.LIVE.PARAMETER_MUTATION_FORBIDDEN");}}
 sealed class ReadOnlyDownloadQueries(IDbContextFactory db):IDownloadLogQueryApi
 {
  public async ValueTask<ServiceResult<MarketDataDownloadHistoryResult>> GetHistoryAsync(MarketDataDownloadPartition partition,int pageSize=100,MarketDataDownloadCursor? cursor=null,CancellationToken token=default)
   =>new(await new GetMarketDataDownloadHistoryQuery(partition){PageSize=pageSize,Cursor=cursor}.ExecuteAsync(db,token).ConfigureAwait(false));
  public ValueTask<ServiceResult<MarketDataDownloadLogResult>> GetAttemptAsync(MarketDataDownloadPartition partition,MarketDataDownloadCursor attempt,CancellationToken token=default)=>throw new NotSupportedException("IN04.LIVE.DOWNLOAD_QUERY_NOT_ADMITTED");
  public ValueTask<ServiceResult<MarketDataDownloadStatusResult>> GetStatusAsync(MarketDataDownloadPartition partition,Guid? command=null,MarketDataDownloadCursor? cursor=null,CancellationToken token=default)=>throw new NotSupportedException("IN04.LIVE.DOWNLOAD_QUERY_NOT_ADMITTED");
 }
}
