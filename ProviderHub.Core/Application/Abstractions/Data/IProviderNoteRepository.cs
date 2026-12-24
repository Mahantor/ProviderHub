using ProviderHub.Core.Domain.Entities;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IProviderNoteRepository
{
    Task<ProviderNote?> GetByProviderAsync(Guid providerId, CancellationToken ct = default);
    Task<ProviderNote?> UpsertAsync(Guid providerId, string rtfContent, CancellationToken ct = default);
    Task DeleteByProviderAsync(Guid providerId, CancellationToken ct = default);
}
