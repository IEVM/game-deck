# UI guidelines

How GameDeck's pages look and behave. The playground's style guide page (`/styleguide`, run with `dotnet run --project src/GameDeck.Playground`) shows everything described here. Why MudBlazor was chosen is recorded in [ADR 0002](adr/0002-mudblazor-for-the-user-interface.md).

## Where things live

| What | Where |
| --- | --- |
| Colours, fonts, corner radius | `src/GameDeck.Ui/GameDeckTheme.cs`, the only place colours are set |
| Borders, card gradient, labels, brand | `src/GameDeck.Ui/wwwroot/app.css`, classes starting with `gd-` |
| Reusable components | `src/GameDeck.Ui/Components/` |
| Living reference | `src/GameDeck.Playground/Components/Pages/StyleGuide.razor` |

Rules:

- `app.css` uses the theme's CSS variables (`var(--mud-palette-primary)`, `var(--mud-palette-text-secondary)`, …). A hex value goes in `app.css` only if the theme has no role for it, and then once, as a `--gd-` variable in `:root`.
- Every reusable component appears on the style guide page, rendered from the real component and not from copied markup. A pull request that adds or changes one updates the page too.
- Use a MudBlazor component before writing markup by hand. Style it with its parameters (`Color`, `Variant`, `Typo`) first, then a `gd-` class. Do not override MudBlazor's own classes except to remove shadows or Material effects that clash with the look.

## Colours

The look is the first GameDeck's: dark navy surfaces, a teal accent, flat cards separated by thin borders rather than shadows. Colours are chosen by role, never by hue:

| Role | Use for | In code |
| --- | --- | --- |
| Primary (teal) | The main action of a screen, links, the active navigation entry, "running" | `Color.Primary` |
| Success (teal) | A finished action, a healthy state | `Color.Success` |
| Warning (amber) | Needs attention soon: an update available, capacity nearly full | `Color.Warning` |
| Error (rose) | Failed, stopped unexpectedly, and destructive actions | `Color.Error` |
| Info (blue) | Neutral facts the user should notice | `Color.Info` |
| Secondary (indigo) | Roles and other tags that are not states, such as the "Owner" chip | `Color.Secondary` |
| Default (grey) | States without meaning to the user, such as "Not installed" | `Color.Default` |

- Muted text uses the `gd-muted` class, never `Color.Secondary`: in this theme secondary is indigo, not grey.
- Small uppercase captions use `gd-label`; the overline above a page title is `gd-eyebrow`.
- Colour is never the only signal. A state also has a word ("Running") or an icon with a label.
- A chart takes its line colours from `GameDeckTheme.ChartColours`, in that order, one for each thing drawn, and never repeats one: what is left past the last is added up into one grey line. A whole drawn beneath its parts, such as the host under its servers, is a grey area. Every chart has a legend in words, and the status colours are never a line's.

## Text

- Sentence case everywhere: "Restart server", not "Restart Server". Only `gd-label`, `gd-eyebrow` and navigation group titles are shown in capitals, and CSS does that; the text itself stays in sentence case. The brand name is the one exception.
- Buttons say what they do, with a verb: "Restart", "Delete backup". Not "OK" or "Yes".
- Messages say what happened and what to do next: "Valheim did not start: port 2456 is in use by Enshrouded. Stop Enshrouded or change the port."
- Numbers come with units and a space before them: "12 GiB", "3 players". Memory and disk sizes use binary units (MiB, GiB).
- Every page starts with `PageHeading`: a short eyebrow (the area, such as "Servers") and a title.

## Actions

- One primary button per screen or card: `Variant.Filled` with `Color.Primary`. Others are `Variant.Outlined` or `Variant.Text`.
- Actions that lose data or interrupt players ask for confirmation in a dialog: stop, restart, delete, restore a backup, update a game. The dialog names the server and the consequence ("Everyone playing on it is disconnected"), and its confirm button repeats the action ("Restart"), never "Yes".
- Actions that are easily undone or harmless (start, open logs) do not ask.
- Long-running actions disable their button and show progress on it, so they cannot be started twice. The result is reported in a snackbar.
- An action the user may not perform is hidden when it never applies to them, and disabled with a tooltip explaining why when it applies but is blocked right now (for example "Not enough free memory").

## Pages and forms

- Every page needs a signed-in account by default. A page for the owner says `@attribute [Authorize(Policy = AccountPolicies.Owner)]`; hiding its menu entry is not enough.
- Interactive pages use MudBlazor's inputs (`MudTextField` and so on).
- The account pages (sign-in, setup, password, two-factor) are plain forms, where MudBlazor's inputs do not work. They use `AccountField` for text boxes and MudBlazor only for what needs no interaction: buttons, alerts and text. They live in `Components/Account/` and share `AccountLayout`.

## Scripts, styles and other sites

Every response carries a content security policy (`Security/SecurityHeaders.cs`):

- Scripts come only from the panel's own files. An inline script runs only with this response's nonce, `nonce="@HttpContext.CspNonce()"`; event handler attributes such as `onclick` never run. Behaviour belongs in components.
- Styles may be inline: MudBlazor needs it, and so do widths drawn from data, such as the capacity bar.
- Nothing is loaded from another site: no fonts, images or scripts from a CDN. Links to other sites are fine; they open without a referrer.
- The panel cannot be shown in a frame.

## Layout and phones

- Usable on a phone, designed for a desktop. Below 960 px the navigation drawer closes and a top bar with a menu button appears.
- Use `MudGrid` breakpoints so cards stack on narrow screens; nothing scrolls sideways except tables and logs.
- Touch targets are at least 24 × 24 px (WCAG AA); all MudBlazor sizes meet this. `Size.Small` is fine in dense places such as server cards; a screen's main action uses the default size.

## Accessibility

- Each page has exactly one `h1` (the `PageHeading` title). Headings follow in order without skipping levels.
- Icon-only buttons have an `aria-label`.
- Form fields have a visible `Label`, and errors are shown next to the field.
- Text contrast follows WCAG AA. Check new colour combinations before adding them.
