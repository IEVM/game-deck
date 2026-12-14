using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace GameDeck.Ui;

public static class UiServiceCollectionExtensions
{
    /// <summary>Adds the services of GameDeck.Ui: Blazor components with interactive server rendering, and MudBlazor.</summary>
    public static IServiceCollection AddUi(this IServiceCollection services, Action<UiOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddRazorComponents()
            .AddInteractiveServerComponents();
        services.AddMudServices();

        var options = services.AddOptions<UiOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        return services;
    }
}
