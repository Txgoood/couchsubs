// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
namespace CouchSubs.Core.Tests;

public class ScopedEmotionTests
{
    [Fact]
    public void KnownNonCatalogCharacterNeedsIndependentOcrConfirmation()
    {
        var cues = new SpeakerCueContinuity();
        const string caption = "Elyndra: Get away from me!";
        static bool Known(string name) => name == "Elyndra";
        Assert.Null(cues.Observe(caption, 100, Known).Name);
        var (name, turn) = cues.Observe(caption, 250, Known);
        Assert.Equal("ELYNDRA", name);
        var result = OriginalEmotionPolicy.Select(name!, turn, 2, ["angry","sad","fear","happy","neutral"], [9,0,0,0,0], 500);
        Assert.NotNull(result);
        var line = new SpokenLine("Go!", "Git!", "Elyndra") { OriginalTurn = turn };
        Assert.NotNull(OriginalEmotionDelivery.Resolve(line, result, 700));
        Assert.Null(OriginalEmotionDelivery.Resolve(line with { OriginalTurn = turn + 1 }, result, 700));
        Assert.Null(OriginalEmotionDelivery.Resolve(line with { IdentifiedByAudio = true }, result, 700));
        Assert.Null(OriginalEmotionDelivery.Resolve(line, result, 2001));
    }

    [Theory]
    [InlineData("English: Hello")]
    [InlineData("Elyndra: Hello\nMira: Hi")]
    [InlineData("Mira: Hi")]
    public void AmbiguousOrUnregisteredCuesStayUnassigned(string text) =>
        Assert.Null(SubtitleDialogue.SingleCatalogSpeaker(text, name => name is "English" or "Elyndra"));
}
