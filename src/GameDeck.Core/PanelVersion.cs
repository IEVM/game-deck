using System.Reflection;

namespace GameDeck.Core;

/// <summary>
/// The release the panel was built as, such as "2026.12.16.1". The release job stamps it
/// in through the GameDeckVersion property (see Directory.Build.props); every other build
/// is <see cref="Development"/>.
/// </summary>
public static class PanelVersion
{
    public const string Development = "development";

    public static string Current { get; } =
        typeof(PanelVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Development;
}
