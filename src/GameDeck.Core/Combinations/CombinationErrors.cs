namespace GameDeck.Core.Combinations;

/// <summary>The expected refusals of quick combinations.</summary>
public static class CombinationErrors
{
    /// <summary>The code of <see cref="Exceeded"/>, whatever combination it is about.</summary>
    public const string ExceededCode = "combinations.exceeded";

    public static Error NotFound { get; } = new(
        "combinations.not-found",
        "This combination is no longer in the panel. Reload the page.");

    public static Error InvalidName { get; } = new(
        "combinations.invalid-name",
        $"Give the combination a name of up to {Combination.MaxNameLength} characters.");

    public static Error NameTaken { get; } = new(
        "combinations.name-taken",
        "Another combination already has this name.");

    public static Error UnknownServer { get; } = new(
        "combinations.unknown-server",
        "One of the servers is no longer in the panel. Reload the page.");

    public static Error DockerUnreachable { get; } = new(
        "combinations.docker-unreachable",
        "The panel cannot reach Docker, so it does not know which servers run. Try again in a moment.");

    /// <summary>Two of its servers share an exclusive group, so they never run together.</summary>
    public static Error GroupClash(string first, string second, string group) => new(
        "combinations.group-clash",
        $"{first} and {second} are both in the exclusive group {group}, so they cannot run together. Leave one of them out.");

    public static Error Missing(string serverName) => new(
        "combinations.missing",
        $"The container of {serverName} is missing, so it cannot be started.");

    public static Error Switching(string combinationName) => new(
        "combinations.switching",
        $"The panel is still switching to {combinationName}. Try again once it has finished.");

    /// <summary>Its servers do not fit, even with every other server stopped. The owner may switch anyway.</summary>
    public static Error Exceeded(string combinationName, MemorySize needed, MemorySize available) => new(
        ExceededCode,
        $"The servers of {combinationName} are planned to use {needed} of RAM, but only {Positive(available)} is left for servers.");

    private static MemorySize Positive(MemorySize memory) => memory > MemorySize.Zero ? memory : MemorySize.Zero;
}
