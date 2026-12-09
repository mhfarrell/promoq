using Microsoft.FluentUI.AspNetCore.Components;
using ProMoq.Web.Ai;
using ProMoq.Web.Components;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;
using ProMoq.Web.Exams;
using ProMoq.Web.Infrastructure;
using ProMoq.Web.Mocks;
using ProMoq.Web.Retrieval;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddFluentUIComponents();

builder.Services.AddAppErrorHandling();
builder.Services.AddAiProviders(builder.Configuration);
builder.Services.AddAppDatabase();
builder.Services.AddDocumentLibrary(builder.Configuration);
builder.Services.AddRetrieval(builder.Configuration);
builder.Services.AddMockGeneration(builder.Configuration);
builder.Services.AddExamSitting();
builder.Services.AddAppHealthChecks();

var app = builder.Build();

// Startup order: validate config, migrate, recover documents and mocks interrupted by the last stop, then serve.
app.ValidateAiConfiguration();
await app.MigrateDatabaseAsync(app.Lifetime.ApplicationStopping);
await app.RecoverInterruptedDocumentsAsync(app.Lifetime.ApplicationStopping);
await app.RecoverInterruptedMocksAsync(app.Lifetime.ApplicationStopping);

app.UseAppErrorHandling();
app.UseAntiforgery();

app.MapAppHealthChecks();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

await app.RunAsync();
