using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;
using ProviderHub.Infrastructure.Data.Repositories;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data;

public sealed class UnitOfWork : IUnitOfWork
{
    private readonly ISqliteConnectionFactory _factory;
    private SqliteConnection? _ambientConn;
    private SqliteTransaction? _ambientTx;
    private bool _disposed;

    public IProviderRepository Providers { get; }
    public IApiKeyRepository ApiKeys { get; }
    public IProviderModelRepository Models { get; }
    public IProviderBaseUrlRepository BaseUrls { get; }
    public IProviderNoteRepository Notes { get; }
    public IProxyRepository Proxies { get; }
    public ICloudflareWorkerRepository CloudflareWorkers { get; }
    public IProxyPoolRepository ProxyPools { get; }
    public ITestHistoryRepository TestHistory { get; }
    public AppSettings Settings => _cachedSettings ?? AppSettings.Default();

    private AppSettings? _cachedSettings;

    public UnitOfWork(ISqliteConnectionFactory factory)
    {
        _factory = Guard.NotNull(factory, nameof(factory));
        Providers = new ProviderRepository(factory);
        ApiKeys = new ApiKeyRepository(factory);
        Models = new ProviderModelRepository(factory);
        BaseUrls = new ProviderBaseUrlRepository(factory);
        Notes = new ProviderNoteRepository(factory);
        Proxies = new ProxyRepository(factory);
        CloudflareWorkers = new CloudflareWorkerRepository(factory);
        ProxyPools = new ProxyPoolRepository(factory);
        TestHistory = new TestHistoryRepository(factory);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        CheckDisposed();
        if (_ambientTx != null && _ambientConn != null)
        {
            return 0;
        }
        return 0;
    }

