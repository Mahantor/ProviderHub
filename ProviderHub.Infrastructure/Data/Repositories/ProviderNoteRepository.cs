using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class ProviderNoteRepository : IProviderNoteRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public ProviderNoteRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<ProviderNote?> GetByProviderAsync(Guid providerId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProviderNotes WHERE ProviderId = $pid LIMIT 1;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<ProviderNote?> UpsertAsync(Guid providerId, string rtfContent, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        ProviderNote? existing = null;
        using (SqliteCommand sel = conn.CreateCommand())
        {
            sel.CommandText = "SELECT * FROM ProviderNotes WHERE ProviderId = $pid LIMIT 1;";
            sel.Parameters.AddWithValue("$pid", providerId.ToString("N"));
            await using SqliteDataReader r = await sel.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await r.ReadAsync(ct).ConfigureAwait(false)) existing = Map(r);
        }
        if (existing == null)
        {
            ProviderNote note = ProviderNote.Create(providerId, rtfContent ?? string.Empty);
            using SqliteCommand ins = conn.CreateCommand();
            ins.CommandText = "INSERT INTO ProviderNotes (Id,ProviderId,RtfContent,CreatedAt,UpdatedAt) VALUES ($Id,$ProviderId,$Rtf,$CreatedAt,$UpdatedAt);";
            ins.Parameters.AddWithValue("$Id", note.Id.ToString("N"));
            ins.Parameters.AddWithValue("$ProviderId", providerId.ToString("N"));
            ins.Parameters.AddWithValue("$Rtf", note.RtfContent);
            ins.Parameters.AddWithValue("$CreatedAt", note.CreatedAt.ToDb());
            ins.Parameters.AddWithValue("$UpdatedAt", note.UpdatedAt.ToDb());
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return note;
        }
        existing.UpdateContent(rtfContent ?? string.Empty);
        using SqliteCommand upd = conn.CreateCommand();
        upd.CommandText = "UPDATE ProviderNotes SET RtfContent=$Rtf,UpdatedAt=$UpdatedAt WHERE Id=$Id;";
        upd.Parameters.AddWithValue("$Rtf", existing.RtfContent);
        upd.Parameters.AddWithValue("$UpdatedAt", existing.UpdatedAt.ToDb());
        upd.Parameters.AddWithValue("$Id", existing.Id.ToString("N"));
        await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return existing;
    }

    public async Task DeleteByProviderAsync(Guid providerId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ProviderNotes WHERE ProviderId = $pid;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    internal static ProviderNote Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        Guid providerId = ReadGuid(r["ProviderId"]);
        string rtf = ReadString(r["RtfContent"]) ?? string.Empty;
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);
        ProviderNote n = (ProviderNote)Activator.CreateInstance(typeof(ProviderNote), true)!;
        typeof(ProviderNote).GetProperty(nameof(ProviderNote.Id))!.SetValue(n, id);
        typeof(ProviderNote).GetProperty(nameof(ProviderNote.ProviderId))!.SetValue(n, providerId);
        typeof(ProviderNote).GetProperty(nameof(ProviderNote.RtfContent))!.SetValue(n, rtf);
        typeof(ProviderNote).GetProperty(nameof(ProviderNote.CreatedAt))!.SetValue(n, createdAt);
        typeof(ProviderNote).GetProperty(nameof(ProviderNote.UpdatedAt))!.SetValue(n, updatedAt);
        return n;
    }
}
