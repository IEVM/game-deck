using GameDeck.Ui.Components;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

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

        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/error", createScopeForErrors: true);
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

        app.MapStaticAssets();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        return app;
    }
}
