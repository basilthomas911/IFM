using Ifm.SnapshotPresentationOwner;
namespace SnapshotPresentationOwner.UnitTests;
public class ObservationRoleTests
{
 [Fact] public void ControllerObserverIsExplicitAdminReadonlyUnpooledAndRuntimeIsNotElevated(){var c=PresentationObservationCredentials.Create("ifm_backtest_owned","ifm_bt_rt_owned","owned_admin","secret",30);Assert.Equal("owned_admin",c.Username);Assert.Equal("-c default_transaction_read_only=on",c.Options);Assert.False(c.Pooling);Assert.Equal(15432,c.Port);Assert.Equal("127.0.0.1",c.Host);Assert.Equal("ifm_backtest_owned",c.Database);}
 [Fact] public void RuntimeCredentialsCannotStandInForObserver()=>Assert.Throws<InvalidDataException>(()=>PresentationObservationCredentials.Create("ifm_backtest_owned","runtime","runtime","secret",30));
 [Theory][InlineData("postgres")][InlineData("ifm_backtest_other;Database=postgres")][InlineData("ifm_backtest_../../live")]public void UnknownOrEscapingDatabaseFailsBeforeConnection(string db)=>Assert.Throws<InvalidDataException>(()=>PresentationObservationCredentials.Create(db,"runtime","owned_admin","secret",30));
}
