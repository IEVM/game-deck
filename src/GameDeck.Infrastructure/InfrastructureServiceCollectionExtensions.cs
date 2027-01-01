using Docker.DotNet;
using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Updates;
using GameDeck.Core.Usage;
using GameDeck.Infrastructure.Backups;
using GameDeck.Infrastructure.Catalog;
using GameDeck.Infrastructure.Containers;
using GameDeck.Infrastructure.GameData;
using GameDeck.Infrastructure.Updates;
using GameDeck.Infrastructure.Usage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Adds the services of GameDeck.Infrastructure: adapters to the real world, such as Docker, the host, the updater, GitHub, the catalog's folder, the game data folder and restic.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<DockerOptions>()
            .BindConfiguration(DockerOptions.Section)
            .Validate(
                options => options.Endpoint is null || (options.Endpoint.IsAbsoluteUri && options.Endpoint.Scheme is "unix" or "tcp"),
                "Docker:Endpoint must be a full address at unix:// or tcp://, such as unix:///var/run/docker.sock.")
            .ValidateOnStart();

        services.AddSingleton<IDockerClient>(provider =>
            // No timeout of its own: stopping a game can take minutes while it saves, and
            // Docker already bounds a stop by the container's stop timeout. Callers cancel
            // other requests with their tokens.
            new DockerClientBuilder().WithEndpoint(Endpoint(provider)).WithTimeout(Timeout.InfiniteTimeSpan).Build());
        services.AddSingleton(provider => new DockerLogs(DockerLogs.CreateClient(Endpoint(provider))));
        services.AddSingleton<IContainerRuntime, DockerContainerRuntime>();
        services.AddSingleton<IHostUsageReader>(provider => new ProcHostUsageReader(provider.GetRequiredService<TimeProvider>()));

        services.AddOptions<UpdaterOptions>()
            .BindConfiguration(UpdaterOptions.Section)
            .Validate(options => options.Directory is null || Path.IsPathFullyQualified(options.Directory), "Updater:Directory must be a full path, such as /updates.")
            .ValidateOnStart();
        services.AddSingleton<IUpdater, FileUpdater>();

        services.AddOptions<GameDataOptions>()
            .BindConfiguration(GameDataOptions.Section)
            .Validate(options => options.Directory is null || Path.IsPathFullyQualified(options.Directory), "GameData:Directory must be a full path, such as /games.")
            .Validate(options => options.Directory is null || Directory.Exists(options.Directory), "GameData:Directory must be a folder that is there; compose.yaml mounts it.")
            .ValidateOnStart();
        services.AddSingleton<IGameFiles, FolderGameFiles>();
        services.AddSingleton<IRconClient, RconClient>();

        services.AddOptions<BackupOptions>()
            .BindConfiguration(BackupOptions.Section)
            // compose.yaml sets it empty when the installation has no backups folder.
            .PostConfigure(options => options.Directory = string.IsNullOrEmpty(options.Directory) ? null : options.Directory)
            .Validate(options => options.Directory is null || Path.IsPathFullyQualified(options.Directory), "Backups:Directory must be a full path, such as /backups.")
            .Validate(options => options.Directory is null || Directory.Exists(options.Directory), "Backups:Directory must be a folder that is there; compose.yaml mounts it.")
            .Validate(options => options.CacheDirectory is null || Path.IsPathFullyQualified(options.CacheDirectory), "Backups:CacheDirectory must be a full path.")
            .ValidateOnStart();
        services.AddSingleton<IBackupStore, ResticBackupStore>();

        // One client for as long as the panel runs, which opens new connections now and
        // then, so it follows changes to GitHub's addresses.
        services.AddKeyedSingleton(GitHubReleaseFeed.ClientKey, (_, _) => new HttpClient(
            new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
        {
            Timeout = TimeSpan.FromSeconds(15),
        });
        services.AddSingleton<IReleaseFeed, GitHubReleaseFeed>();
        services.AddSingleton<ICatalogFeed, GitHubCatalogFeed>();

        return services;
    }

    private static Uri Endpoint(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<DockerOptions>>().Value.Endpoint ?? DockerOptions.LocalSocket;
}
