using GameDeck.Core;
using GameDeck.Persistence;
using GameDeck.Playground.Accounts;
using GameDeck.Playground.Components;
using GameDeck.Playground.Servers;
using GameDeck.Playground.Updates;
using GameDeck.Playground.Usage;
using GameDeck.Simulation;
using GameDeck.Ui;
using MudBlazor;

var builder = WebApplication.CreateBuilder(args);

// Same validation as the production host, so the playground catches the same mistakes.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// A fresh database in memory on every start: a restart is also a reset.
var database = new InMemoryDatabase();
builder.Services.AddSingleton(database);

builder.Services
    .AddCore()
    .AddPersistence(database.ConnectionString)
    .AddSimulation()
    .AddUi(options =>
    {
        options.EnvironmentBanner = "Playground: every server here is simulated. Nothing real is touched.";
        options.EnvironmentBannerContent = typeof(ViewAsSwitch);
        options.SignInHint = SampleAccounts.Hint;

        // Pages that only the playground has, such as the style guide.
        options.AdditionalPageAssemblies.Add(typeof(Program).Assembly);
        options.AdditionalNavigation.Add(new NavigationLink("Style guide", "styleguide", Icons.Material.Outlined.Palette));
    });
builder.Services.AddHostedService<RehearsedUpdates>();

var app = builder.Build();
await app.Services.MigrateDatabaseAsync();
await SampleAccounts.CreateAsync(app.Services);
await SampleServers.CreateAsync(app.Services);
await SampleHistory.CreateAsync(app.Services);

app.UseAutomaticSignIn();
app.UseUi();
app.MapViewAs();
await app.RunAsync();
