using GameDeck.Core;
using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using GameDeck.Ui.Accounts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace GameDeck.Ui.GameData;

/// <summary>
/// Sends a backup of a server's world as a zip, streamed from its destination as restic
/// reads it: a world can be gigabytes, which neither the panel's disk nor its memory should
/// hold. It answers a form the World… dialog posts, with the page's antiforgery token, so
/// another site cannot have a browser fetch backups from a bucket that charges for it.
/// Refusals are a line of text, which the browser shows in place of the page.
/// </summary>
public static class BackupDownloadEndpoint
{
    private const string Route = "/servers/{id:guid}/backups/{at:long}/zip";

    /// <summary>Where the form for the server's backup, by when it was made, posts to.</summary>
    public static string Path(ServerId id, DateTimeOffset at) => $"/servers/{id.Value}/backups/{at.ToUnixTimeSeconds()}/zip";

    internal static IEndpointRouteBuilder MapBackupDownloadEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(Route, async (Guid id, long at, HttpContext context, IAntiforgery antiforgery, WorldBackups backups) =>
            {
                // The antiforgery middleware only records a missing or wrong token; an
                // endpoint that binds no form fields has to check the result itself.
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    await RefuseAsync(context, StatusCodes.Status400BadRequest, "The download came without the page's form token. Reload the page and try again.");
                    return;
                }

                var found = await backups.DownloadAsync(context.User.ToActor(), new ServerId(id), DateTimeOffset.FromUnixTimeSeconds(at), context.RequestAborted);
                if (!found.Succeeded)
                {
                    await RefuseAsync(context, StatusOf(found.Error), found.Error.Message);
                    return;
                }

                var response = context.Response;
                response.ContentType = "application/zip";
                response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = found.Value.FileName }.ToString();
                var written = await found.Value.WriteToAsync(response.Body, context.RequestAborted);
                if (written.Succeeded)
                {
                    return;
                }

                if (response.HasStarted)
                {
                    // Part of the zip has gone; cutting the response short tells the browser
                    // the download failed, rather than leave it a broken zip.
                    context.Abort();
                    return;
                }

                response.Clear();
                await RefuseAsync(context, StatusCodes.Status502BadGateway, context.User.IsOwner() ? written.Error.Details ?? written.Error.Message : written.Error.Message);
            })
            .RequireAuthorization(AccountPolicies.Ready)
            .DisableAntiforgery();

        return endpoints;
    }

    private static Task RefuseAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(message, context.RequestAborted);
    }

    private static int StatusOf(Error error) => error.Code switch
    {
        "servers.not-signed-in" => StatusCodes.Status401Unauthorized,
        "servers.not-found" or "world-backups.no-backup" => StatusCodes.Status404NotFound,
        "world-restores.not-allowed" => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status400BadRequest,
    };
}
