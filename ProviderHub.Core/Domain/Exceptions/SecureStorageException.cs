namespace ProviderHub.Core.Domain.Exceptions;

public class SecureStorageException : Exception
{
    public string BackendName { get; }
    public string Operation { get; }

    public SecureStorageException(string backendName, string operation, string message, Exception? inner = null)
        : base($"Secure storage [{backendName}] failed during {operation}: {message}", inner)
    {
        BackendName = backendName;
        Operation = operation;
    }
}
