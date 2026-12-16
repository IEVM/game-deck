namespace GameDeck.Persistence.Updates;

/// <summary>The one row that holds the owner's update schedule.</summary>
internal sealed class StoredUpdateSchedule(bool checks, bool installs, int installHour)
{
    public const int OnlyId = 1;

    public int Id { get; private set; } = OnlyId;

    public bool Checks { get; set; } = checks;

    public bool Installs { get; set; } = installs;

    public int InstallHour { get; set; } = installHour;
}
