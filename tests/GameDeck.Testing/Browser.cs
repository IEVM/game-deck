using System.Net;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace GameDeck.Testing;

/// <summary>
/// Drives the app like a browser without scripts: opens pages, follows redirects, keeps
/// cookies, and submits forms with their hidden fields, such as the antiforgery token.
/// The account pages are plain forms, so this covers them completely.
/// </summary>
/// <param name="client">
/// A client from <c>WebApplicationFactory</c> on <c>https://localhost</c>, so the
/// HTTPS-only cookies are sent, with redirects followed.
/// </param>
public sealed class Browser(HttpClient client)
{
    public HttpClient Client => client;

    public async Task<Page> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);
        return await Page.ReadAsync(response, cancellationToken);
    }

    /// <summary>Submits the Blazor form with this <c>FormName</c>.</summary>
    public Task<Page> SubmitAsync(
        Page page,
        string formName,
        IReadOnlyDictionary<string, string>? fields = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        var form = page.Document.QuerySelectorAll("form")
            .SingleOrDefault(candidate => candidate.QuerySelector("input[name=_handler]")?.GetAttribute("value") == formName)
            ?? throw new InvalidOperationException($"{page.Url} has no form named {formName}.");

        return SubmitAsync(page, form, fields, cancellationToken);
    }

    /// <summary>Submits a form, sending its hidden fields plus the given ones.</summary>
    public async Task<Page> SubmitAsync(
        Page page,
        IElement form,
        IReadOnlyDictionary<string, string>? fields = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(form);

        var values = form.QuerySelectorAll("input[type=hidden]")
            .Where(input => input.GetAttribute("name") is not null)
            .ToDictionary(input => input.GetAttribute("name")!, input => input.GetAttribute("value") ?? "");
        foreach (var (name, value) in fields ?? new Dictionary<string, string>())
        {
            values[name] = value;
        }

        var action = form.GetAttribute("action") is { Length: > 0 } target ? new Uri(page.Url, target) : page.Url;
        using var content = new FormUrlEncodedContent(values);
        using var response = await client.PostAsync(action, content, cancellationToken);
        return await Page.ReadAsync(response, cancellationToken);
    }
}

/// <summary>A page as the browser ended up on it, after redirects.</summary>
public sealed record Page(HttpStatusCode Status, Uri Url, IDocument Document)
{
    private static readonly HtmlParser _parser = new();

    public string Path => Url.AbsolutePath;

    /// <summary>The visible text, with whitespace collapsed, for assertions on wording.</summary>
    public string Text => string.Join(' ', Document.Body!.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static async Task<Page> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        return new Page(response.StatusCode, response.RequestMessage!.RequestUri!, await _parser.ParseDocumentAsync(html, cancellationToken));
    }
}
