using Microsoft.FluentUI.AspNetCore.Components;
using ProMoq.Web.Ai;
using ProMoq.Web.Components;
using ProMoq.Web.Data;
using ProMoq.Web.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddFluentUIComponents();

builder.Services.AddAppErrorHandling();
builder.Services.AddAiProviders(builder.Configuration);
builder.Services.AddAppDatabase();
builder.Services.AddAppHealthChecks();

var app = builder.Build();

// Startup order: validate config, then migrate, then serve.
app.ValidateAiConfiguration();
await app.MigrateDatabaseAsync(app.Lifetime.ApplicationStopping);

app.UseAppErrorHandling();
app.UseAntiforgery();

app.MapAppHealthChecks();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

await app.RunAsync();