    public async Task BeginTransactionAsync(CancellationToken ct = default)
    {
        CheckDisposed();
        if (_ambientTx != null)
            throw new InvalidOperationException("A transaction is already active on this unit of work.");
        _ambientConn = _factory.Create();
        _ambientTx = _ambientConn.BeginTransaction();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task CommitTransactionAsync(CancellationToken ct = default)
    {
        CheckDisposed();
        if (_ambientTx == null || _ambientConn == null)
            throw new InvalidOperationException("No active transaction to commit.");
        try
        {
            await _ambientTx.CommitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            CleanupTransaction();
        }
    }

    public async Task RollbackTransactionAsync(CancellationToken ct = default)
    {
        CheckDisposed();
        if (_ambientTx == null || _ambientConn == null)
            throw new InvalidOperationException("No active transaction to rollback.");
        try
        {
            await _ambientTx.RollbackAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            CleanupTransaction();
        }
    }

    public async Task<AppSettings> LoadOrCreateSettingsAsync(CancellationToken ct = default)
    {
        CheckDisposed();
        // Cached settings: the row changes rarely and only via SaveSettingsAsync
        // (which invalidates the cache). Avoids a DB round-trip per resolution.
        if (_cachedSettings != null) return _cachedSettings;
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM AppSettings WHERE Id = 1 LIMIT 1;";
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        AppSettings settings;
        if (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            settings = MapSettings(r);
        }
        else
        {
            settings = AppSettings.Default();
            await SaveSettingsInternalAsync(conn, settings, ct).ConfigureAwait(false);
        }
        _cachedSettings = settings;
        return settings;
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        Guard.NotNull(settings, nameof(settings));
        CheckDisposed();
        await using SqliteConnection conn = _factory.Create();
        await SaveSettingsInternalAsync(conn, settings, ct).ConfigureAwait(false);
        _cachedSettings = settings;
    }

    private static async Task SaveSettingsInternalAsync(SqliteConnection conn, AppSettings settings, CancellationToken ct)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AppSettings (Id,ActiveProxyScope,ActiveGlobalProxyId,ActiveDefaultProxyPoolId,ThemeMode,WindowWidth,WindowHeight,TestTimeoutSeconds,MaxParallelTests,DefaultStorageBackend,AutoLockSeconds)
            VALUES (1,$ActiveProxyScope,$ActiveGlobalProxyId,$ActiveDefaultProxyPoolId,$ThemeMode,$WindowWidth,$WindowHeight,$TestTimeoutSeconds,$MaxParallelTests,$DefaultStorageBackend,$AutoLockSeconds)
            ON CONFLICT(Id) DO UPDATE SET
                ActiveProxyScope=excluded.ActiveProxyScope,
                ActiveGlobalProxyId=excluded.ActiveGlobalProxyId,
                ActiveDefaultProxyPoolId=excluded.ActiveDefaultProxyPoolId,
                ThemeMode=excluded.ThemeMode,
                WindowWidth=excluded.WindowWidth,
                WindowHeight=excluded.WindowHeight,
                TestTimeoutSeconds=excluded.TestTimeoutSeconds,
                MaxParallelTests=excluded.MaxParallelTests,
                DefaultStorageBackend=excluded.DefaultStorageBackend,
                AutoLockSeconds=excluded.AutoLockSeconds;
            """;
        cmd.Parameters.AddWithValue("$ActiveProxyScope", (int)settings.ActiveProxyScope);
        cmd.Parameters.AddWithValue("$ActiveGlobalProxyId", settings.ActiveGlobalProxyId.HasValue ? settings.ActiveGlobalProxyId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$ActiveDefaultProxyPoolId", settings.ActiveDefaultProxyPoolId.HasValue ? settings.ActiveDefaultProxyPoolId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$ThemeMode", (int)settings.ThemeMode);
        cmd.Parameters.AddWithValue("$WindowWidth", settings.WindowWidth);
        cmd.Parameters.AddWithValue("$WindowHeight", settings.WindowHeight);
        cmd.Parameters.AddWithValue("$TestTimeoutSeconds", settings.TestTimeoutSeconds);
        cmd.Parameters.AddWithValue("$MaxParallelTests", settings.MaxParallelTests);
        cmd.Parameters.AddWithValue("$DefaultStorageBackend", (int)settings.DefaultStorageBackend);
        cmd.Parameters.AddWithValue("$AutoLockSeconds", settings.AutoLockSeconds);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static AppSettings MapSettings(SqliteDataReader r)
    {
        ProxyScope activeProxyScope = ReadEnum<ProxyScope>(r["ActiveProxyScope"]);
        Guid? activeGlobalProxyId = ReadGuidOrNull(r["ActiveGlobalProxyId"]);
        Guid? activeDefaultProxyPoolId = ReadGuidOrNull(r["ActiveDefaultProxyPoolId"]);
        ThemeMode themeMode = ReadEnum<ThemeMode>(r["ThemeMode"]);
        double windowWidth = Convert.ToDouble(r["WindowWidth"]);
        double windowHeight = Convert.ToDouble(r["WindowHeight"]);
        int testTimeoutSeconds = ReadInt(r["TestTimeoutSeconds"]);
        int maxParallelTests = ReadInt(r["MaxParallelTests"]);
        SecureStorageBackend defaultStorageBackend = ReadEnum<SecureStorageBackend>(r["DefaultStorageBackend"]);
        int autoLockSeconds = ReadInt(r["AutoLockSeconds"]);
        AppSettings s = (AppSettings)Activator.CreateInstance(typeof(AppSettings), true)!;
        typeof(AppSettings).GetProperty(nameof(AppSettings.ActiveProxyScope))!.SetValue(s, activeProxyScope);
        typeof(AppSettings).GetProperty(nameof(AppSettings.ActiveGlobalProxyId))!.SetValue(s, activeGlobalProxyId);
        typeof(AppSettings).GetProperty(nameof(AppSettings.ActiveDefaultProxyPoolId))!.SetValue(s, activeDefaultProxyPoolId);
        typeof(AppSettings).GetProperty(nameof(AppSettings.ThemeMode))!.SetValue(s, themeMode);
        typeof(AppSettings).GetProperty(nameof(AppSettings.WindowWidth))!.SetValue(s, windowWidth);
        typeof(AppSettings).GetProperty(nameof(AppSettings.WindowHeight))!.SetValue(s, windowHeight);
        typeof(AppSettings).GetProperty(nameof(AppSettings.TestTimeoutSeconds))!.SetValue(s, testTimeoutSeconds);
        typeof(AppSettings).GetProperty(nameof(AppSettings.MaxParallelTests))!.SetValue(s, maxParallelTests);
        typeof(AppSettings).GetProperty(nameof(AppSettings.DefaultStorageBackend))!.SetValue(s, defaultStorageBackend);
        typeof(AppSettings).GetProperty(nameof(AppSettings.AutoLockSeconds))!.SetValue(s, autoLockSeconds);
        return s;
    }

    private void CleanupTransaction()
    {
        try { _ambientTx?.Dispose(); } finally { _ambientTx = null; }
        try { _ambientConn?.Dispose(); } finally { _ambientConn = null; }
    }

    private void CheckDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        CleanupTransaction();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    ~UnitOfWork() => Dispose();
}
