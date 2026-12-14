using GameDeck.Core;
using GameDeck.Infrastructure;
using GameDeck.Persistence;
using GameDeck.Ui;
using Microsoft.Data.Sqlite;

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

var app = builder.Build();
await app.Services.MigrateDatabaseAsync();
app.UseUi();
await app.RunAsync();
