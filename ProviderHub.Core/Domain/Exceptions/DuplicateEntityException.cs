namespace ProviderHub.Core.Domain.Exceptions;

public class DuplicateEntityException : Exception
{
    public string EntityName { get; }
    public string DuplicateKey { get; }

    public DuplicateEntityException(string entityName, string duplicateKey, string? message = null)
        : base(message ?? $"Duplicate {entityName} detected for key: {duplicateKey}")
    {
        EntityName = entityName;
        DuplicateKey = duplicateKey;
    }
}
