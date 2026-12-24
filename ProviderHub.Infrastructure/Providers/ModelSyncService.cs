using System.Text;
using System.Text.Json;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace ProviderHub.Infrastructure.Providers;

/// <summary>
/// Syncs the provider's /models endpoint into ProviderModels rows:
/// - discovers the model list (via first active key when present),
/// - upserts synced rows (manual rows are never touched),
/// - optionally removes synced rows that disappeared upstream.
/// </summary>
public sealed class ModelSyncService(
    IUnitOfWork db,
    IModelDiscoveryService discovery,
    ISecretResolver secrets,
    Microsoft.Extensions.Logging.ILogger<ModelSyncService> log) : IModelSyncService
{
    private readonly IUnitOfWork _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IModelDiscoveryService _discovery = discovery ?? throw new ArgumentNullException(nameof(discovery));
    private readonly ISecretResolver _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    private readonly ILogger<ModelSyncService> _log = log ?? throw new ArgumentNullException(nameof(log));

    public async Task<ModelSyncResult> SyncAsync(Provider provider, bool removeStale, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        try
        {
            IReadOnlyList<ApiKey> keys = await _db.ApiKeys.GetAllByProviderAsync(provider.Id, ApiKeyStatus.Active, ct).ConfigureAwait(false);
            ApiKey? firstKey = keys.Count > 0 ? keys[0] : null;

            IReadOnlyList<string> models = await _discovery.DiscoverModelsAsync(provider, firstKey, null, ct).ConfigureAwait(false);
            if (models.Count == 0)
                return new ModelSyncResult { DiscoveredModels = Array.Empty<string>(), Error = "The provider returned no models (endpoint may not support model listing)." };

            int added = 0, updated = 0;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (string modelId in models)
            {
                seen.Add(modelId);
                ProviderModel? existing = await _db.Models.FindByModelIdAsync(provider.Id, modelId, ct).ConfigureAwait(false);
                if (existing == null)
                {
                    await _db.Models.AddAsync(ProviderModel.CreateSynced(provider.Id, modelId), ct).ConfigureAwait(false);
                    added++;
                }
                else if (!existing.IsSynced)
                {
                    existing.MarkSynced();
                    await _db.Models.UpdateAsync(existing, ct).ConfigureAwait(false);
                    updated++;
                }
            }

            int removed = 0;
            if (removeStale)
            {
                IReadOnlyList<ProviderModel> all = await _db.Models.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
                foreach (ProviderModel model in all.Where(m => m.IsSynced && !seen.Contains(m.ModelId)))
                {
                    await _db.Models.DeleteAsync(model.Id, ct).ConfigureAwait(false);
                    removed++;
                }
            }

            _log.LogInformation("Model sync for {Provider}: +{Added} new, ~{Updated} marked synced, -{Removed} removed ({Total} upstream).",
                provider.DisplayName, added, updated, removed, models.Count);

            return new ModelSyncResult { DiscoveredModels = models, AddedCount = added, UpdatedCount = updated, RemovedCount = removed };
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Model sync failed for {Provider}.", provider.DisplayName);
            return new ModelSyncResult { DiscoveredModels = Array.Empty<string>(), Error = ex.Message };
        }
    }
}
