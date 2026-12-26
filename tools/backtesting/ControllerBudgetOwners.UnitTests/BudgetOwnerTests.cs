using System.Text.Json.Nodes;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotBudgetOwnership.UnitTests;
public sealed class BudgetOwnerTests
{
 sealed class Fixture:IDisposable
 {
  public readonly SnapshotControlSupervision Budgets;public readonly ControlBudget Original;public readonly ControlAttemptAddress Address;public readonly string Root;
  public Fixture(){Root=Path.Combine(Path.GetTempPath(),"ifm-controller-budget-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Root);var path=Path.Combine(AppContext.BaseDirectory,"resources.json");var bytes=File.ReadAllBytes(path);var resource=new WorkerPinnedFile(path,bytes.Length,WorkerV2Files.Hash(bytes));Budgets=new(Root,[new(new string('a',64),resource)],resource,()=>{});var request=new string('b',64);Original=Budgets.BeginValidation(Guid.NewGuid(),request,new JsonObject{{"schemaVersion",2},{"caseSha256",new string('a',64)}},DateTimeOffset.UtcNow);var run=Guid.NewGuid();Budgets.BindRun(Original,run,1);Address=new(run,1,request,new string('c',64),1);}
  public void Dispose()=>Budgets.Dispose();
 }
 [Fact] public void OrdinaryPrepareOrCloseEffectGuidUsesExactOriginalRunOwner(){using var f=new Fixture();foreach(var id in new[]{Guid.NewGuid(),Guid.NewGuid()})Assert.Same(f.Original.Owner,ControllerBudgetOwners.Resolve(f.Budgets,f.Address with{EffectOperationId=id}));Assert.Single(f.Budgets.SnapshotBudgets());}
 [Fact] public void NoEffectGuidUsesExactOriginalRunOwner(){using var f=new Fixture();Assert.Same(f.Original.Owner,ControllerBudgetOwners.Resolve(f.Budgets,f.Address));}
 [Fact] public void ExactRegisteredAdministrativeResetUsesItsExistingOwner(){using var f=new Fixture();var op=Guid.NewGuid();var reset=f.Budgets.BeginAdministrativeReset(op,new string('d',64),f.Address.RunId,1);Assert.Same(reset.Owner,ControllerBudgetOwners.Resolve(f.Budgets,f.Address with{EffectOperationId=op}));Assert.NotSame(f.Original.Owner,reset.Owner);Assert.Equal(2,f.Budgets.SnapshotBudgets().Count);}
 [Theory][InlineData("foreignRun")][InlineData("foreignGeneration")]
 public void KnownAdministrativeOperationCannotSelectForeignScope(string fault){using var f=new Fixture();var op=Guid.NewGuid();f.Budgets.BeginAdministrativeReset(op,new string('d',64),f.Address.RunId,1);var address=f.Address with{EffectOperationId=op};address=fault=="foreignRun"?address with{RunId=Guid.NewGuid()}:address with{Generation=2};Assert.Throws<InvalidDataException>(()=>ControllerBudgetOwners.Resolve(f.Budgets,address));}
 [Theory][InlineData("run")][InlineData("generation")][InlineData("request")]
 public void UnknownOrConflictingOriginalIdentityCannotCreateOrBorrowBudget(string fault){using var f=new Fixture();var address=fault switch{"run"=>f.Address with{RunId=Guid.NewGuid()},"generation"=>f.Address with{Generation=2},_=>f.Address with{SubmittedRequestSha256=new string('e',64)}};Assert.Throws<InvalidDataException>(()=>ControllerBudgetOwners.Resolve(f.Budgets,address with{EffectOperationId=Guid.NewGuid()}));Assert.Single(f.Budgets.SnapshotBudgets());}
 [Fact] public void RepeatedOrdinaryEffectsNeverRenewOriginalPhysicalDeadline(){using var f=new Fixture();var identity=f.Original.Identity;for(var i=0;i<10;i++){var owner=ControllerBudgetOwners.Resolve(f.Budgets,f.Address with{EffectOperationId=Guid.NewGuid()});Assert.Same(f.Original.Owner,owner);Assert.Equal(identity.HardDeadlineUtc,owner.Identity.HardDeadlineUtc);Assert.Equal(identity.ValidationEnteredAtUtc,owner.Identity.ValidationEnteredAtUtc);Assert.Equal(identity.MonotonicOrigin,owner.Identity.MonotonicOrigin);Assert.Equal(identity.StartOperationId,owner.Identity.StartOperationId);}Assert.Single(f.Budgets.SnapshotBudgets());}
}
