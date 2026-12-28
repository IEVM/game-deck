using GameDeck.Core;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Ui.Accounts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace GameDeck.Ui.GameData;

/// <summary>
/// Takes a zip of a world for a server, as the request's body, and streams it to disk as it
/// comes: a world can be gigabytes, which neither a form nor Blazor's connection should
/// hold. The antiforgery token comes in a header, so the body is never read as a form.
/// It answers 202 once the zip is all there and is being put in place, which the server's
/// card then follows, or an error status with what went wrong.
/// </summary>
public static class WorldUploadEndpoint
{
    /// <summary>The header the antiforgery token comes in, as ASP.NET Core reads it by default.</summary>
    public const string TokenHeader = "RequestVerificationToken";

    private const string Route = "/servers/{id:guid}/world";

    /// <summary>Where a zip of the server's world goes.</summary>
    public static string Path(ServerId id) => $"/servers/{id.Value}/world";

    internal static IEndpointRouteBuilder MapWorldUploadEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(Route, async (Guid id, HttpContext context, IAntiforgery antiforgery, WorldUploads uploads, WorldUploadLimits limits) =>
            {
                // The antiforgery middleware only records a missing or wrong token; an
                // endpoint that reads no form fields has to check the result itself.
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    return Refused(StatusCodes.Status400BadRequest, "The upload came without the page's form token. Reload the page and try again.");
                }

                // Kestrel holds bodies to 30 MB unless an endpoint says otherwise.
                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } body)
                {
                    body.MaxRequestBodySize = limits.MostBytes;
                }

                var request = context.Request;
                var taken = await uploads.UploadAsync(context.User.ToActor(), new ServerId(id), request.Body, request.ContentLength, context.RequestAborted);
                return taken.Succeeded ? Results.Accepted() : Refused(StatusOf(taken.Error), taken.Error.Message);
            })
            .RequireAuthorization(AccountPolicies.Ready)
            .DisableAntiforgery();

        return endpoints;
    }

    private static IResult Refused(int status, string message) => Results.Json(new UploadRefusal(message), statusCode: status);

    private static int StatusOf(Error error) => error.Code switch
    {
        "servers.not-signed-in" => StatusCodes.Status401Unauthorized,
        "servers.not-found" => StatusCodes.Status404NotFound,
        "world-restores.not-allowed" => StatusCodes.Status403Forbidden,
        "world-uploads.no-length" => StatusCodes.Status411LengthRequired,
        "world-uploads.too-large" => StatusCodes.Status413PayloadTooLarge,
        "world-uploads.no-room" => StatusCodes.Status507InsufficientStorage,
        "servers.busy" or "world-restores.not-now" => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };

    /// <summary>Why an upload was refused, as the page shows it.</summary>
    /// <param name="Message">What went wrong, in words.</param>
    internal sealed record UploadRefusal(string Message);
}
