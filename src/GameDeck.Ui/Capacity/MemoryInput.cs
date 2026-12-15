using GameDeck.Core;

namespace GameDeck.Ui.Capacity;

/// <summary>Fields for amounts of memory, entered in GiB in steps of half a GiB.</summary>
public static class MemoryInput
{
    public const decimal Step = 0.5m;

    public const decimal MostGibibytes = 1024m;

    public static decimal? ToField(MemorySize? memory) => memory?.Gibibytes;

    public static MemorySize? FromField(decimal? gibibytes) =>
        gibibytes is { } value ? MemorySize.FromGibibytes(value) : null;

    /// <summary>Why the amount entered cannot be saved; null if it can.</summary>
    public static string? Problem(decimal? gibibytes) =>
        gibibytes % Step == 0 || gibibytes is null ? null : "Use steps of half a GiB, such as 3.5.";
}
