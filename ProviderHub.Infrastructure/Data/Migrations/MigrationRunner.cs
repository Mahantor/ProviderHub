using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace ProviderHub.Infrastructure.Data.Migrations;

public interface IMigrationRunner
{
    Task<int> GetCurrentVersionAsync(SqliteConnection conn, CancellationToken ct = default);
    Task MigrateToLatestAsync(CancellationToken ct = default);
    Task ApplyMigrationAsync(SqliteConnection conn, IMigration migration, CancellationToken ct = default);
}

public sealed class MigrationRunner : IMigrationRunner
{
    private readonly ISqliteConnectionFactory _factory;
    private readonly IReadOnlyList<IMigration> _migrations;
    private readonly ILogger<MigrationRunner> _log;

    public MigrationRunner(ISqliteConnectionFactory factory, IEnumerable<IMigration> migrations, ILogger<MigrationRunner> log)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _migrations = (migrations ?? throw new ArgumentNullException(nameof(migrations)))
            .OrderBy(m => m.Version).ToList();
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public static IReadOnlyList<IMigration> DiscoverFromAssembly(Assembly assembly)
    {
        List<IMigration> list = new();
        foreach (Type t in assembly.GetTypes())
        {
            if (t.IsClass && !t.IsAbstract && t.IsAssignableTo(typeof(IMigration))
                && Activator.CreateInstance(t) is IMigration m)
                list.Add(m);
        }
        return list.OrderBy(m => m.Version).ToList();
    }

    public async Task<int> GetCurrentVersionAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conn);
        EnsureSchemaVersionTable(conn);
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaVersion;";
        object? res = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return res == null || res is DBNull ? 0 : Convert.ToInt32(res);
    }

    public async Task MigrateToLatestAsync(CancellationToken ct = default)
    {
        await _factory.EnsureCreatedAsync(ct).ConfigureAwait(false);
        using SqliteConnection conn = _factory.Create();
        try
        {
            EnsureSchemaVersionTable(conn);
            int current = await GetCurrentVersionAsync(conn, ct).ConfigureAwait(false);
            _log.LogInformation("Current schema version: {Current}. Latest: {Latest}",
                current, _migrations.Count > 0 ? _migrations[^1].Version : 0);

            using SqliteTransaction tx = conn.BeginTransaction();
            try
            {
                foreach (IMigration m in _migrations.Where(m => m.Version > current))
                {
                    _log.LogInformation("Applying migration V{Version:000} — {Desc}", m.Version, m.Description);
                    await m.ApplyAsync(conn, ct).ConfigureAwait(false);
                    await RecordVersionAsync(conn, m.Version, m.Description, ct).ConfigureAwait(false);
                }
                tx.Commit();
                _log.LogInformation("All migrations applied successfully.");
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
        finally
        {
            if (_factory is SqliteConnectionFactory scf) scf.Return(conn);
        }
    }

    public async Task ApplyMigrationAsync(SqliteConnection conn, IMigration migration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(migration);
        EnsureSchemaVersionTable(conn);
        await migration.ApplyAsync(conn, ct).ConfigureAwait(false);
        await RecordVersionAsync(conn, migration.Version, migration.Description, ct).ConfigureAwait(false);
    }

    private static void EnsureSchemaVersionTable(SqliteConnection conn)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS SchemaVersion (
                Version INTEGER NOT NULL PRIMARY KEY,
                AppliedAt TEXT NOT NULL,
                Description TEXT NOT NULL
            );";
        cmd.ExecuteNonQuery();
    }

    private static async Task RecordVersionAsync(SqliteConnection conn, int version, string desc, CancellationToken ct)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO SchemaVersion(Version, AppliedAt, Description) VALUES ($v, $t, $d);";
        cmd.Parameters.AddWithValue("$v", version);
        cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$d", desc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
