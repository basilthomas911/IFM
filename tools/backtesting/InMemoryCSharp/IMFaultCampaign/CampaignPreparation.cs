using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.InMemoryCSharp;
public static class CampaignPreparation
{
 public static readonly EsDailyCanonicalLimits Limits=new(128,1024*1024,100000);
 public static byte[] Read(InputPin pin){using var stream=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(stream.Length is<1 or>8388608||stream.Length>pin.MaximumBytes)throw new InvalidDataException("IM.CAMPAIGN.INPUT_BOUND");var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);if(stream.ReadByte()!=-1||Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new InvalidDataException("IM.CAMPAIGN.INPUT_PIN");return bytes;}
 public static PreparedContext<EsDailyStrategySnapshot> Context(CampaignInputManifest m,InputPin? casePin=null)=>PreparedContextLoader.Load(casePin??m.Case,m.FutureTape,new Dictionary<string,InputPin>{{"Raw.DBN",m.Raw},{"calibration.json",m.Calibration}},e=>e.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!);
 public static async Task<PreparedWave> PrepareAsync(CampaignInputManifest m,CancellationToken token)
 {
  var context=Context(m);var publications=PreparedPublicationDataset.Load(m.Publications,context);
  var recipe=JsonSerializer.Deserialize<ResearchPreparationRecipe>(Read(m.PreparationRecipe),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("IM.CAMPAIGN.RECIPE");
  var captured=EsDailyCapturedRiskAuthorityCodec.Read(context.OpeningSnapshots[0].Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
  recipe=recipe with{AccountAlias=captured.AccountAlias}; // Explicit synthetic model account selection; no actual financial authority.
  var bytes=Read(m.FundingRecipe);using var doc=JsonDocument.Parse(bytes);var funding=EsDailyFundingRecipeContract.Bind(bytes,m.FundingRecipe.Sha256,doc.RootElement.GetProperty("publicationReference").GetString()!,Limits);
  var at=DateTime.UnixEpoch.AddTicks(PreparedWave.Integer(context.OpeningSnapshots[0].ObservationCut.Value!.ExchangeEventNs)/100);
  var policy=await PreparedPolicyProjection.CreateFromRecipeAsync(context.OpeningSnapshots,recipe,funding,at.AddSeconds(-1),at.AddMinutes(10),Guid.NewGuid(),Limits,token);
  return new(context,publications,policy.Bindings);
 }
}
