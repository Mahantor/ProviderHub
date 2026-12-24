using Microsoft.Data.Sqlite;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Data;

public interface ISqliteConnectionFactory
{
    string DatabasePath { get; }
    SqliteConnection Create();
    SqliteConnection CreateMemory();
    Task EnsureCreatedAsync(CancellationToken ct = default);
}

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory, IDisposable
{
    // NOTE: no hand-rolled pool — Microsoft.Data.Sqlite already pools connections
    // (Pooling=true below). The old bag recycled OPEN connections and re-Opened them,
    // which throws on an already-open connection.
    private readonly string _dataSource;
    private bool _created;
    private bool _disposed;

    public string DatabasePath => _dataSource;

    public SqliteConnectionFactory(string? customDatabasePath = null)
    {
        // Default data root: %APPDATA%\Fluent\ProviderHub (never hardcoded).
        string baseDir = customDatabasePath ?? Constants.GetDataRoot();
        Directory.CreateDirectory(baseDir);
        _dataSource = Path.Combine(baseDir, Constants.DatabaseFileName);
    }

    public SqliteConnection Create()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SqliteConnection c = new(BuildConnectionString(_dataSource));
        c.Open();
        ApplyPragmas(c);
        return c;
    }

    public SqliteConnection CreateMemory()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SqliteConnection c = new("Data Source=:memory:");
        c.Open();
        ApplyPragmas(c);
        return c;
    }

    public async Task EnsureCreatedAsync(CancellationToken ct = default)
    {
        if (_created) return;
        ObjectDisposedException.ThrowIf(_disposed, this);
        string dir = Path.GetDirectoryName(_dataSource)!;
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await using SqliteConnection conn = new(BuildConnectionString(_dataSource));
        await conn.OpenAsync(ct).ConfigureAwait(false);
        ApplyPragmas(conn);
        _created = true;
    }

    public void Return(SqliteConnection conn)
    {
        // Kept for API compatibility — pooling is handled by the driver.
        // Dispose immediately so callers can't leak or double-use it.
        try { conn?.Dispose(); } catch { }
    }

    private static void ApplyPragmas(SqliteConnection conn)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            PRAGMA cache_size=-20000;
            PRAGMA foreign_keys=ON;
            PRAGMA temp_store=MEMORY;
            PRAGMA page_size=4096;
            PRAGMA auto_vacuum=FULL;
            """;
        cmd.ExecuteNonQuery();
    }

    private static string BuildConnectionString(string dataSource)
    {
        SqliteConnectionStringBuilder sb = new()
        {
            DataSource = dataSource,
            Mode = SqliteOpenMode.ReadWriteCreate,
            // NOTE: Private cache (NOT Shared). Shared cache + WAL serves
            // STALE snapshots to readers on pooled connections: a key tested
            // Success would still read back as untested (ok=0 on the card
            // right after a successful test). Private cache always sees the
            // latest commit. Pooling stays on — it reuses closed connections
            // safely without the shared-cache staleness.
            Cache = SqliteCacheMode.Private,
            Pooling = true,
            DefaultTimeout = 30,
            ForeignKeys = true,
            RecursiveTriggers = true
        };
        return sb.ToString();
    }

    public void Dispose()
    {
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
