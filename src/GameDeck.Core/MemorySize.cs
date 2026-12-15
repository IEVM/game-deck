using System.Globalization;

namespace GameDeck.Core;

/// <summary>
/// An amount of memory, such as the host's RAM or what a server is planned to use. Kept in
/// bytes, as Docker reports it, so amounts in different units never get mixed up.
/// </summary>
public readonly record struct MemorySize(long Bytes) : IComparable<MemorySize>
{
    private const long BytesPerMebibyte = 1024 * 1024;
    private const long BytesPerGibibyte = 1024 * BytesPerMebibyte;

    public static MemorySize Zero => default;

    public static MemorySize FromMebibytes(long mebibytes) => new(checked(mebibytes * BytesPerMebibyte));

    public static MemorySize FromGibibytes(long gibibytes) => new(checked(gibibytes * BytesPerGibibyte));

    public static MemorySize operator +(MemorySize left, MemorySize right) => new(checked(left.Bytes + right.Bytes));

    public static MemorySize operator -(MemorySize left, MemorySize right) => new(checked(left.Bytes - right.Bytes));

    public static bool operator <(MemorySize left, MemorySize right) => left.Bytes < right.Bytes;

    public static bool operator >(MemorySize left, MemorySize right) => left.Bytes > right.Bytes;

    public static bool operator <=(MemorySize left, MemorySize right) => left.Bytes <= right.Bytes;

    public static bool operator >=(MemorySize left, MemorySize right) => left.Bytes >= right.Bytes;

    public int CompareTo(MemorySize other) => Bytes.CompareTo(other.Bytes);

    /// <summary>The amount as people read it: "4 GiB", "3.5 GiB" or "512 MiB".</summary>
    public override string ToString() =>
        Math.Abs(Bytes) >= BytesPerGibibyte
            ? string.Create(CultureInfo.InvariantCulture, $"{Bytes / (double)BytesPerGibibyte:0.#} GiB")
            : string.Create(CultureInfo.InvariantCulture, $"{Bytes / (double)BytesPerMebibyte:0} MiB");
}
