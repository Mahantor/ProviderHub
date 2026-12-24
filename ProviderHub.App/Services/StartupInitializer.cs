using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Infrastructure.Data.Migrations;

namespace ProviderHub.App.Services;

public interface IStartupInitializer
{
    Task InitializeAsync(CancellationToken ct = default);
}

/// <summary>
/// Runs database migrations and loads settings once, before the main window appears.
/// </summary>
    public sealed class StartupInitializer : IStartupInitializer
{
    private readonly IMigrationRunner _migrations;
    private readonly IUnitOfWork _uow;
    private readonly IServiceProvider _services;
    private readonly ILogger<StartupInitializer> _log;

    public StartupInitializer(IMigrationRunner migrations, IUnitOfWork uow, IServiceProvider services, ILogger<StartupInitializer> log)
    {
        _migrations = migrations ?? throw new ArgumentNullException(nameof(migrations));
        _uow = uow ?? throw new ArgumentNullException(nameof(uow));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        // Migrations always run (fast no-op when already at latest — the
        // schema version table makes this cheap and safe).
        _log.LogInformation("Applying database migrations…");
        await _migrations.MigrateToLatestAsync(ct).ConfigureAwait(false);

        _log.LogInformation("Loading application settings…");
        Core.Domain.Entities.AppSettings settings = await _uow.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);

        // Fast path: skip the expensive secret scan + txt snapshot when the
        // marker shows a previous run already completed them and the DB has
        // not changed since.
        if (IsAlreadyInitialized())
        {
            _log.LogDebug("Startup already initialized — skipping secret scan and txt snapshot.");
            _log.LogInformation("Startup initialization complete.");
            return;
        }

        // When the default backend is Disabled, move any pre-existing OS-bound
        // secrets (DPAPI / Credential Manager) to portable plaintext so the
        // data folder stays machine-portable across restarts — then (re)write
        // the per-provider txt snapshot files (providers/*.txt).
        if (settings.DefaultStorageBackend == SecureStorageBackend.Disabled)
        {
            try
            {
                using IServiceScope scope = _services.CreateScope();
                ILegacySecretMigrator migrator = scope.ServiceProvider.GetRequiredService<ILegacySecretMigrator>();
                LegacySecretMigrationResult result = await migrator.MigrateToPlaintextAsync(ct).ConfigureAwait(false);
                if (result.TotalMigrated > 0 || result.Failed > 0)
                    _log.LogInformation("Startup secret migration: {Migrated} migrated, {Failed} failed.",
                        result.TotalMigrated, result.Failed);
                IProviderTxtStore txtStore = scope.ServiceProvider.GetRequiredService<IProviderTxtStore>();
                // Load first (external edits / copied-in txt files rehydrate the DB),
                // then snapshot so every provider has a fresh file.
                int loaded = await txtStore.LoadAllAsync(ct).ConfigureAwait(false);
                if (loaded > 0)
                    _log.LogInformation("Provider txt load: {Keys} key(s) imported from disk.", loaded);
                int files = await txtStore.WriteAllAsync(ct).ConfigureAwait(false);
                _log.LogInformation("Provider txt snapshot: {Files} file(s) written.", files);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Startup secret migration failed — continuing with stored backends.");
            }
        }

        _log.LogInformation("Startup initialization complete.");
        try { await MarkInitializedAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) { _log.LogWarning(ex, "Could not persist startup marker."); }
    }

    private static bool IsAlreadyInitialized()
    {
        try
        {
            string root = ProviderHub.Core.Shared.Constants.GetDataRoot();
            string marker = Path.Combine(root, ".startup-initialized");
            if (!File.Exists(marker)) return false;
            DateTime lastWrite = File.GetLastWriteTimeUtc(marker);
            string dbPath = Path.Combine(root, ProviderHub.Core.Shared.Constants.DatabaseFileName);
            if (!File.Exists(dbPath)) return false;
            // Re-run the full scan if the DB changed after the marker.
            return File.GetLastWriteTimeUtc(dbPath) <= lastWrite;
        }
        catch { return false; }
    }

    private static async Task MarkInitializedAsync(CancellationToken ct)
    {
        string root = ProviderHub.Core.Shared.Constants.GetDataRoot();
        string marker = Path.Combine(root, ".startup-initialized");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(marker, DateTimeOffset.UtcNow.ToString("O"), ct).ConfigureAwait(false);
    }
}
