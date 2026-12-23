namespace GameDeck.Core.Updates;

/// <summary>The expected refusals of updating the panel.</summary>
public static class UpdateErrors
{
    public static Error NoUpdater { get; } = new(
        "updates.no-updater",
        "This panel was installed without the updater, so it cannot update itself. Run the new release's install.sh on the host.");

    public static Error NotARelease { get; } = new(
        "updates.not-a-release",
        "That is not a release. Releases are numbered like 2026.12.16.1.");

    public static Error Busy { get; } = new(
        "updates.busy",
        "An update is asked for or running. Wait until it has finished.");

    public static Error ServersBusy { get; } = new(
        "updates.servers-busy",
        "A server is still starting, stopping or restarting, which an update would cut off. Try again once it has finished.");

    public static Error InvalidSchedule { get; } = new(
        "updates.invalid-schedule",
        "Installing on schedule needs checking on schedule, at an hour from 0 to 23.");

    public static Error FeedUnreachable { get; } = new(
        "updates.feed-unreachable",
        "The panel could not ask GitHub for the newest release. Try again in a moment.");

    public static Error MayNotAsk { get; } = new(
        "updates.may-not-ask",
        "The panel may not leave its request in the updater's folder, so nothing was asked for. On the host, run docker compose restart updater in GameDeck's folder, which gives the folder to the panel again, then try again.");

    public static Error CannotAsk(string reason) => new(
        "updates.cannot-ask",
        $"The panel could not leave its request in the updater's folder, so nothing was asked for: {reason}");

    public static Error NotNewer(ReleaseVersion requested, ReleaseVersion installed) => new(
        "updates.not-newer",
        $"Release {requested} is not newer than {installed}, which runs now.");
}
