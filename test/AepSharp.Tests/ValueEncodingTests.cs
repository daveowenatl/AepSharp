using System.Buffers.Binary;

namespace AepSharp.Tests;

/// <summary>The value encoding every edit path shares: components stored as fractions of their scales.</summary>
public class ValueEncodingTests
{
    // Each component is divided by its own scale, one past the scales' end by 1, into consecutive doubles; a write
    // reports a change when any component's stored bits change, not only the last one's.
    [Fact]
    public void WriteAllScalesEachComponentAndReportsAnyChange()
    {
        var slots = new byte[24];
        double[] scales = [100, 4];

        Assert.True(ValueEncoding.WriteAll(slots, [50, 2, 3], scales));
        Assert.Equal([0.5, 0.5, 3], Enumerable.Range(0, 3).Select(i => BinaryPrimitives.ReadDoubleBigEndian(slots.AsSpan(i * 8))));

        Assert.True(ValueEncoding.WriteAll(slots, [60, 2, 3], scales));
        Assert.False(ValueEncoding.WriteAll(slots, [60, 2, 3], scales));
        Assert.True(ValueEncoding.WriteAll(slots, [60, 2, 3], null));
    }
}
