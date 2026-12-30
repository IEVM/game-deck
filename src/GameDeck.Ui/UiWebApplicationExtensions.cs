using GameDeck.Ui.Accounts;
using GameDeck.Ui.Components;
using GameDeck.Ui.GameData;
using GameDeck.Ui.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GameDeck.Ui;

public static class UiWebApplicationExtensions
{
    /// <summary>
    /// Adds the user interface's request pipeline and endpoints. Both hosts serve the
    /// same interface, so this is the one place it is set up.
    /// </summary>
    public static WebApplication UseUi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseSecurityHeaders();

        // Only on HTTPS, as tailscale serve passes requests on, and never for localhost.
        app.UseHsts();

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/error", createScopeForErrors: true);
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        var options = app.Services.GetRequiredService<IOptions<UiOptions>>().Value;

        // Stylesheets and scripts are needed on the sign-in page, before anyone signs in.
        app.MapStaticAssets().AllowAnonymous();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode()
            .AddAdditionalAssemblies([.. options.AdditionalPageAssemblies]);
        app.MapAccountEndpoints();
        app.MapWorldUploadEndpoint();
        app.MapBackupDownloadEndpoint();

        return app;
    }
}
