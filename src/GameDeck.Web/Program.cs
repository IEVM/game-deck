using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Infrastructure;
using GameDeck.Persistence;
using GameDeck.Ui;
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

var builder = WebApplication.CreateBuilder(args);

// Lifetime mistakes, such as a singleton holding on to a scoped service, fail at
// start in every environment, not only in Development.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// Everything the panel keeps lives in one folder: the database now, backups' settings
// later. Relative paths are relative to the app; the container sets an absolute one.
var dataDirectory = Path.GetFullPath(builder.Configuration["DataDirectory"] ?? "data", builder.Environment.ContentRootPath);
Directory.CreateDirectory(dataDirectory);
var database = new SqliteConnectionStringBuilder { DataSource = Path.Combine(dataDirectory, "gamedeck.db") };

builder.Services
    .AddCore()
    .AddPersistence(database.ToString())
    .AddInfrastructure()
    .AddUi();

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// Stopping, for an update or a restart, the panel lets running server operations finish
// first, for this long at most. compose.yaml gives it longer before Docker kills it.
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = ServerOperations.DrainTime);

var app = builder.Build();
await app.Services.MigrateDatabaseAsync();
app.UseUi();

// Answers "Healthy" or "Unhealthy" and nothing more, to anyone: Docker and self-updates ask.
app.MapHealthChecks("/" + HealthProbe.Path).AllowAnonymous();

await app.RunAsync();
return 0;
