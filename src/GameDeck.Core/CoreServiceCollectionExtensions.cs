using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Capacity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Combinations;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using GameDeck.Core.Usage;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GameDeck.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services of GameDeck.Core: use cases and domain services, and Identity's
    /// account rules. Identity's storage comes from the persistence layer, and the
    /// container runtime, the host's usage, the updater, the release feed, the catalog's
    /// source, the game data folder and the backup store from Infrastructure or Simulation,
    /// and the backup settings' store from the persistence layer.
    /// </summary>
    public static IServiceCollection AddCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);

        services.AddIdentityCore<User>(ConfigureIdentity)
            .AddTokenProvider<AuthenticatorTokenProvider<User>>(TokenOptions.DefaultAuthenticatorProvider)
            .AddUserConfirmation<EnabledAccountConfirmation>();

        services.AddSingleton<SetupCode>();
        services.AddScoped<OwnerSetup>();
        services.AddScoped<AccountManagement>();
        services.AddScoped<AccountSecurity>();
        services.AddScoped<OwnerRecovery>();
        services.AddScoped<ActivityHistory>();
        services.AddScoped<ServerManagement>();
        services.AddScoped<ServerControl>();
        services.AddScoped<ServerLogs>();
        services.AddScoped<ServerAccess>();
        services.AddScoped<ServerCapacity>();
        services.AddSingleton<BaselineMeasurement>();
        services.AddScoped<ServerCombinations>();
        services.AddSingleton<CombinationSwitcher>();
        services.AddSingleton<ServerOperations>();
        services.AddHostedService<ServerOperationsService>();

        services.AddSingleton<ContainerMonitor>();
        services.AddHostedService<ContainerMonitorService>();

        services.AddSingleton<UsageSampler>();
        services.AddHostedService<UsageSamplerService>();
        services.AddSingleton<UsageRecorder>();
        services.AddHostedService<UsageRecorderService>();
        services.AddSingleton<UsageHistoryReader>();

        services.TryAddSingleton(InstalledRelease.Current);
        services.AddScoped<PanelUpdates>();
        services.AddSingleton<UpdateAdmission>();
        services.AddSingleton<UpdateMonitor>();
        services.AddHostedService<UpdateMonitorService>();
        services.AddSingleton<UpdateScheduler>();
        services.AddHostedService<UpdateSchedulerService>();

        services.AddSingleton<GameCatalog>();
        services.AddSingleton<CatalogDownloads>();
        services.AddScoped<CatalogVersions>();
        services.AddScoped<ServerGames>();
        services.AddSingleton<UndoPoints>();
        services.AddSingleton<WorkFolders>();
        services.AddSingleton<GameUpdateRun>();
        services.AddScoped<GameUpdates>();
        services.AddScoped<WorldAccess>();
        services.AddSingleton<WorldRestoreRun>();
        services.AddScoped<WorldRestores>();
        services.AddSingleton(WorldUploadLimits.Default);
        services.AddSingleton<WorldUploadRun>();
        services.AddScoped<WorldUploads>();

        services.AddSingleton<BackupSettingsGate>();
        services.AddScoped<BackupDestinations>();
        services.AddScoped<BackupTargets>();
        services.AddScoped<BackupRetentionPolicy>();
        services.AddScoped<OldBackupFlagSetting>();
        services.AddScoped<OldBackups>();
        services.AddSingleton<BackupCheckRun>();
        services.AddScoped<BackupChecks>();
        services.AddSingleton<BackupMaintenance>();
        services.AddHostedService<BackupMaintenanceService>();

        services.AddScoped<ServerSchedules>();
        services.AddSingleton<ServerScheduler>();
        services.AddHostedService<ServerSchedulerService>();
        services.AddSingleton<DestinationBackups>();
        services.AddSingleton<GameRcon>();
        services.AddSingleton<WorldSaves>();
        services.AddScoped<ServerPlayers>();
        services.AddSingleton<ServerBackupRun>();
        services.AddScoped<ServerBackups>();
        services.AddSingleton<WorldBackupRun>();
        services.AddScoped<WorldBackups>();

        return services;
    }

    private static void ConfigureIdentity(IdentityOptions options)
    {
        // Length over composition rules (NIST SP 800-63B, OWASP ASVS 2.1): any 12 or
        // more characters, no required digits or symbols.
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;

        // Per account, not per address: five wrong passwords lock it for 15 minutes.
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

        // Accounts have a user name and no e-mail address.
        options.User.RequireUniqueEmail = false;
        options.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._";

        // Makes sign-in ask EnabledAccountConfirmation, so disabled accounts are refused.
        options.SignIn.RequireConfirmedAccount = true;
    }
}
