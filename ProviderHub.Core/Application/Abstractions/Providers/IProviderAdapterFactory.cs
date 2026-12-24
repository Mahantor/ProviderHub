using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Core.Application.Abstractions.Providers;

/// <summary>Registry of provider adapters keyed by <see cref="ProviderAdapterType"/>.</summary>
public interface IProviderAdapterFactory
{
    IProviderAdapter For(ProviderAdapterType type);
}
