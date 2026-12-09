namespace ProMoq.Web.Documents;

/// <summary>Upload and processing settings, bound from the <c>Documents</c> section. Defaults suit production.</summary>
public sealed class DocumentOptions
{
    public const string SectionName = "Documents";

    /// <summary>Extension of the temp files uploads are streamed to. Startup deletes leftovers with it.</summary>
    public const string TempFileExtension = ".upload";

    /// <summary>Largest accepted upload; defaults to <see cref="UploadLimits.MaxBytes"/>.</summary>
    public long MaxUploadBytes { get; set; } = UploadLimits.MaxBytes;

    /// <summary>Most pages a PDF may have; defaults to <see cref="UploadLimits.MaxPages"/>.</summary>
    public int MaxPages { get; set; } = UploadLimits.MaxPages;

    /// <summary>
    /// Pages extracted, embedded and saved together. Bounds memory (a dense textbook page gives about 8 passages)
    /// and sets how often progress is saved.
    /// </summary>
    public int PagesPerBatch { get; set; } = 50;

    /// <summary>Where uploads wait for processing. Only this app's temp files should live here.</summary>
    public string UploadDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "promoq-uploads");
}
