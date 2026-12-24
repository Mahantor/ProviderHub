using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

public interface IMigration
{
    int Version { get; }
    string Description { get; }
    Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default);
}
