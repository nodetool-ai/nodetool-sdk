using Nodetool.SDK.VL.Nodes;
using Nodetool.SDK.VL.Utilities;
using SkiaSharp;
using VL.Core;
using Xunit;

namespace Nodetool.SDK.VL.UnitTests;

public class VlRuntimeBehaviorTests
{
    [Fact]
    public void InputSignature_DetectsChangesPastFormerCollectionSample()
    {
        var pins = Pins(new int[11]);
        var before = VlInputSignature.Compute(pins);
        pins["value"].Value = Enumerable.Range(0, 11).ToArray();

        Assert.NotEqual(before, VlInputSignature.Compute(pins));
    }

    [Fact]
    public void InputSignature_DetectsChangesPastFormerByteSample()
    {
        var first = new byte[65];
        var second = new byte[65];
        second[64] = 1;
        var pins = Pins(first);

        var before = VlInputSignature.Compute(pins);
        pins["value"].Value = second;

        Assert.NotEqual(before, VlInputSignature.Compute(pins));
    }

    [Fact]
    public void InputSignature_DetectsSameSizeImageReplacement()
    {
        using var first = SKImage.FromBitmap(new SKBitmap(2, 2));
        using var second = SKImage.FromBitmap(new SKBitmap(2, 2));
        var pins = Pins(first);

        var before = VlInputSignature.Compute(pins);
        pins["value"].Value = second;

        Assert.NotEqual(before, VlInputSignature.Compute(pins));
    }

    [Fact]
    public void InputSignature_IgnoresExecutionControls()
    {
        var pins = Pins("hello");
        pins["Run"] = new TestPin("Run", false);
        var before = VlInputSignature.Compute(pins);
        pins["Run"].Value = true;

        Assert.Equal(before, VlInputSignature.Compute(pins));
    }

    private static Dictionary<string, IVLPin> Pins(object value)
        => new(StringComparer.Ordinal)
        {
            ["value"] = new TestPin("value", value)
        };

    private sealed class TestPin : IVLPin
    {
        internal TestPin(string name, object? value)
        {
            Name = name;
            Type = value?.GetType() ?? typeof(object);
            Value = value;
        }

        public string Name { get; }
        public Type Type { get; }
        public object? Value { get; set; }
    }
}
