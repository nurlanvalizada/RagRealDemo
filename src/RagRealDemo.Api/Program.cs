using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using RagRealDemo.Api;
using RagRealDemo.Api.Components;
using RagRealDemo.Core;
using RagRealDemo.Core.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddRag(builder.Configuration);

// The Blazor pages talk to this host's own API over HTTP rather than calling the
// services in-process, so the UI exercises the same contract an external client would.
builder.Services.AddHttpClient("api", (sp, client) =>
{
    var addresses = sp.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
    var baseAddress = addresses?.Addresses.FirstOrDefault() ?? "http://localhost:5000";
    client.BaseAddress = new Uri(baseAddress);
    client.Timeout = TimeSpan.FromMinutes(5);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // The self-signed development certificate is not worth failing the UI over.
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
});

builder.Services.AddScoped<RagApiClient>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Development only: outside it, migrations are applied deliberately, not by a process start.
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<RagDbContext>().Database.MigrateAsync();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapDocumentEndpoints();
app.MapAskEndpoints();
app.MapLearnEndpoints();

app.Run();

/// <summary>Exposed so integration tests can host the application with WebApplicationFactory.</summary>
public partial class Program;
