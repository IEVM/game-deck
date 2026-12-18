using MudBlazor;

namespace GameDeck.Ui;

/// <summary>
/// The panel's look, carried over from the first GameDeck: dark navy surfaces, a teal
/// accent, and flat cards separated by thin borders rather than shadows.
/// </summary>
public static class GameDeckTheme
{
    public static MudTheme Theme { get; } = new()
    {
        PaletteDark = new PaletteDark
        {
            Primary = "#51d7ac",
            PrimaryContrastText = "#07241c",
            Secondary = "#9398ff",
            Tertiary = "#f0ab63",
            Info = "#7cb7ff",
            Success = "#51d7ac",
            Warning = "#f0ab63",
            Error = "#ff7785",
            Black = "#0b0f16",
            Background = "#0b0f16",
            BackgroundGray = "#101722",
            Surface = "#151b25",
            DrawerBackground = "#0e131b",
            DrawerText = "#99a3b5",
            DrawerIcon = "#99a3b5",
            AppbarBackground = "#0e131b",
            AppbarText = "#ecf0f8",
            TextPrimary = "#ecf0f8",
            TextSecondary = "#95a1b4",
            TextDisabled = "#657187",
            ActionDefault = "#95a1b4",
            ActionDisabled = "#657187",
            ActionDisabledBackground = "#1a212c",
            LinesDefault = "#283142",
            LinesInputs = "#354255",
            TableLines = "#283142",
            Divider = "#283142",
            DividerLight = "#1d2430",
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["Inter", "ui-sans-serif", "system-ui", "-apple-system", "Segoe UI", "sans-serif"],
            },
            // Material writes button labels in capitals; the old panel did not.
            Button = new ButtonTypography
            {
                TextTransform = "none",
                FontWeight = "600",
            },
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "12px",
            DrawerWidthLeft = "260px",
        },
    };

    /// <summary>
    /// The colours of a chart's lines, one for each thing drawn and kept with it, in this
    /// order. Checked on the card surface for contrast and for colour blindness, in which
    /// neighbours in the order stay apart.
    /// </summary>
    public static IReadOnlyList<string> ChartColours { get; } =
        ["#338ced", "#e76624", "#00a888", "#d28e05", "#e24d8b", "#0aac23", "#9887ef", "#eb6263"];

    /// <summary>A whole drawn beneath its parts, such as the host under its servers: muted text's grey.</summary>
    public const string ChartWholeColour = "#95a1b4";

    /// <summary>What is left past the last chart colour, added up: disabled text's grey.</summary>
    public const string ChartRestColour = "#657187";
}
