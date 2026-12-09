using System.Text;
using FluentAssertions;
using ProMoq.Tests.Shared;
using ProMoq.Web.Documents;

namespace ProMoq.UnitTests;

[Trait("Story", "S2.1.2 AC1 AC2")]
public sealed class UploadReceiverTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("promoq-receiver-").FullName;

    private string Target => Path.Combine(_directory, "upload" + DocumentOptions.TempFileExtension);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task A_pdf_is_saved_byte_for_byte()
    {
        var pdf = TestPdfs.WithPages("Hello.");

        var check = await UploadReceiver.SaveAsync(new AsyncOnlyStream(pdf), Target, 1_000_000, CancellationToken.None);

        check.Should().Be(UploadCheck.Accepted);
        (await File.ReadAllBytesAsync(Target)).Should().Equal(pdf);
    }

    [Theory]
    [InlineData("MZ this is a program")]
    [InlineData("<html><script>alert(1)</script>")]
    [InlineData(" %PDF-1.7 leading space")]
    [InlineData("%PDF")]
    [InlineData("")]
    public async Task Content_not_starting_with_the_pdf_header_is_rejected(string content)
    {
        var check = await Save(Encoding.ASCII.GetBytes(content));

        check.Should().Be(UploadCheck.NotPdf);
        File.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task A_header_split_across_reads_is_still_recognised()
    {
        var check = await UploadReceiver.SaveAsync(
            new AsyncOnlyStream(Encoding.ASCII.GetBytes("%PDF-1.7 rest"), maxReadSize: 1), Target, 100, CancellationToken.None);

        check.Should().Be(UploadCheck.Accepted);
    }

    [Fact]
    public async Task A_file_exactly_at_the_limit_is_accepted()
    {
        var check = await Save(PdfOfLength(1000), maxBytes: 1000);

        check.Should().Be(UploadCheck.Accepted);
        new FileInfo(Target).Length.Should().Be(1000);
    }

    [Fact]
    public async Task One_byte_over_the_limit_is_rejected_and_nothing_is_kept()
    {
        var check = await Save(PdfOfLength(1001), maxBytes: 1000);

        check.Should().Be(UploadCheck.TooLarge);
        File.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task Size_is_counted_while_streaming_so_an_endless_upload_stops()
    {
        // No length to trust: the stream never ends. Reading must stop soon after the limit.
        var endless = new AsyncOnlyStream(Encoding.ASCII.GetBytes("%PDF-1.7\n"), endless: true);

        var check = await UploadReceiver.SaveAsync(endless, Target, 1_000_000, CancellationToken.None);

        check.Should().Be(UploadCheck.TooLarge);
        endless.BytesRead.Should().BeLessThan(1_000_000 + 100_000);
        File.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task A_broken_upload_stream_is_rejected_and_nothing_is_kept()
    {
        var broken = new AsyncOnlyStream(PdfOfLength(500), failAfterContent: new IOException("connection reset"));

        var check = await UploadReceiver.SaveAsync(broken, Target, 1_000_000, CancellationToken.None);

        check.Should().Be(UploadCheck.Unreadable);
        File.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public async Task Cancelling_propagates_and_removes_the_partial_file()
    {
        using var cancellation = new CancellationTokenSource();
        var stream = new CancellingStream(PdfOfLength(500), cancellation);

        var act = () => UploadReceiver.SaveAsync(stream, Target, 1_000_000, cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        File.Exists(Target).Should().BeFalse();
    }

    [Fact]
    public void The_default_limits_are_the_contract_limits()
    {
        var options = new DocumentOptions();

        options.MaxUploadBytes.Should().Be(UploadLimits.MaxBytes).And.Be(300L * 1024 * 1024);
        options.MaxPages.Should().Be(UploadLimits.MaxPages).And.Be(5_000);
        DocumentMessages.TooLarge(options.MaxUploadBytes).Should().Be("Over the 300 MB size limit.");
        DocumentMessages.TooManyPages(6_120, options.MaxPages).Should()
            .Be("Over the 5,000-page limit (this PDF has 6,120 pages).");
    }

    private Task<UploadCheck> Save(byte[] content, long maxBytes = 1_000_000) =>
        UploadReceiver.SaveAsync(new AsyncOnlyStream(content), Target, maxBytes, CancellationToken.None);

    private static byte[] PdfOfLength(int length)
    {
        var bytes = new byte[length];
        "%PDF-1.7\n"u8.CopyTo(bytes);
        return bytes;
    }

    /// <summary>Serves its content, then cancels the token on the next read.</summary>
    private sealed class CancellingStream(byte[] content, CancellationTokenSource cancellation) : Stream
    {
        private readonly AsyncOnlyStream _inner = new(content);
        private bool _served;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_served)
            {
                await cancellation.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }

            _served = true;
            return await _inner.ReadAsync(buffer, cancellationToken);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
