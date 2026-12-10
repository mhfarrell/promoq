using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ProMoq.Web.Data;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

/// <summary>S2.3.1 paths that need no database: a failed delete, and cancelling when nothing runs.</summary>
public sealed class DocumentDeleteTests : IDisposable
{
    private readonly string _uploads = Directory.CreateTempSubdirectory("promoq-ut-delete-").FullName;

    private readonly DocumentProcessingService _processing =
        new(new DocumentQueue(), Moq.Mock.Of<IServiceScopeFactory>(), NullLogger<DocumentProcessingService>.Instance);

    [Fact]
    public async Task S231_DbDownReportsFailed()
    {
        var id = Guid.NewGuid();
        var temp = Path.Combine(_uploads, id.ToString("N") + DocumentOptions.TempFileExtension);
        await File.WriteAllBytesAsync(temp, [1]);
        var library = new DocumentLibrary(
            new DownDatabase(),
            new DocumentQueue(),
            _processing,
            Options.Create(new DocumentOptions { UploadDirectory = _uploads }),
            TimeProvider.System,
            NullLogger<DocumentLibrary>.Instance);

        var result = await library.DeleteAsync(id, CancellationToken.None);

        result.Should().Be(DocumentDeleteResult.Failed);
        File.Exists(temp).Should().BeTrue("nothing changes when the delete itself fails");
    }

    [Fact]
    public async Task S231_CancelIdleIsFalse()
    {
        (await _processing.CancelRunAsync(Guid.NewGuid())).Should().BeFalse("no document is being processed");
    }

    public void Dispose()
    {
        _processing.Dispose();
        Directory.Delete(_uploads, recursive: true);
    }

    private sealed class DownDatabase : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => throw new InvalidOperationException("The database is down.");
    }
}
