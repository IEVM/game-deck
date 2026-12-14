# 2. MudBlazor for the user interface

- **Date:** 2026-12-14
- **Status:** Accepted

## Context

The panel is a Blazor app written entirely in C#. It needs tables, forms, dialogs, menus, notifications and a responsive navigation drawer. It should look like the first GameDeck (dark navy surfaces, a teal accent, flat cards with thin borders), and be usable on a phone without being designed for one first.

Writing these components ourselves would take as long as the rest of the panel and would need its own accessibility and browser testing. The options weighed:

- **MudBlazor:** Material Design components written in C#, with a theme object that sets colours, fonts and corner radius in one place. Large, actively maintained, MIT licensed. Ships analyzers that flag invalid component parameters at build time.
- **Fluent UI Blazor:** Microsoft's components. Well made, but the look is Microsoft's own and harder to bend towards the old panel.
- **Radzen Blazor:** a wide set of components, with theming mostly through prebuilt themes and CSS.
- **Bootstrap with our own components:** the most control and the most work; every dialog, menu and snackbar would be ours to build and maintain.

## Decision

Use MudBlazor, themed after the old panel:

- `GameDeckTheme.cs` is the one place colours, fonts and the corner radius are set. MudBlazor publishes them as `--mud-palette-*` CSS variables, and `app.css` uses those variables rather than repeating the values.
- `app.css` only adds what the theme cannot express: borders instead of shadows, the card gradient, the brand mark and the small uppercase labels. Its classes start with `gd-`.
- The rules for using the components are written down in [UI guidelines](../ui-guidelines.md). The playground's style guide page shows each reusable component.

## Consequences

- Most screens are put together from ready components, so work goes into the panel's behaviour rather than its widgets.
- The theme and the guidelines keep pages consistent, and the build's analyzers catch invalid component parameters.
- MudBlazor sets some styles inline. When security headers arrive, the Content Security Policy needs `style-src 'unsafe-inline'` or MudBlazor's nonce support; scripts stay restricted.
- Major MudBlazor releases rename parameters. Dependabot proposes them as their own pull requests, and the style guide page is where to check that nothing broke.
- Material Design shows through in places (ripples, input underlines). Where it clashes with the old look, the theme or a `gd-` class adjusts it; we do not fork components.
