using System.Reflection;

namespace GameDeck.Ui;

/// <summary>Settings a host passes to the user interface.</summary>
public sealed class UiOptions
{
    /// <summary>
    /// Text shown in a banner on every page, telling people which environment they
    /// are looking at. No banner is shown when this is null.
    /// </summary>
    public string? EnvironmentBanner { get; set; }

    /// <summary>
    /// A component shown at the end of the environment banner, such as the playground's
    /// switch between sample accounts. Needs <see cref="EnvironmentBanner"/>.
    /// </summary>
    public Type? EnvironmentBannerContent { get; set; }

    /// <summary>A note under the sign-in form, such as the playground's sample accounts.</summary>
    public string? SignInHint { get; set; }

    /// <summary>
    /// Assemblies besides GameDeck.Ui whose pages are served, for pages that only
    /// one host has (the playground's style guide, for example).
    /// </summary>
    public IList<Assembly> AdditionalPageAssemblies { get; } = [];

    /// <summary>Extra entries in the navigation menu, for those host-only pages.</summary>
    public IList<NavigationLink> AdditionalNavigation { get; } = [];
}

/// <summary>An entry in the navigation menu.</summary>
/// <param name="Title">The text shown.</param>
/// <param name="Href">The page's address.</param>
/// <param name="Icon">A MudBlazor icon, such as <c>Icons.Material.Outlined.Palette</c>.</param>
public sealed record NavigationLink(string Title, string Href, string Icon);
