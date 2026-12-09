using Microsoft.EntityFrameworkCore;

namespace ProMoq.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Passage> Passages => Set<Passage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<Document>(document =>
        {
            document.Property(d => d.Name).HasMaxLength(Document.NameMaxLength);
            document.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
            document.Property(d => d.FailureReason).HasMaxLength(Document.FailureReasonMaxLength);
        });

        modelBuilder.Entity<Passage>(passage =>
        {
            passage.Property(p => p.Embedding).HasColumnType(PassageModel.EmbeddingColumnType);
            passage.HasIndex(p => new { p.DocumentId, p.PageNumber, p.Position }).IsUnique();
            passage.HasOne(p => p.Document)
                .WithMany(d => d.Passages)
                .HasForeignKey(p => p.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
