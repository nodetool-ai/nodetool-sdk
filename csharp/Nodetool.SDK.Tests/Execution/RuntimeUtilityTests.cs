using Nodetool.SDK.Utilities.Execution;

namespace Nodetool.SDK.Tests.Execution;

public sealed class RuntimeUtilityTests
{
    [Fact]
    public void InputSignature_DetectsChangesPastFormerCollectionSample()
    {
        var first = new Dictionary<string, object?>
        {
            ["value"] = new int[11]
        };
        var second = new Dictionary<string, object?>
        {
            ["value"] = Enumerable.Range(0, 11).ToArray()
        };

        Assert.NotEqual(InputSignature.Compute(first), InputSignature.Compute(second));
    }

    [Fact]
    public void InputSignature_DetectsChangesPastFormerByteSample()
    {
        var first = new byte[65];
        var second = new byte[65];
        second[64] = 1;

        Assert.NotEqual(
            InputSignature.ValueFragment(first),
            InputSignature.ValueFragment(second));
    }

    [Fact]
    public void InputSignature_IsIndependentOfDictionaryOrderAndHonorsExclusions()
    {
        var first = new Dictionary<string, object?>
        {
            ["b"] = 2,
            ["ignored"] = "first",
            ["a"] = 1
        };
        var second = new Dictionary<string, object?>
        {
            ["a"] = 1,
            ["ignored"] = "second",
            ["b"] = 2
        };

        Assert.Equal(
            InputSignature.Compute(first, ["ignored"]),
            InputSignature.Compute(second, ["ignored"]));
    }

    [Fact]
    public void MediaRetryGate_BacksOffAndAllowsChangedValueImmediately()
    {
        var gate = new MediaOutputRetryGate();
        var now = DateTimeOffset.UtcNow;
        var delay = gate.RecordFailure("video", "first", now);

        Assert.Equal(TimeSpan.FromSeconds(1), delay);
        Assert.False(gate.CanAttempt("video", "first", now));
        Assert.True(gate.CanAttempt("video", "first", now + delay));
        Assert.True(gate.CanAttempt("video", "second", now));
    }

    [Fact]
    public void MediaRetryGate_CapsBackoff()
    {
        Assert.Equal(
            TimeSpan.FromSeconds(32),
            MediaOutputRetryGate.RetryDelay(100));
    }

    [Fact]
    public void DirtyFlag_ConsumesOneUpdatePerChangeBurst()
    {
        var flag = new DirtyFlag();

        Assert.True(flag.TryConsume());
        Assert.False(flag.TryConsume());
        flag.Mark();
        flag.Mark();
        Assert.True(flag.TryConsume());
        Assert.False(flag.TryConsume());
    }

    [Fact]
    public async Task WorkflowDescriptionLifetime_NotifiesOnlyAfterLastLease()
    {
        var inactive = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var lifetime = new WorkflowDescriptionLifetime(
            () => inactive.TrySetResult(),
            TimeSpan.Zero);
        var first = lifetime.Acquire();
        var second = lifetime.Acquire();

        first.Dispose();
        Assert.False(inactive.Task.IsCompleted);
        second.Dispose();
        second.Dispose();

        await inactive.Task.WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(0, lifetime.ActiveInstances);
    }

    [Fact]
    public async Task WorkflowDescriptionLifetime_CancelsRetirementWhenReacquired()
    {
        var notifications = 0;
        var lifetime = new WorkflowDescriptionLifetime(
            () => notifications++,
            TimeSpan.FromMilliseconds(20));
        var first = lifetime.Acquire();
        first.Dispose();
        using var replacement = lifetime.Acquire();

        await Task.Delay(50);

        Assert.Equal(0, notifications);
        Assert.Equal(1, lifetime.ActiveInstances);
    }
}
