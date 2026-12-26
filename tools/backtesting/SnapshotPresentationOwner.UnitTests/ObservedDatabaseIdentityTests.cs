using System.Text.Json;
using Ifm.SnapshotPresentationOwner;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace SnapshotPresentationOwner.UnitTests;
public class ObservedDatabaseIdentityTests
{
 static (PrivateSnapshotObservationResult Actual,CaseResourceClaim Claim) Original(){var r=new DirectoryInfo(AppContext.BaseDirectory);while(!Directory.Exists(Path.Combine(r.FullName,".artifacts/sp17")))r=r.Parent??throw new DirectoryNotFoundException();var root=Path.Combine(r.FullName,".artifacts/w04/private/components/sp17-presentation-f08f201a399c482bb6339f8a1b791006");var observed=Directory.GetFiles(Path.Combine(root,"runtime/runs"),"owned-initial-baseline.json",SearchOption.AllDirectories).Single();var receipt=Directory.GetFiles(Path.Combine(root,"claims/owned-backends"),"backend-prepared.receipt.json",SearchOption.AllDirectories).Single();return(WorkerV2Files.ReadJson<PrivateSnapshotObservationResult>(observed,33554432),WorkerV2Files.ReadJson<CaseResourceBackendReceipt>(receipt,1048576).Claim);}
 [Fact]public void ActualOriginalReadonlyObservationMatchesSameOwnedDatabaseAndMarker(){var x=Original();PresentationObservedDatabaseIdentity.Require(x.Actual,x.Claim);}
 [Theory][InlineData("marker")][InlineData("owner")][InlineData("database")][InlineData("readonly")][InlineData("isolation")]public void ForeignOrNonreadonlyObservedIdentityFails(string field){var x=Original();var changed=field switch{"marker"=>x.Actual with{OwnershipMarker="Other"},"owner"=>x.Actual with{DatabaseOwner="Other"},"database"=>x.Actual with{Database="Other"},"readonly"=>x.Actual with{ReadOnly=false},_=>x.Actual with{Isolation="ReadCommitted"}};Assert.Throws<InvalidDataException>(()=>PresentationObservedDatabaseIdentity.Require(changed,x.Claim));}
}
