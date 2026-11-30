using Xunit.Abstractions;

namespace TomasAI.IFM.Research.FuturesItiHmm.Tests;

public sealed class SyntheticFixtureTests(ITestOutputHelper output)
{
    [Fact]
    public void Documented_synthetic_inputs_match_hashes_frozen_before_trainer_implementation()
    {
        var training = SyntheticLearningFixture.Generate(73013, 40);
        var heldOut = SyntheticLearningFixture.Generate(91009, 20);
        Assert.Equal(4000, training.Sum(s => s.Count));
        Assert.Equal(2000, heldOut.Sum(s => s.Count));
        Assert.Equal("e162ac0982d850dfe7a55c58d74508a94d5edda4c9b7c2c5d5760a430e5a6634", SyntheticLearningFixture.Hash(training));
        Assert.Equal("049b1e7f55509feda9342beba626cea353f237c28a41dcc7b7b0383b5272d844", SyntheticLearningFixture.Hash(heldOut));
        Assert.Equal(SyntheticLearningFixture.Hash(training), SyntheticLearningFixture.Hash(SyntheticLearningFixture.Generate(73013, 40)));
        Assert.NotEqual(SyntheticLearningFixture.Hash(training), SyntheticLearningFixture.Hash(heldOut));
        output.WriteLine("TRAINING_SHA256=" + SyntheticLearningFixture.Hash(training));
        output.WriteLine("HELDOUT_SHA256=" + SyntheticLearningFixture.Hash(heldOut));
    }
}
