using Docker.DotNet;
using GameDeck.Core.Containers;
using GameDeck.Infrastructure.Containers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Adds the services of GameDeck.Infrastructure: adapters to the real world, such as Docker.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<DockerOptions>()
            .BindConfiguration(DockerOptions.Section)
            .Validate(options => options.Endpoint is null || options.Endpoint.IsAbsoluteUri, "Docker:Endpoint must be a full address, such as unix:///var/run/docker.sock.")
            .ValidateOnStart();

        services.AddSingleton<IDockerClient>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<DockerOptions>>().Value;

            // No timeout of its own: stopping a game can take minutes while it saves, and
            // Docker already bounds a stop by the container's stop timeout. Callers cancel
            // other requests with their tokens.
            var builder = new DockerClientBuilder().WithTimeout(Timeout.InfiniteTimeSpan);
            return (options.Endpoint is { } endpoint ? builder.WithEndpoint(endpoint) : builder).Build();
        });
        services.AddSingleton<IContainerRuntime, DockerContainerRuntime>();

        return services;
    }
}
