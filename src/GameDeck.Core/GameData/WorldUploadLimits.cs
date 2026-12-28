namespace GameDeck.Core.GameData;

/// <summary>How large a world upload may be, packed and unpacked, and how many files and folders it may hold.</summary>
/// <param name="MostBytes">The most bytes the zip may hold.</param>
/// <param name="MostUnpackedBytes">The most bytes its files may hold once unpacked, counted as they are written.</param>
/// <param name="MostEntries">The most files and folders it may hold.</param>
public sealed record WorldUploadLimits(long MostBytes, long MostUnpackedBytes, int MostEntries)
{
    /// <summary>4 GiB packed, 16 GiB unpacked, and 100,000 files and folders.</summary>
    public static WorldUploadLimits Default { get; } = new(4L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, 100_000);
}
