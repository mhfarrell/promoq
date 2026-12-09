namespace ProMoq.Web.Data;

/// <summary>An uploaded study PDF. Documents are never deleted (backlog D4).</summary>
public class Document
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public DocumentStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<Passage> Passages { get; set; } = [];
}

public enum DocumentStatus
{
    Pending,
    Processing,
    Ready,
    Failed,
}
