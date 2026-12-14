using GameDeck.Core;
using GameDeck.Simulation;
using GameDeck.Ui;

var builder = WebApplication.CreateBuilder(args);

// Same validation as the production host, so the playground catches the same mistakes.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

builder.Services
    .AddCore()
    .AddSimulation()
    .AddUi(options => options.EnvironmentBanner = "Playground: every server here is simulated. Nothing real is touched.");

var app = builder.Build();
app.UseUi();
await app.RunAsync();
