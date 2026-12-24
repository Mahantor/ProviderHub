using Microsoft.Extensions.Logging;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Services;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using ProviderHub.Infrastructure.ImportExport;

namespace ProviderHub.Infrastructure.Security;

/// <summary>
/// File-backed per-provider text store for the Disabled backend:
/// %APPDATA%\Fluent\ProviderHub\providers\&lt;name&gt;.txt, one file per provider,
/// body written via <see cref="ProviderTxtFormat"/> (name / blank / URL /
/// blank / one key per line). Also used to re-hydrate the database from disk.
/// </summary>
public sealed class ProviderTxtStore(
    IUnitOfWork db,
    ISecretResolver secrets,
    IFingerprintService fingerprints,
    IMultiBackendSecureStorageService storage,
    ILogger<ProviderTxtStore> log) : IProviderTxtStore
{
    private readonly IUnitOfWork _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly ISecretResolver _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    private readonly IFingerprintService _fingerprints = fingerprints ?? throw new ArgumentNullException(nameof(fingerprints));
    private readonly IMultiBackendSecureStorageService _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    private readonly ILogger<ProviderTxtStore> _log = log ?? throw new ArgumentNullException(nameof(log));

    public static string ProvidersDir => Path.Combine(Constants.GetDataRoot(), "providers");

    /// <summary>True when the portable per-provider txt store is active.</summary>
    private async Task<bool> IsDisabledModeAsync(CancellationToken ct)
    {
        try
        {
            AppSettings settings = await _db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);
            return settings.DefaultStorageBackend == ProviderHub.Core.Domain.Enums.SecureStorageBackend.Disabled;
        }
        catch { return false; }
    }

    public async Task<string> WriteProviderFileAsync(Guid providerId, CancellationToken ct = default)
    {
        if (!await IsDisabledModeAsync(ct).ConfigureAwait(false)) return string.Empty;
        Provider? provider = await _db.Providers.GetByIdAsync(providerId, ct: ct).ConfigureAwait(false);
        if (provider == null) return string.Empty;
        IReadOnlyList<ApiKey> keys = await _db.ApiKeys.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);

        List<string> plains = new();
        foreach (ApiKey key in keys)
        {
            ct.ThrowIfCancellationRequested();
            string? plain = await _secrets.RevealApiKeySecretAsync(key, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(plain)) plains.Add(plain.Trim());
        }

        // Manual models for the txt body (IsSynced=false only — same layout as
        // the text export; files stay byte-compatible with keys-only bodies
        // when no manual models exist).
        List<string> manuals = new();
        try
        {
            IReadOnlyList<ProviderModel> models = await _db.Models.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
            manuals = models
                .Where(m => !m.IsSynced && !string.IsNullOrWhiteSpace(m.ModelId))
                .Select(m => m.ModelId.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(m => m, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Manual models unavailable for txt snapshot of {Name}.", provider.DisplayName);
        }

        // New sections: primary tag + extra URLs + note (plain text).
        List<(string Url, string? Tag)> extras = new();
        try
        {
            IReadOnlyList<ProviderBaseUrl> rows = await _db.BaseUrls.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
            extras = rows
                .Where(b => !string.IsNullOrWhiteSpace(b.Url.OriginalValue))
                .Select(b => (b.Url.OriginalValue.Trim(), string.IsNullOrWhiteSpace(b.Tag) ? null : b.Tag!.Trim()))
                .ToList();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Extra Base URLs unavailable for txt snapshot of {Name}.", provider.DisplayName);
        }
        string? note = await ExportService.CollectNotePlainTextAsync(_db, providerId, ct).ConfigureAwait(false);

        Directory.CreateDirectory(ProvidersDir);
        string fileName = ProviderTxtFormat.BuildFileName(provider.DisplayName, provider.BaseUrl.OriginalValue);
        // Rename: if the name changed, the old file is stale — drop it.
        RemoveStaleFiles(fileName, provider.DisplayName, provider.BaseUrl.OriginalValue);
        string path = Path.Combine(ProvidersDir, fileName);
        string body = ProviderTxtFormat.BuildFileBodyFull(
            provider.DisplayName, provider.BaseUrl.OriginalValue, plains, manuals,
            provider.PrimaryBaseUrlTag, extras, note);
        await File.WriteAllTextAsync(path, body, System.Text.Encoding.UTF8, ct).ConfigureAwait(false);
        return path;
    }

    public async Task DeleteProviderFilesAsync(Guid providerId, string providerName, string baseUrl, CancellationToken ct = default)
    {
        await Task.Yield();
        try
        {
            if (!Directory.Exists(ProvidersDir)) return;
            // The live row is gone — match by name-derived file name (+ id fallback).
            string fileName = ProviderTxtFormat.BuildFileName(providerName, baseUrl);
            string path = Path.Combine(ProvidersDir, fileName);
            if (File.Exists(path)) File.Delete(path);
            foreach (string f in Directory.GetFiles(ProvidersDir, "*" + providerId.ToString("N") + "*.txt"))
            {
                try { File.Delete(f); } catch { }
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not delete txt file for provider {Name}.", providerName);
        }
    }

    public async Task<int> WriteAllAsync(CancellationToken ct = default)
    {
        if (!await IsDisabledModeAsync(ct).ConfigureAwait(false)) return 0;
        int count = 0;
        int pageNumber = 1;
        HashSet<string> liveFiles = new(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            PagedResult<Provider> page = await _db.Providers.GetPagedAsync(pageNumber, 500, ct: ct).ConfigureAwait(false);
            if (page.Items.Count == 0) break;
            foreach (Provider provider in page.Items)
            {
                string path = await WriteProviderFileAsync(provider.Id, ct).ConfigureAwait(false);
                if (path.Length > 0) { liveFiles.Add(Path.GetFileName(path)); count++; }
            }
            if (page.Items.Count < 500) break;
            pageNumber++;
        }
        // Drop orphan txt files (provider deleted outside the app).
        try
        {
            if (Directory.Exists(ProvidersDir))
            {
                foreach (string f in Directory.GetFiles(ProvidersDir, "*.txt"))
                {
                    if (!liveFiles.Contains(Path.GetFileName(f))) File.Delete(f);
                }
            }
        }
        catch (Exception ex) { _log.LogWarning(ex, "Could not prune orphan provider txt files."); }
        return count;
    }

    public async Task<int> LoadAllAsync(CancellationToken ct = default)
    {
        // Loading is allowed regardless of current backend: a user may switch
        // back to Disabled and expect their txt files to rehydrate the DB.
        if (!Directory.Exists(ProvidersDir)) return 0;
        int importedKeys = 0;
        string[] files;
        try { files = Directory.GetFiles(ProvidersDir, "*.txt"); }
        catch { return 0; }
        foreach (string file in files)
        {
            ct.ThrowIfCancellationRequested();
            string text;
            try { text = await File.ReadAllTextAsync(file, System.Text.Encoding.UTF8, ct).ConfigureAwait(false); }
            catch (Exception ex) { _log.LogWarning(ex, "Could not read provider txt {File}.", file); continue; }
            foreach (ProviderTxtBlock block in ProviderTxtFormat.SplitBlocks(text))
            {
                if (!block.HasNameOrUrl) continue;                try { importedKeys += await ImportBlockAsync(block, ct).ConfigureAwait(false); }
                catch (Exception ex) { _log.LogWarning(ex, "Could not import provider txt block from {File}.", file); }
            }
        }
        return importedKeys;
    }

    private async Task<int> ImportBlockAsync(ProviderTxtBlock block, CancellationToken ct)
    {
        string name = block.Name.Trim();
        string urlText = block.BaseUrl.Trim();
        if (name.Length == 0 || urlText.Length == 0) return 0;
        if (!NormalizedUrl.TryParse(urlText, out NormalizedUrl url)) return 0;

        Provider? provider = await _db.Providers.FindByNormalizedUrlAsync(url, ct).ConfigureAwait(false);
        if (provider == null)
        {
            provider = Provider.Create(name, name, url, ProviderHub.Core.Domain.Enums.ProviderAdapterType.OpenAICompatible);
            if (!string.IsNullOrWhiteSpace(block.PrimaryTag))
                provider.SetPrimaryBaseUrlTag(block.PrimaryTag);
            await _db.Providers.AddAsync(provider, ct).ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(block.PrimaryTag)
            && string.IsNullOrWhiteSpace(provider.PrimaryBaseUrlTag))
        {
            provider.SetPrimaryBaseUrlTag(block.PrimaryTag);
            await _db.Providers.UpdateAsync(provider, ct).ConfigureAwait(false);
        }

        int added = 0;
        AppSettings settings = await _db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);
        IReadOnlyList<ApiKey> existing = await _db.ApiKeys.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
        int autoStart = existing.Count + 1;
        int autoIndex = autoStart;
            foreach (string rawKey in block.Keys)
            {
                string keyText = rawKey.Trim();
                // Masked placeholder from a masked export is not a real key.
                if (string.Equals(keyText, ProviderTxtFormat.MaskedKeyPlaceholder, StringComparison.Ordinal)) continue;
                if (keyText.Length == 0) continue;
                Fingerprint fp = _fingerprints.ComputeApiKeyFingerprint(keyText);
                if (await _db.ApiKeys.ExistsByFingerprintAsync(provider.Id, fp, ct).ConfigureAwait(false)) continue;
                ApiKey key = ApiKey.Create(provider.Id, $"Key {autoIndex++}", keyText, fp);
                await _db.ApiKeys.AddAsync(key, ct).ConfigureAwait(false);
                try
                {
                    using ProtectedString ps = ProtectedString.FromPlaintext(keyText);
                    (string storageRef, ProviderHub.Core.Domain.Enums.SecureStorageBackend backend) =
                        await _storage.StoreDefaultWithBackendAsync("ApiKey", key.Id, "secret", ps, settings.DefaultStorageBackend, ct).ConfigureAwait(false);
                    key.AttachStorageReference(storageRef, backend);
                    await _db.ApiKeys.UpdateAsync(key, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Imported key saved but secret storage failed for {Provider}.", provider.DisplayName);
                }
                added++;
            }
            // Manual models round-trip: re-create user-added rows (IsSynced=false).
            // Synced rows stay out — the next /models sync re-discovers them.
            foreach (string rawModel in block.Models)
            {
                string modelId = rawModel.Trim();
                if (modelId.Length == 0) continue;
                try
                {
                    if (await _db.Models.ExistsAsync(provider.Id, modelId, ct).ConfigureAwait(false)) continue;
                    ProviderModel model = ProviderModel.CreateManual(provider.Id, modelId, null, "chat", false, false, null);
                    await _db.Models.AddAsync(model, ct).ConfigureAwait(false);
                    added++;
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Imported model skipped for {Provider}: {Model}.", provider.DisplayName, modelId);
                }
            }
            // Extra URLs round-trip (dedup by normalized URL).
            foreach (ProviderTxtExtraUrl x in block.ExtraUrls)
            {
                try
                {
                    if (!NormalizedUrl.TryParse(x.Url?.Trim(), out NormalizedUrl nu)) continue;
                    if (await _db.BaseUrls.FindByUrlAsync(provider.Id, nu, ct).ConfigureAwait(false) != null) continue;
                    ProviderBaseUrl entry = ProviderBaseUrl.Create(provider.Id, nu.OriginalValue, x.Tag);
                    await _db.BaseUrls.AddAsync(entry, ct).ConfigureAwait(false);
                    added++;
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Imported Base URL skipped for {Provider}.", provider.DisplayName);
                }
            }
            // Note round-trip (plain text → minimal RTF; never overwrite a saved note).
            if (!string.IsNullOrWhiteSpace(block.NotePlainText))
            {
                try
                {
                    ProviderNote? savedNote = await _db.Notes.GetByProviderAsync(provider.Id, ct).ConfigureAwait(false);
                    if (savedNote == null || string.IsNullOrWhiteSpace(savedNote.RtfContent))
                    {
                        string rtf = ImportService.PlainTextToRtf(block.NotePlainText.Trim());
                        await _db.Notes.UpsertAsync(provider.Id, rtf, ct).ConfigureAwait(false);
                        added++;
                    }
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "Imported note skipped for {Provider}.", provider.DisplayName);
                }
            }
            return added;
        }

    /// <summary>
    /// Removes stale same-provider files: any txt whose head block has the same
    /// name+URL as this provider but a different file name (renamed provider).
    /// Other providers' files are never touched (match is on name+URL content).
    /// </summary>
    private void RemoveStaleFiles(string liveFileName, string providerName, string baseUrl)
    {
        try
        {
            if (!Directory.Exists(ProvidersDir)) return;
            foreach (string f in Directory.GetFiles(ProvidersDir, "*.txt"))
            {
                string fn = Path.GetFileName(f);
                if (string.Equals(fn, liveFileName, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    IReadOnlyList<ProviderTxtBlock> blocks = ProviderTxtFormat.SplitBlocks(File.ReadAllText(f));
                    if (blocks.Count > 0
                        && string.Equals(blocks[0].Name.Trim(), providerName.Trim(), StringComparison.OrdinalIgnoreCase)
                        && string.Equals(blocks[0].BaseUrl.Trim(), baseUrl.Trim(), StringComparison.OrdinalIgnoreCase))
                        File.Delete(f);
                }
                catch { }
            }
        }
        catch { }
    }
}
