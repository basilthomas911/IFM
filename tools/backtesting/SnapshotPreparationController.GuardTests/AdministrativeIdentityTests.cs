using Ifm.SnapshotPreparationController;

public sealed class AdministrativeIdentityTests
{
 static PreparationDatabaseIdentity Valid()=>new("owned-db","owned-admin","12345",true,true,false,"marker","runtime","marker",4,false,false,false,false,123);
 static void Require(PreparationDatabaseIdentity value)=>PreparationAdministrativeObserver.RequireIdentity(value,"owned-db","owned-admin","12345","marker","runtime");
 [Fact]public void Original_preparation_limit64_is_verified_against_declared_profile(){var actual=Valid() with{RuntimeLimit=64};PreparationAdministrativeObserver.RequireIdentity(actual,"owned-db","owned-admin","12345","marker","runtime",64);Assert.Throws<InvalidDataException>(()=>Require(actual));}
 [Theory][InlineData(0)][InlineData(65)]public void Undeclared_or_unbounded_limits_remain_rejected(int limit)=>Assert.Throws<InvalidDataException>(()=>PreparationAdministrativeObserver.RequireIdentity(Valid() with{RuntimeLimit=limit},"owned-db","owned-admin","12345","marker","runtime",limit));
 [Fact]public void Exact_readonly_owned_identity_is_accepted()=>Require(Valid());
 [Theory][InlineData("database")][InlineData("principal")][InlineData("system")][InlineData("readonly")][InlineData("administrator")][InlineData("recovery")][InlineData("dbmarker")][InlineData("dbowner")][InlineData("rolemarker")][InlineData("rolelimit")][InlineData("superuser")][InlineData("createdb")][InlineData("createrole")][InlineData("replication")][InlineData("backendpid")]
 public void Any_foreign_mutable_privileged_or_unbounded_identity_is_rejected(string field)
 {
  var x=Valid();x=field switch{
   "database"=>x with{Database="foreign"},"principal"=>x with{Principal="runtime"},"system"=>x with{SystemIdentifier="foreign"},
   "readonly"=>x with{ReadOnly=false},"administrator"=>x with{Administrator=false},"recovery"=>x with{Recovery=true},
   "dbmarker"=>x with{DatabaseMarker="foreign"},"dbowner"=>x with{DatabaseOwner="foreign"},"rolemarker"=>x with{RuntimeMarker="foreign"},
   "rolelimit"=>x with{RuntimeLimit=5},"superuser"=>x with{RuntimeSuperuser=true},"createdb"=>x with{RuntimeCreateDatabase=true},
   "createrole"=>x with{RuntimeCreateRole=true},"replication"=>x with{RuntimeReplication=true},_=>x with{BackendPid=0}};
  Assert.Throws<InvalidDataException>(()=>Require(x));
 }
}
