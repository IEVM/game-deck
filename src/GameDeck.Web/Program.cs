using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Infrastructure;
using GameDeck.Infrastructure.Backups;
using GameDeck.Persistence;
using GameDeck.Persistence.Secrets;
using GameDeck.Ui;
using GameDeck.Web.Accounts;
using GameDeck.Web.Catalog;
using GameDeck.Web.Health;
using Microsoft.Data.Sqlite;

if (args is [HealthProbe.Argument])
{
    return await HealthProbe.RunAsync();
}

if (args is [PanelVerification.Argument])
{
    return await PanelVerification.RunAsync();
}

if (args is [CatalogCheck.Argument, ..])
{
    return await CatalogCheck.RunAsync(args, Console.Out, Console.Error);
}

// Resetting the owner needs the panel's services and database, but not the panel itself.
var resettingOwner = args is [OwnerReset.Argument];
var builder = WebApplication.CreateBuilder(resettingOwner ? [] : args);
if (resettingOwner)
{
    // It prints what it has to say, without the panel's log.
    builder.Logging.ClearProviders();
}

// Lifetime mistakes, such as a singleton holding on to a scoped service, fail at
// start in every environment, not only in Development.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// Everything the panel keeps lives in one folder: the database and restic's cache.
// Relative paths are relative to the app; the container sets an absolute one.
var dataDirectory = Path.GetFullPath(builder.Configuration["DataDirectory"] ?? "data", builder.Environment.ContentRootPath);
Directory.CreateDirectory(dataDirectory);
var database = new SqliteConnectionStringBuilder { DataSource = Path.Combine(dataDirectory, "gamedeck.db") };

builder.Services
    .AddCore()
    .AddPersistence(database.ToString())
    .AddInfrastructure()
    .AddUi();

// The panel's secret key, in the file install.sh makes; see docs/security.md.
builder.Services.Configure<SecretKeyOptions>(builder.Configuration.GetSection(SecretKeyOptions.Section));

// restic keeps what it knows of each repository with the panel's data, unless told otherwise.
builder.Services.PostConfigure<BackupOptions>(options => options.CacheDirectory ??= Path.Combine(dataDirectory, "restic-cache"));

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// Stopping, for an update or a restart, the panel lets running server operations finish
// first, for this long at most. compose.yaml gives it longer before Docker kills it.
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = ServerOperations.DrainTime);

var app = builder.Build();
await app.Services.MigrateDatabaseAsync();
if (resettingOwner)
{
    return await OwnerReset.RunAsync(app.Services, Console.Out, Console.Error);
}

app.UseUi();

// Answers "Healthy" or "Unhealthy" and nothing more, to anyone: Docker and self-updates ask.
app.MapHealthChecks("/" + HealthProbe.Path).AllowAnonymous();

await app.RunAsync();
return 0;
