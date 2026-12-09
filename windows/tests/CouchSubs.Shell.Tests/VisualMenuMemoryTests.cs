// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core;
namespace CouchSubs.Shell.Tests;

public sealed class VisualMenuMemoryTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "menus.json");
    private static readonly TranslationMemoryScope Scope = new("Synthetic", "en", "tr");
    private static readonly CropRegion Exclude = new();
    private static Frame Menu()
    {
        var frame = Frame.Blank(80, 60);
        frame.Pixels[0] = 120;
        return frame;
    }
    private static ScreenTranslation.Item[] Items() =>
    [
        new("Map", "Harita", new TextBox(.1,.05,.2,.1), .05),
        new("Settings", "Ayarlar", new TextBox(.3,.05,.5,.1), .05),
        new("Help", "Yardım", new TextBox(.6,.05,.8,.1), .05)
    ];
    [Fact]
    public void ExactMenuNeedsTwoObservationsAndSurvivesRestart()
    {
        var memory = new VisualMenuMemory(path);
        var frame = Menu();
        memory.Observe(frame, Scope, "display", Exclude, Items());
        Assert.Null(memory.Recall(frame, Scope, "display", Exclude));
        memory.Observe(frame, Scope, "display", Exclude, Items());
        var reopened = new VisualMenuMemory(path);
        Assert.Equal(3, reopened.Recall(frame, Scope, "display", Exclude)!.Count);
        frame.Pixels[4] = 1;
        Assert.Null(reopened.Recall(frame, Scope, "display", Exclude));
        Assert.Null(reopened.Recall(Menu(), Scope with { Game = "Other" }, "display", Exclude));
        Assert.Null(reopened.Recall(Menu(), Scope, "different", Exclude));
        reopened.Invalidate();
        Assert.Null(new VisualMenuMemory(path).Recall(Menu(), Scope, "display", Exclude));
    }
    [Fact]
    public void DynamicAndDialogueItemsAreNotLearned()
    {
        var memory = new VisualMenuMemory(path);
        var frame = Menu();
        var items = Items();
        items[2] = items[2] with { Source = "Pay 100" };
        memory.Observe(frame, Scope, "display", Exclude, items);
        memory.Observe(frame, Scope, "display", Exclude, items);
        Assert.Null(memory.Recall(frame, Scope, "display", Exclude));
        items = Items();
        items[2] = items[2] with { Box = new TextBox(.3,.7,.5,.8) };
        memory.Observe(frame, Scope, "display", Exclude, items);
        memory.Observe(frame, Scope, "display", Exclude, items);
        Assert.Null(memory.Recall(frame, Scope, "display", Exclude));
    }
    [Fact]
    public void MapHeaderSurvivesMapMovementButNotChangedHeaderOrScope()
    {
        var memory = new VisualMenuMemory(path);
        var frame = Menu();
        frame.Pixels[0] = frame.Pixels[1] = frame.Pixels[2] = 240;
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, Items());
        Assert.Null(memory.RecallMapHeader(frame, Scope, "display", Exclude));
        frame.Pixels[40 * frame.Stride + 4] = 150;
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, Items());
        var reopened = new VisualMenuMemory(path);
        frame.Pixels[45 * frame.Stride + 4] = 200;
        Assert.Equal(3, reopened.RecallMapHeader(frame, Scope, "display", Exclude)!.Count);
        Assert.Null(reopened.RecallMapHeader(frame, Scope with { Game = "Other" }, "display", Exclude));
        Assert.Null(reopened.RecallMapHeader(frame, Scope, "display", new CropRegion(0,.3,0,1)));
        frame.Pixels[4] = 1;
        Assert.Null(reopened.RecallMapHeader(frame, Scope, "display", Exclude));
        reopened.Invalidate();
        Assert.Null(new VisualMenuMemory(path).RecallMapHeader(frame, Scope, "display", Exclude));
    }
    [Fact]
    public void UnrecognizedHeaderTextPreventsRegionalLearning()
    {
        var memory = new VisualMenuMemory(path);
        var frame = Menu();
        frame.Pixels[0] = frame.Pixels[1] = frame.Pixels[2] = 240;
        var items = Items();
        items[2] = items[2] with { Source = "Dynamic 100" };
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, items);
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, items);
        Assert.Null(memory.RecallMapHeader(frame, Scope, "display", Exclude));
    }
    [Fact]
    public void InvalidObservationBreaksFullMenuConfirmation()
    {
        var memory = new VisualMenuMemory(path);
        var frame = Menu();
        memory.Observe(frame, Scope, "display", Exclude, Items());
        memory.Observe(frame, Scope, "display", Exclude, []);
        memory.Observe(frame, Scope, "display", Exclude, Items());
        Assert.Null(memory.Recall(frame, Scope, "display", Exclude));
        memory.Observe(frame, Scope, "display", Exclude, Items());
        Assert.NotNull(memory.Recall(frame, Scope, "display", Exclude));
    }
    [Fact]
    public void InvalidObservationBreaksRegionalConfirmation()
    {
        var memory = new VisualMenuMemory(path);
        var frame = Menu();
        frame.Pixels[0] = frame.Pixels[1] = frame.Pixels[2] = 240;
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, Items());
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, []);
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, Items());
        Assert.Null(memory.RecallMapHeader(frame, Scope, "display", Exclude));
        memory.ObserveMapHeader(frame, Scope, "display", Exclude, Items());
        Assert.NotNull(memory.RecallMapHeader(frame, Scope, "display", Exclude));
    }
    public void Dispose()
    {
        var folder = Path.GetDirectoryName(path)!;
        if (Directory.Exists(folder)) Directory.Delete(folder,true);
    }
}
