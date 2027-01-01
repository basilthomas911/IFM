using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingResidentFinancialSourceSelectionTests
{
 sealed class Source(EsDailyRamSource? ram):IBacktestingResidentFinancialSourceOwner
 {
  public Guid RunId=>ram?.Identity.RunId??Guid.NewGuid();public Guid SourceEpoch=>ram?.Identity.SourceEpoch??Guid.NewGuid();
  public EsDailyRamSource? RamSource=>ram;public EsDailyTypedRamOrigin? CurrentRamOrigin=>null;
  public string SnapshotNamespace=>"test";public string EvaluationScope=>"test";public long KnowledgeCutNs=>0;
  public EsDailyTypedNativeOrigin? CurrentOrigin=>null;public EsDailyFactOnlyNativePublication? CurrentNativePublication=>null;
  public string PhysicalClockDomain=>"PhysicalUtc";public long PhysicalNowNs()=>0;public CancellationToken MaterialLifetime=>default;
  public bool RequiresSourceContinuation=>false;public bool ObservedDrained=>false;public string? EvidencePath=>null;
  public IDisposable EnterCurrentFrame()=>throw new NotSupportedException();
  public ValueTask BeforeSourceAsync(BacktestingPreparedReplayRecord row,CancellationToken token)=>throw new NotSupportedException();
  public ValueTask CommitSourceAsync(HistoricalNativeSourceUpdate update,CancellationToken token)=>throw new NotSupportedException();
  public ValueTask AfterSourceAsync(BacktestingPreparedReplayRecord row,CancellationToken token)=>throw new NotSupportedException();
  public ValueTask PrepareCompletionAsync(CancellationToken token)=>throw new NotSupportedException();
  public Task JoinAsync(CancellationToken token)=>throw new NotSupportedException();
 }
 static Source Prepared(EsDailyRamSourceKind kind)
 {
  var run=Guid.NewGuid();return new(new(new(kind,run,Guid.NewGuid(),new(run,new(2026,11,4),"ES20261218","PreparedHistorical.v1")),8));
 }
 [Fact]public void DefaultProfileIsPreparedRamAndDoesNotPermitLegacyFallback()
 {
  Assert.Equal(BacktestingResidentFinancialSourceProfile.PreparedHistoricalRam,new BacktestingResidentFinancialSetup().SourceProfile);
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentFinancialSourceSelection.Require(BacktestingResidentFinancialSourceProfile.PreparedHistoricalRam,new Source(null)));
 }
 [Fact]public void PreparedProfileAcceptsOnlyTheActualPreparedSourceKind()
 {
  BacktestingResidentFinancialSourceSelection.Require(BacktestingResidentFinancialSourceProfile.PreparedHistoricalRam,Prepared(EsDailyRamSourceKind.PreparedHistorical));
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentFinancialSourceSelection.Require(BacktestingResidentFinancialSourceProfile.PreparedHistoricalRam,Prepared(EsDailyRamSourceKind.LiveNative)));
 }
 [Fact]public void LegacyCompatibilityRequiresItsExplicitProfileAndCannotClaimRam()
 {
  BacktestingResidentFinancialSourceSelection.Require(BacktestingResidentFinancialSourceProfile.LegacyNativeJournal,new Source(null));
  Assert.Throws<InvalidDataException>(()=>BacktestingResidentFinancialSourceSelection.Require(BacktestingResidentFinancialSourceProfile.LegacyNativeJournal,Prepared(EsDailyRamSourceKind.PreparedHistorical)));
 }
}
