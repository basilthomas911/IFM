using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class InfrastructureCleanupScopeTests
{
    [Fact] public void Only_the_exact_supervised_service_receipt_is_permitted_after_exit()
    {
        var root=Path.Combine(Path.GetTempPath(),"ifm-owned-infrastructure");var file=Path.Combine(root,"console-join-42-123.json");
        Assert.True(InfrastructureCleanupScope.IsJoinReceipt(root,file,42,123));
        Assert.False(InfrastructureCleanupScope.IsJoinReceipt(root,Path.Combine(root,"console-join-99-123.json"),42,123));
        Assert.False(InfrastructureCleanupScope.IsJoinReceipt(root,Path.Combine(root,"child","console-join-42-123.json"),42,123));
        Assert.False(InfrastructureCleanupScope.IsJoinReceipt(root,Path.Combine(root,"console-join-42-999.json"),42,123));
        Assert.False(InfrastructureCleanupScope.IsJoinReceipt(root,"console-join-42-123.json",42,123));
    }
}
