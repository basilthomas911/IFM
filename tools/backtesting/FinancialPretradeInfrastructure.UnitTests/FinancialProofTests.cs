using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.FinancialPretradeInfrastructure;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using System.Security.Cryptography;
public sealed class FinancialProofTests
{
 static readonly Guid Run=Guid.NewGuid(),Grant=Guid.NewGuid();static readonly string Hash=new('a',64);
 static ControlAttemptAddress At=>new(Run,1,Hash,Hash,1);
 static PretradeFinancialInspection Good(){
  var subject=new FinancialOwnedSubject(Run,1,Guid.NewGuid(),Guid.NewGuid(),"source","1","2","paper","ES20261218");var now=new DateTime(2026,11,4,14,32,59,DateTimeKind.Utc);
  var own=new BrokerSubmissionOwnership("paper",2,1,3,false,now);var account=new BrokerAccountSnapshot("paper","USD",100000m,100000m,true,true,1,now,[]){SourceSequence=3};
  var checkpoint=new EmulatorLedgerCheckpoint(100000m,2,1,[],[],[],[new(1,"SubmissionRecoveryFence","paper",Guid.NewGuid(),100000m,now),new(2,"SubmissionOwnershipReleased","paper",Guid.Empty,100000m,now)],[]){CommitRevision=3,AccountAlias="paper",IsolationScope="backtesting/"+Run.ToString("N")+"/1",SubmissionOwnerEpoch=2,ReleasedSubmissionEpoch=2};
  var released=new{Ownership=own,Account=account,Checkpoint=checkpoint,LedgerStatus=new EmulatorOwnerCheckpointStatus("paper",Path.Combine(Path.GetTempPath(),"controlled-pretrade","broker","emulator-ledger.json"),3,1,2,false,0),LedgerHash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(checkpoint)))};
  var body=JsonSerializer.SerializeToElement(new{ActualGrantRetired=true,BeforeFinancialRevision=8L,Ownership=own,ReleasedBroker=released,Callbacks=new{UnsettledOrders=0,UnsettledAccounts=0},Ledger=new{FinancialRevision=9L,Value=new{Balances=new{AvailableCash=100000m},Capacity=new{ReservedFundLossCapital=0m,Scopes=Array.Empty<object>()}}},TrialBalance=new{FinancialRevision=9L,Value=new{Balanced=true}},OriginalCommittedGrant=new{GrantId=Grant,AccountAlias="paper",PortfolioId=1,FundId=2,ExactContract="ES20261218"}});return new(subject,1,Grant,9,0,0,0,0,0,0,true,true,100000m,body);
 }
 static void Verify(PretradeFinancialInspection x)=>PretradeFinancialProof.Require(x,At,"paper",100000m);
 [Fact]public void Consistent_observed_baseline_is_accepted()=>Verify(Good());
 [Fact]public void Foreign_scope_cannot_retire_owned_resources(){var x=Good();Assert.Throws<InvalidDataException>(()=>Verify(x with{Subject=x.Subject with{RunId=Guid.NewGuid()}}));}
 [Theory][InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)]public void Actual_exposure_or_uncertainty_rejects(int kind){var x=Good();x=kind switch{0=>x with{Orders=1},1=>x with{OpenPositions=1},2=>x with{UnconfirmedWrites=1},_=>x with{UnsettledCallbacks=1}};Assert.Throws<InvalidDataException>(()=>Verify(x));}
 [Fact]public void Header_zero_cannot_hide_open_broker_position(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["ReleasedBroker"]!["Account"]!["Positions"]=new JsonArray(JsonSerializer.SerializeToNode(new{SignedQuantity=1}));Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Header_balanced_cannot_hide_unbalanced_actual_trial(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["TrialBalance"]!["Value"]!["Balanced"]=false;Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Changed_financial_revision_rejects(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["Ledger"]!["FinancialRevision"]=10;Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Foreign_grant_rejects(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["OriginalCommittedGrant"]!["AccountAlias"]="foreign";Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Before_retirement_revision_cannot_be_presented_as_final(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["BeforeFinancialRevision"]=x.FinancialRevision;Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Active_authority_cannot_retire_resources(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["Ownership"]!["ExclusiveOwnerActive"]=true;Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Residual_grant_capacity_cannot_be_hidden_by_flat_positions(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["Ledger"]!["Value"]!["Capacity"]!["Scopes"]=new JsonArray(JsonSerializer.SerializeToNode(new{Held=1m,Working=0m,Position=0m}));Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Theory][InlineData("CommitRevision",4)][InlineData("ReleasedSubmissionEpoch",1)][InlineData("SubmissionOwnerEpoch",3)][InlineData("Generation",2)]
 public void Released_checkpoint_requires_exact_original_owner_lineage(string field,long value){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["ReleasedBroker"]!["Checkpoint"]![field]=value;Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Uncommitted_or_tampered_checkpoint_is_rejected(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["ReleasedBroker"]!["LedgerHash"]=new string('a',64);Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));b=JsonNode.Parse(x.Evidence.GetRawText())!;b["ReleasedBroker"]!["LedgerStatus"]!["PendingCommit"]=true;Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
 [Fact]public void Flat_header_cannot_hide_checkpoint_position_or_foreign_scope(){var x=Good();var b=JsonNode.Parse(x.Evidence.GetRawText())!;b["ReleasedBroker"]!["Checkpoint"]!["Positions"]=new JsonArray(JsonSerializer.SerializeToNode(new{SignedQuantity=1}));Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));b=JsonNode.Parse(x.Evidence.GetRawText())!;b["ReleasedBroker"]!["Checkpoint"]!["IsolationScope"]="backtesting/foreign/1";Assert.Throws<InvalidDataException>(()=>Verify(x with{Evidence=JsonSerializer.SerializeToElement(b)}));}
}
