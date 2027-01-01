using TomasAI.IFM.Application.Backtesting.Control;

public sealed class BacktestingResidentStateRootTests
{
    [Theory]
    [InlineData(@"E:\IFM\Backtesting")]
    [InlineData(@"E:\IFM\Backtesting\isolated-proof\state")]
    [InlineData(@"e:\ifm\backtesting\isolated-proof")]
    public void Resident_accepts_owned_descendants_of_approved_tree(string path)
        => BacktestingHostProfile.RequireResidentStateRoot(path);

    [Theory]
    [InlineData(@"D:\IFM\Backtesting\proof")]
    [InlineData(@"E:\IFM\Backtesting-other\proof")]
    [InlineData(@"E:\IFM\Backtesting\proof\..\other")]
    [InlineData(@"E:\IFM\Backtesting\proof\.\other")]
    [InlineData(@"E:\IFM\Backtesting\..\outside")]
    public void Resident_rejects_outside_or_traversal_paths(string path)
        => Assert.Throws<InvalidDataException>(() => BacktestingHostProfile.RequireResidentStateRoot(path));
}
