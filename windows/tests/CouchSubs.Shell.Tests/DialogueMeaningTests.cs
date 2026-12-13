// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core;
namespace CouchSubs.Shell.Tests;

public class DialogueMeaningTests
{
    private static readonly TranslationMemoryScope Game = new("Example", "en", "tr");

    [Theory]
    [InlineData("Mira: Don’t move!", "Mira: Kıpırdama!")]
    [InlineData("No, sir.", "Hayır, efendim.")]
    [InlineData("I owe you one.", "Sana bir iyilik borçluyum.")]
    [InlineData("I don't think I owe you one.", null)]
    [InlineData("Yes, sir?", null)]
    [InlineData("Don't move!\nNo, sir.", null)]
    public void ExactUtterancesOnly(string text, string? expected)
    {
        Assert.Equal(expected, DialogueMeaning.Local(Game, text));
        Assert.Null(DialogueMeaning.Local(Game with { TargetLanguage = "es" }, text));
    }

    [Fact]
    public void RepeatedOcrKeepsTheSameContext()
    {
        var context = new DialogueContext();
        context.Observe("Where is the insulin?", 0);
        Assert.Equal("I need an injection.", context.Observe("I need a shot.", 100));
        Assert.Equal(context.Observe("I need a shot.", 100), context.Observe("I need a shot.", 200));
    }

    [Fact]
    public void QuantitiesCanMoveButMustNotDisappear()
    {
        Assert.False(DialogueMeaning.PreservesNumbers("Pay 150 in 2 days", "2 günde 15 öde"));
        Assert.True(DialogueMeaning.PreservesNumbers("Pay 150 in 2 days", "2 günde 150 öde"));
    }
}
