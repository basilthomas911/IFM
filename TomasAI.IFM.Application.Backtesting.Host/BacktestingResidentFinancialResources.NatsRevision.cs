using System.Text.Json;

internal sealed partial class BacktestingResidentFinancialResources
{
    sealed record OwnedNatsRevision(string Contract,string HostMarker,string ContainerId,
        string ServerId,string ProfileHash,string CurrentHash);
    string NatsRevisionPath=>Path.Combine(profile.PrivateRoot,"owned-nats-revision.json");

    void LoadOwnedNatsRevision()
    {
        if(!File.Exists(NatsRevisionPath))return;
        var saved=Read<OwnedNatsRevision>(NatsRevisionPath);
        if(saved.Contract!="Backtesting.OwnedNatsRevision.v1"||saved.HostMarker!=HostMarker||
            saved.ContainerId!=profile.NatsContainerId||saved.ServerId!=profile.NatsServerId||
            saved.ProfileHash!=profile.NatsConfigurationSha256||saved.CurrentHash!=Hash(profile.NatsConfigurationPath))
            throw new InvalidDataException("BACKTEST.RESOURCES.OWNED_NATS_REVISION_RECOVERY_PENDING");
        expectedNatsHash=saved.CurrentHash;
    }

    void SaveOwnedNatsRevision()
    {
        var saved=new OwnedNatsRevision("Backtesting.OwnedNatsRevision.v1",HostMarker,
            profile.NatsContainerId,profile.NatsServerId,profile.NatsConfigurationSha256,expectedNatsHash);
        var pending=NatsRevisionPath+"."+Guid.NewGuid().ToString("N")+".pending";
        WriteImmutable(pending,saved);
        File.Move(pending,NatsRevisionPath,true);
    }
}
