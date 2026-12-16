using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace GameDeck.Ui.Security;

/// <summary>
/// The headers that every response carries, pages, files, redirects and errors alike. The
/// content security policy lets a page run only the panel's own scripts and the inline
/// script that carries this response's nonce, connect only to the panel, and be shown in
/// no frame. Styles may be inline: MudBlazor and the panel set style attributes, and
/// MudBlazor's theme is a style element; a stylesheet cannot run code.
/// </summary>
public static class SecurityHeaders
{
    private static readonly object _nonceKey = new();

    /// <summary>Adds the headers to every response from here on.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            context.Items[_nonceKey] = nonce;

            // Set as the response starts: an error page clears the headers set before it.
            // Registered first, this runs last, so the headers replace those that Blazor and
            // antiforgery set, which forbid frames from other sites only.
            context.Response.OnStarting(() =>
            {
                Apply(context.Response.Headers, nonce);
                return Task.CompletedTask;
            });
            return next(context);
        });

    /// <summary>The nonce that lets this response's inline scripts run, such as Blazor's import map.</summary>
    public static string CspNonce(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Items[_nonceKey] as string
            ?? throw new InvalidOperationException($"{nameof(UseSecurityHeaders)} has not run for this request.");
    }

    private static void Apply(IHeaderDictionary headers, string nonce)
    {
        headers.ContentSecurityPolicy = string.Join(
            "; ",
            "default-src 'self'",
            $"script-src 'self' 'nonce-{nonce}'",
            "style-src 'self' 'unsafe-inline'",
            // MudBlazor's stylesheet draws the colour picker's background from a data: image.
            "img-src 'self' data:",
            // Blazor's connection to the server, a WebSocket to the panel itself.
            "connect-src 'self'",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action 'self'",
            "frame-ancestors 'none'");

        // For browsers that do not know frame-ancestors.
        headers.XFrameOptions = "DENY";
        headers.XContentTypeOptions = "nosniff";

        // Links lead to GitHub at most, which needs to know nothing about the panel.
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

        // No other site may open the panel in a window it can reach, or load its files.
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers["Cross-Origin-Embedder-Policy"] = "require-corp";
    }
}
