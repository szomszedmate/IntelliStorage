using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Safety;

namespace IntelliStorage.Core.Tests;

public class CleanupPolicyTests
{
    [Fact]
    public void ZeroDeletesNothingWhateverTheScoreIs()
    {
        // An off switch that cannot be misread: at the bottom of the dial, a score of 1.0 is still not
        // permission to delete.
        var policy = new CleanupPolicy(0);

        Assert.True(policy.DeletesNothing);
        Assert.False(policy.ShouldDelete(1.0));
        Assert.False(policy.ShouldDelete(0.99));
        Assert.Contains("nothing", policy.Describe(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheTopOfTheDialIsTheNetworksOwnThresholdAndNoLooser()
    {
        // The most aggressive setting still means "the network leans towards deleting", not "delete
        // anything it has an opinion about".
        var policy = new CleanupPolicy(100);

        Assert.Equal(DeletionPredictor.Threshold, policy.MinimumConfidence, precision: 10);
        Assert.True(policy.ShouldDelete(0.5));
        Assert.False(policy.ShouldDelete(0.49));
    }

    [Fact]
    public void AnythingBelowTheTopAsksForMoreCertaintyThanTheNetworkItself()
    {
        Assert.True(new CleanupPolicy(50).MinimumConfidence > DeletionPredictor.Threshold);
        Assert.True(new CleanupPolicy(10).MinimumConfidence > new CleanupPolicy(90).MinimumConfidence);
    }

    [Fact]
    public void TheDefaultIsCautious()
    {
        Assert.True(CleanupPolicy.Default.MinimumConfidence >= 0.75);
    }

    [Fact]
    public void AFileWithNoScoreIsNeverDeleted()
    {
        // No opinion is not a quiet "keep" — it is a reason to leave the file alone.
        Assert.False(new CleanupPolicy(100).ShouldDelete(null));
    }

    [Theory]
    [InlineData(-50)]
    [InlineData(1000)]
    public void AnOutOfRangeDialIsClampedRatherThanTrusted(double aggressivity)
    {
        var confidence = new CleanupPolicy(aggressivity).MinimumConfidence;

        Assert.InRange(confidence, DeletionPredictor.Threshold, 1.0);
    }

    [Fact]
    public void TheDescriptionSaysWhatTheNumberMeans()
    {
        Assert.Contains("%", new CleanupPolicy(70).Describe());
    }
}
