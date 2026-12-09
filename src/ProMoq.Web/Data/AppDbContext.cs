using Microsoft.EntityFrameworkCore;

namespace ProMoq.Web.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Passage> Passages => Set<Passage>();

    public DbSet<Mock> Mocks => Set<Mock>();

    public DbSet<MockQuestion> MockQuestions => Set<MockQuestion>();

    public DbSet<MockQuestionSource> MockQuestionSources => Set<MockQuestionSource>();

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
            passage.Property(p => p.EmbeddingModel).HasMaxLength(Ai.EmbeddingOptions.ModelKeyMaxLength);
            passage.HasIndex(p => new { p.DocumentId, p.PageNumber, p.Position }).IsUnique();
            passage.HasOne(p => p.Document)
                .WithMany(d => d.Passages)
                .HasForeignKey(p => p.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Mock>(mock =>
        {
            mock.Property(m => m.Status).HasConversion<string>().HasMaxLength(20);
            mock.Property(m => m.FailureReason).HasMaxLength(Mock.FailureReasonMaxLength);
        });

        modelBuilder.Entity<MockQuestion>(question =>
        {
            question.HasIndex(q => new { q.MockId, q.Number }).IsUnique();
            question.HasOne(q => q.Mock)
                .WithMany(m => m.Questions)
                .HasForeignKey(q => q.MockId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // No foreign key to Passages on purpose (see MockQuestionSource): a missing passage shows "source removed".
        modelBuilder.Entity<MockQuestionSource>(source =>
        {
            source.HasKey(s => new { s.MockQuestionId, s.PassageId });
            source.HasIndex(s => s.PassageId);
            source.HasOne<MockQuestion>()
                .WithMany(q => q.Sources)
                .HasForeignKey(s => s.MockQuestionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
