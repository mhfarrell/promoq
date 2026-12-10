using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ProMoq.Web.Mocks;

namespace ProMoq.E2ETests;

/// <summary>
/// The real app on Kestrel (a real port, which the browser needs), on its own database in the shared container, with
/// both AI providers on Fake and a seeded <see cref="IRandomSource"/>. Uploads go to a temp directory of its own.
/// </summary>
public sealed class E2EAppFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public E2EAppFactory(string database)
    {
        _connectionString = E2EDatabase.ConnectionString(database);
        UseKestrel(0); // .NET 10: a real Kestrel server on a free loopback port instead of TestServer.
    }

    public string UploadDirectory { get; } = Directory.CreateTempSubdirectory("promoq-e2e-uploads-").FullName;

    /// <summary>The address Kestrel bound, such as <c>http://127.0.0.1:51234</c>. Valid after <see cref="Start"/>.</summary>
    public Uri BaseAddress { get; private set; } = default!;

    /// <summary>Starts the host (which applies migrations) and reads back the bound address.</summary>
    public void Start()
    {
        StartServer();
        var addresses = Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses;
        BaseAddress = new Uri(addresses.First());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _connectionString);
        builder.UseSetting("Llm:Provider", "Fake");
        builder.UseSetting("Embedding:Provider", "Fake");
        builder.UseSetting("Documents:UploadDirectory", UploadDirectory);
        builder.ConfigureTestServices(services => services.AddSingleton<IRandomSource>(new SeededRandomSource()));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        try
        {
            Directory.Delete(UploadDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: it's under the system temp directory.
        }
    }

    /// <summary>A new <c>Random(7)</c> per mock, so seed picks and option orders repeat run to run.</summary>
    private sealed class SeededRandomSource : IRandomSource
    {
        public Random Create() => new(7);
    }
}
