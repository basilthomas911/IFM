using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed class FinancialStartupAndSetupGuards
{
 [Fact]public void Closed_entries_before_InitialStart_do_not_impersonate_sealed_original_Startup(){var c=Substitute.For<IFinancialOwnedWorkerControl>();c.AdmissionClosed.Returns(true);c.BusinessAdmissionEstablished.Returns(false);c.StartupCancellation.Returns(CancellationToken.None);FinancialStartupFrameRules.RequireUnstartedOriginalStartup(c);}
 [Fact]public void Startup_frame_rejects_real_stop_or_already_running(){var c=Substitute.For<IFinancialOwnedWorkerControl>();c.BusinessAdmissionEstablished.Returns(true);Assert.Throws<InvalidOperationException>(()=>FinancialStartupFrameRules.RequireUnstartedOriginalStartup(c));c.BusinessAdmissionEstablished.Returns(false);c.StartupCancellation.Returns(new CancellationToken(true));Assert.Throws<InvalidOperationException>(()=>FinancialStartupFrameRules.RequireUnstartedOriginalStartup(c));}
 [Fact]public void Explicit_setup_pin_and_distinct_operation_identities_are_mandatory(){var p=new WorkerPinnedFile(Path.Combine(Path.GetTempPath(),"controlled-blueprint.json"),1,new('a',64));var a=Guid.NewGuid();var b=Guid.NewGuid();var c=Guid.NewGuid();var s=new FinancialCaseSetupInstallBinding(p,a,b,c);s.Validate();foreach(var bad in new[]{s with{OpeningOperationId=Guid.Empty},s with{OpeningSourceEventId=a},s with{Blueprint=p with{Path="relative.json"}},s with{Blueprint=p with{Bytes=1048577}}})Assert.Throws<InvalidDataException>(bad.Validate);}
 [Fact]public void Genuine_preparation_query_actor_is_in_the_closed_financial_metadata_family(){var r=new FinancialRootActorRegistry();Assert.Single(r.ImplementationTypes,t=>t.Name=="ParameterPreparationQueryActor");Assert.Single(r.ImplementationTypes,t=>t.Name=="EsDailyStrategyQueryActor");Assert.Single(r.ImplementationTypes,t=>t.Name=="StrategyCatalogCommandActor");Assert.Equal(31,r.ImplementationTypes.Length);}
}
