using Hitbench.Views.Shell;

namespace Hitbench.Test.Presentation;

public class OHsErrorToastStackTests
{
    [Test]
    public void ThirdArrivalRetiresOldestAndBurstWaitsForRoom()
    {
        var stack = new OHsErrorToastStack();
        foreach (var text in new[] { "A", "B", "C", "D" })
            stack.Enqueue(new(text), TimeSpan.Zero, true);

        Assert.That(Summaries(stack), Is.EqualTo(new[] { "A", "B", "C" }));
        var first = stack.Retiring!;
        Assert.That(first.Message.Summary, Is.EqualTo("A"));

        stack.CompleteRetirement(first, TimeSpan.FromMilliseconds(160), true);
        Assert.That(Summaries(stack), Is.EqualTo(new[] { "B", "C", "D" }));
        Assert.That(stack.Retiring!.Message.Summary, Is.EqualTo("B"));

        stack.CompleteRetirement(first, TimeSpan.FromMilliseconds(160), true);
        Assert.That(Summaries(stack), Has.Length.EqualTo(3));
        stack.CompleteRetirement(stack.Retiring!, TimeSpan.FromMilliseconds(320), true);
        Assert.That(Summaries(stack), Is.EqualTo(new[] { "C", "D" }));
    }

    [Test]
    public void ReadingPausesExpiryButThirdArrivalStillRetiresOldest()
    {
        var stack = new OHsErrorToastStack();
        stack.Enqueue(new("A"), TimeSpan.Zero, true);
        var first = stack.Entries.Single();
        stack.SetReading(first, true, TimeSpan.FromSeconds(3));
        var resume = TimeSpan.FromSeconds(10);
        stack.Expire(resume);
        Assert.That(stack.NextExpiry, Is.Null);

        stack.SetReading(first, false, resume);
        Assert.That(stack.NextExpiry, Is.EqualTo(resume + TimeSpan.FromSeconds(5)));
        stack.SetReading(first, true, resume);
        stack.Enqueue(new("B"), resume, true);
        stack.Enqueue(new("C"), resume, true);
        Assert.That(stack.Retiring, Is.SameAs(first));
    }

    [Test]
    public void ReducedMotionSettlesImmediatelyAndClearDropsPendingArrivals()
    {
        var stack = new OHsErrorToastStack();
        foreach (var text in new[] { "A", "B", "C" })
            stack.Enqueue(new(text), TimeSpan.Zero, false);
        Assert.That(Summaries(stack), Is.EqualTo(new[] { "B", "C" }));
        Assert.That(stack.Retiring, Is.Null);

        stack.Enqueue(new("D"), TimeSpan.Zero, true);
        var retiring = stack.Retiring!;
        stack.Enqueue(new("E"), TimeSpan.Zero, true);
        stack.Clear();
        stack.CompleteRetirement(retiring, TimeSpan.Zero, false);
        Assert.That(stack.Entries, Is.Empty);
        Assert.That(stack.NextExpiry, Is.Null);
    }

    [Test]
    public void QueuedEntryExpiresEightSecondsAfterItBecomesVisible()
    {
        var stack = new OHsErrorToastStack();
        foreach (var text in new[] { "A", "B", "C", "D" })
            stack.Enqueue(new(text), TimeSpan.Zero, true);
        stack.CompleteRetirement(stack.Retiring!, TimeSpan.FromSeconds(1), false);
        stack.Expire(TimeSpan.FromSeconds(8));
        Assert.That(Summaries(stack), Is.EqualTo(new[] { "D" }));
        stack.Expire(TimeSpan.FromSeconds(9));
        Assert.That(stack.Entries, Is.Empty);
    }

    private static string[] Summaries(OHsErrorToastStack stack) =>
        stack.Entries.Select(entry => entry.Message.Summary).ToArray();
}
