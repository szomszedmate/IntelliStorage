using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;

namespace IntelliStorage.Core.Tests;

public class AiOpinionTests
{
    [Fact]
    public void WithoutAModel_ThereIsNothingToDisagreeAbout()
    {
        var opinion = new AiOpinion(null);

        Assert.False(opinion.HasScore);
        Assert.All(Enum.GetValues<RecommendationAction>(), action => Assert.False(opinion.DisagreesWith(action)));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.49)]
    public void BelowTheThreshold_TheNetworkWouldKeepTheFile(double score)
    {
        Assert.Equal(RecommendationAction.Keep, new AiOpinion(score).Action);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void AtOrAboveTheThreshold_TheNetworkWouldDeleteTheFile(double score)
    {
        Assert.Equal(RecommendationAction.Delete, new AiOpinion(score).Action);
    }

    [Theory]
    [InlineData(RecommendationAction.Delete)]
    public void AgreeingOnDeletion_IsNotADisagreement(RecommendationAction ruleAction)
    {
        Assert.False(new AiOpinion(0.9).DisagreesWith(ruleAction));
    }

    [Theory]
    [InlineData(RecommendationAction.Keep)]
    [InlineData(RecommendationAction.Archive)]
    [InlineData(RecommendationAction.Review)]
    public void AgreeingThatTheFileStays_IsNotADisagreement(RecommendationAction ruleAction)
    {
        Assert.False(new AiOpinion(0.1).DisagreesWith(ruleAction));
    }

    [Theory]
    [InlineData(RecommendationAction.Keep)]
    [InlineData(RecommendationAction.Archive)]
    [InlineData(RecommendationAction.Review)]
    public void TheNetworkWantingAFileGoneThatTheRulesWouldSpare_IsADisagreement(RecommendationAction ruleAction)
    {
        // Archive and Review included on purpose: "the rules want to keep this, the network does not".
        Assert.True(new AiOpinion(0.9).DisagreesWith(ruleAction));
    }

    [Fact]
    public void TheRulesWantingAFileGoneThatTheNetworkWouldSpare_IsADisagreement()
    {
        Assert.True(new AiOpinion(0.1).DisagreesWith(RecommendationAction.Delete));
    }
}
