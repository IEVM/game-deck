using GameDeck.Core;
using GameDeck.Infrastructure;
using GameDeck.Ui;

var builder = WebApplication.CreateBuilder(args);

// Lifetime mistakes, such as a singleton holding on to a scoped service, fail at
// start in every environment, not only in Development.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

builder.Services
    .AddCore()
    .AddInfrastructure()
    .AddUi();

var app = builder.Build();
app.UseUi();
await app.RunAsync();
