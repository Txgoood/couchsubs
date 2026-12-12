using Xunit;
namespace CouchSubs.Core.Tests;
public sealed class DialogueContextTests
{
    [Fact]
    public void MedicalContextResolvesNextTurn()
    {
        var context = new DialogueContext();
        context.Observe("Doctor: Where is your insulin?", 100);
        Assert.Equal("Jason: I need another injection.", context.Observe("Jason: I need another shot.", 200));
    }
    [Fact]
    public void ConflictingContextDoesNotRewrite()
    {
        var context = new DialogueContext();
        context.Observe("Where is the insulin?", 100);
        context.Observe("Take the camera.", 200);
        Assert.Equal("I need another shot.", context.Observe("I need another shot.", 300));
    }
    [Fact]
    public void ExpiredAndResetContextDoNotLeak()
    {
        var context = new DialogueContext();
        context.Observe("Where is the insulin?", 100);
        Assert.Equal("I need another shot.", context.Observe("I need another shot.", 13000));
        context.Observe("Where is the insulin?", 13100);
        context.Reset();
        Assert.Equal("I need another shot.", context.Observe("I need another shot.", 13200));
    }
    [Fact]
    public void NoContextLeavesSourceUnchanged()
    {
        Assert.Equal("I need another shot.", new DialogueContext().Observe("I need another shot.", 100));
    }
}
