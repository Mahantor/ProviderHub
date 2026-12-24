namespace ProviderHub.Core.Application.Abstractions.Security;

public sealed record LegacySecretMigrationResult
{
    public int MigratedKeys { get; init; }
    public int MigratedProxies { get; init; }
    public int Skipped { get; init; }
    public int Failed { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public int TotalMigrated => MigratedKeys + MigratedProxies;
}

/// <summary>
/// Moves secrets stored in OS-bound backends (DPAPI / Credential Manager) to
/// portable plaintext files, so copying the whole data folder to another
/// Windows machine keeps every key readable without re-entering secrets.
/// Runs at startup and after Settings save, only when the default backend is
/// Disabled. Never deletes a source blob until its portable copy is persisted.
/// </summary>
public interface ILegacySecretMigrator
{
    Task<LegacySecretMigrationResult> MigrateToPlaintextAsync(CancellationToken ct = default);
}
