namespace ProviderHub.Core.Domain.Entities;

public class ProviderNote
{
    public Guid Id { get; private set; }
    public Guid ProviderId { get; private set; }
    public string RtfContent { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private ProviderNote() { }

    private ProviderNote(Guid id, Guid providerId, string rtfContent, DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        Id = id;
        ProviderId = providerId;
        RtfContent = rtfContent;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public static ProviderNote Create(Guid providerId, string rtfContent)
    {
        return new ProviderNote(Guid.NewGuid(), providerId, rtfContent ?? string.Empty,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public void UpdateContent(string rtfContent)
    {
        RtfContent = rtfContent ?? string.Empty;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
