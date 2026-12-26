using Ifm.ResearchNormalPreparation;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
namespace ResearchNormalPreparation.UnitTests;
public class RecipeTests
{
 static ResearchPreparationRecipe Recipe(bool application=false)
 {
  var date=new DateOnly(2026,11,application?4:3);var count=application?133:132;
  var pin=new PreparationFilePin(Path.GetFullPath("controlled-not-observed.json"),1,new('a',64));
  return new(1,application?ResearchPreparationInputs.Nov4Application:ResearchPreparationInputs.Nov3Research,date,"ES20261218",new('b',64),pin,pin,pin,pin,pin,Enumerable.Range(1,count).Select(i=>new PreparedHistorySetupRow(date.AddDays(-i),"ES20261218","controlled-key"+i)).ToArray(),"OwnedControlledMetadata",101,701,new(1,.05m,2,2),1793716199118519300,ResearchPreparationInputs.PriorSignalClock,application?"HeldOriginalNov4.RequiresNormalImport":"Absent.HistoricalNov3",application?pin:null,application?pin:null);
 }
 [Fact]public void ClockProjectionRetainsOriginalNsAndPreparesBeforeSignal()=>Assert.Equal(1793716199118519300,ResearchPreparationInputs.PreparationBeforeSignal(1793716200118519248));
 [Fact]public void DistinctScopesPreserveExplicitMetadataAbsence(){ResearchPreparationInputs.Validate(Recipe());ResearchPreparationInputs.Validate(Recipe(true));Assert.Null(Recipe().OriginalDefinition);}
 [Fact]public void CurrentDayCannotBecomeCompletedHistory(){var r=Recipe();r.Rows[0]=r.Rows[0] with{Date=r.ValueDate};Assert.Throws<InvalidDataException>(()=>ResearchPreparationInputs.Validate(r));}
 [Fact]public void CannotRelabelNov4HeldDefinitionsAsObservedNov3(){var r=Recipe(true) with{Scope=ResearchPreparationInputs.Nov3Research,ValueDate=new(2026,11,3)};Assert.Throws<InvalidDataException>(()=>ResearchPreparationInputs.Validate(r));}
 [Fact]public void ApplicationScopeRequiresRealDefinitionPins()=>Assert.Throws<InvalidDataException>(()=>ResearchPreparationInputs.Validate(Recipe(true) with{PreparedDefinition=null}));
 [Fact]public void MissingPolicyDoesNotReceiveNumericDefaults()=>Assert.Throws<ArgumentException>(()=>ResearchPreparationInputs.Validate(Recipe() with{StopRiskPolicy=new(1,0,2,2)}));
 [Fact]public void ActualNormalAuthorProducesAssignedOnlyRequestWithoutFinancialReadiness()
 {
  var r=Recipe();var s=new ResearchPreparationSubject(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid());
  var input=ResearchPreparationInputs.Author(r,s,new CmeFuturesMarketSessionCalendar());
  Assert.Equal(132,input.Rows.Length);Assert.Equal(s.RunId,input.DeploymentTemplate.Request.SessionId.ScopeId);
  Assert.Equal(s.DeclaredNativeEpoch,input.DeploymentTemplate.Request.Activation.SourceEpoch);
  Assert.True(input.DeploymentTemplate.Request.PublishExecutionCatalog);Assert.False(input.DeploymentTemplate.Request.Activation.CaptureOnly);
  Assert.Equal(4,input.DeploymentTemplate.Request.Strategies.Length);
 }
 [Fact]public void ExactAssignmentScopeIsProvidedToNormalResolver(){var c=ResearchPreparationInputs.Configuration(Recipe());Assert.Equal("101",c["AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId"]);Assert.Equal("701",c["AppSettings:IntrinsicTimeStrategyWorkflow:FundId"]);Assert.Equal("OwnedControlledMetadata",c["TradeBroker:Emulator:AccountAlias"]);}
 [Fact]public async Task WrongActualClockStopsBeforeNormalRootInvocation()=>await Assert.ThrowsAsync<InvalidDataException>(()=>ResearchPreparationInputs.RunAsync(null!,Recipe(),new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid()),new CmeFuturesMarketSessionCalendar(),TimeProvider.System,default));
 [Theory][InlineData("nov3-research-recipe.json",132)][InlineData("nov4-application-recipe.json",133)]
 public void ActualAuthoredDataUsesExactHeldPinsAndNormalCommandAuthor(string name,int count)
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(!Directory.Exists(Path.Combine(root.FullName,".artifacts","sp15","normal-preparation-inputs-v1")))root=root.Parent??throw new DirectoryNotFoundException("Owned authored recipe root required");
  var file=Path.Combine(root.FullName,".artifacts/sp15/normal-preparation-inputs-v1",name);
  var r=System.Text.Json.JsonSerializer.Deserialize<ResearchPreparationRecipe>(File.ReadAllBytes(file))!;
  ResearchPreparationInputs.Validate(r);Assert.Equal(count,r.Rows.Length);
  foreach(var p in new[]{r.OriginalManifest,r.Fixture,r.Binding,r.ReadonlySourceRecipe,r.PreparedRootQualification,r.OriginalDefinition,r.PreparedDefinition}.OfType<PreparationFilePin>())
  {
   using var f=new FileStream(p.Path,FileMode.Open,FileAccess.Read,FileShare.Read);Assert.Equal(p.Bytes,f.Length);
   Assert.Equal(p.Sha256,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(f)));
  }
  var s=new ResearchPreparationSubject(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid());
  var normal=ResearchPreparationInputs.Author(r,s,new CmeFuturesMarketSessionCalendar());
  Assert.Equal(count,normal.Rows.Length);Assert.Equal(r.ValueDate,normal.DeploymentTemplate.Request.SessionId.Date);
  Assert.All(normal.Rows,row=>Assert.True(row.Date<r.ValueDate));
  var month=new DateOnly(r.ValueDate.Year,r.ValueDate.Month,1);var start=month.AddMonths(-6);var calendar=new CmeFuturesMarketSessionCalendar();
  var expected=Enumerable.Range(0,r.ValueDate.DayNumber-start.DayNumber).Select(start.AddDays).Where(calendar.IsTradingDate).ToArray();
  Assert.Equal(expected,normal.Rows.Select(x=>x.Date).Order().ToArray());
  Assert.Equal(expected.Where(d=>d<month),normal.DeploymentTemplate.Request.GuardCalculation!.ExpectedSessions);
 }
}
