using System.Collections;
using System.Runtime.CompilerServices;

namespace Nodetool.SDK.Utilities.Execution;

/// <summary>
/// Low-allocation, process-local hashing for host input change detection.
/// </summary>
internal static class InputValueHasher
{
    internal const ulong InitialHash = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;
    private static readonly ConditionalWeakTable<object, ReferenceIdentity>
        ReferenceIdentities = new();
    private static long _nextReferenceIdentity;

    internal static ulong AddString(ulong hash, string value)
    {
        hash = AddByte(hash, 1);
        foreach (var character in value)
        {
            hash = AddByte(hash, (byte)character);
            hash = AddByte(hash, (byte)(character >> 8));
        }
        return AddByte(hash, 0);
    }

    internal static ulong AddValue(ulong hash, object? value)
    {
        if (value is null)
            return AddByte(hash, 0);

        switch (value)
        {
            case string text:
                return AddString(AddByte(hash, 2), text);
            case bool boolean:
                return AddByte(AddByte(hash, 3), boolean ? (byte)1 : (byte)0);
            case byte number:
                return AddByte(AddByte(hash, 4), number);
            case sbyte number:
                return AddInt64(AddByte(hash, 5), number);
            case short number:
                return AddInt64(AddByte(hash, 6), number);
            case ushort number:
                return AddUInt64(AddByte(hash, 7), number);
            case int number:
                return AddInt64(AddByte(hash, 8), number);
            case uint number:
                return AddUInt64(AddByte(hash, 9), number);
            case long number:
                return AddInt64(AddByte(hash, 10), number);
            case ulong number:
                return AddUInt64(AddByte(hash, 11), number);
            case float number:
                return AddUInt64(
                    AddByte(hash, 12),
                    BitConverter.SingleToUInt32Bits(number));
            case double number:
                return AddUInt64(
                    AddByte(hash, 13),
                    BitConverter.DoubleToUInt64Bits(number));
            case decimal number:
                Span<int> bits = stackalloc int[4];
                decimal.GetBits(number, bits);
                hash = AddByte(hash, 14);
                foreach (var bit in bits)
                    hash = AddInt64(hash, bit);
                return hash;
            case char character:
                return AddUInt64(AddByte(hash, 15), character);
            case DateTime dateTime:
                return AddInt64(AddByte(hash, 16), dateTime.ToBinary());
            case DateTimeOffset dateTimeOffset:
                hash = AddInt64(AddByte(hash, 17), dateTimeOffset.Ticks);
                return AddInt64(hash, dateTimeOffset.Offset.Ticks);
            case TimeSpan duration:
                return AddInt64(AddByte(hash, 18), duration.Ticks);
            case Guid guid:
                Span<byte> guidBytes = stackalloc byte[16];
                guid.TryWriteBytes(guidBytes);
                return AddBytes(AddByte(hash, 19), guidBytes);
            case byte[] bytes:
                hash = AddByte(hash, 20);
                hash = AddUInt64(hash, (ulong)bytes.Length);
                return AddBytes(hash, bytes);
            case Enum enumValue:
                hash = AddString(AddByte(hash, 21), enumValue.GetType().FullName ?? "enum");
                return AddInt64(hash, enumValue.GetHashCode());
            case IEnumerable sequence:
                hash = AddString(AddByte(hash, 22), value.GetType().FullName ?? "sequence");
                var count = 0UL;
                foreach (var item in sequence)
                {
                    hash = AddValue(hash, item);
                    count++;
                }
                return AddUInt64(AddByte(hash, 23), count);
        }

        hash = AddString(
            AddByte(hash, value.GetType().IsValueType ? (byte)24 : (byte)25),
            value.GetType().FullName ?? value.GetType().Name);
        return value.GetType().IsValueType
            ? AddInt64(hash, value.GetHashCode())
            : AddInt64(
                hash,
                ReferenceIdentities.GetValue(
                    value,
                    static _ => new ReferenceIdentity(
                        Interlocked.Increment(ref _nextReferenceIdentity))).Id);
    }

    private static ulong AddBytes(ulong hash, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
            hash = AddByte(hash, value);
        return hash;
    }

    private static ulong AddInt64(ulong hash, long value)
        => AddUInt64(hash, unchecked((ulong)value));

    private static ulong AddUInt64(ulong hash, ulong value)
    {
        for (var shift = 0; shift < 64; shift += 8)
            hash = AddByte(hash, (byte)(value >> shift));
        return hash;
    }

    private static ulong AddByte(ulong hash, byte value)
        => unchecked((hash ^ value) * Prime);

    private sealed record ReferenceIdentity(long Id);
}
