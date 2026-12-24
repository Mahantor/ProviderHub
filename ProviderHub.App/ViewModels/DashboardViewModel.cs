using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Shared;

namespace ProviderHub.App.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    [ObservableProperty] private int providerCount;
    [ObservableProperty] private int apiKeyCount;
    [ObservableProperty] private int proxyCount;
    [ObservableProperty] private int workerCount;
    [ObservableProperty] private int poolCount;
    [ObservableProperty] private int workingKeys;
    [ObservableProperty] private int failedKeys;
    [ObservableProperty] private string activeProxyName = "Direct Connection";
    [ObservableProperty] private bool isBusy;

    public DashboardViewModel(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    [RelayCommand]
    public async Task LoadAsync(CancellationToken ct)
    {
        IsBusy = true;
        try
        {
            IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
            IProxySelector proxySelector = _services.GetRequiredService<IProxySelector>();

            Task<int> providerCountTask = db.Providers.CountAsync(ct: ct);
            Task<int> apiKeyCountTask = db.ApiKeys.CountAsync(ct: ct);
            Task<int> proxyCountTask = db.Proxies.CountAsync(ct: ct);
            Task<int> workerCountTask = db.CloudflareWorkers.CountAsync(ct);
            Task<int> poolCountTask = db.ProxyPools.CountAsync(ct);
            Task<(int Working, int Failed)> keyStatusTask = db.ApiKeys.CountActiveByTestStatusAsync(ct);
            await Task.WhenAll(providerCountTask, apiKeyCountTask, proxyCountTask, workerCountTask, poolCountTask, keyStatusTask).ConfigureAwait(false);

            ProviderCount = await providerCountTask.ConfigureAwait(false);
            ApiKeyCount = await apiKeyCountTask.ConfigureAwait(false);
            ProxyCount = await proxyCountTask.ConfigureAwait(false);
            WorkerCount = await workerCountTask.ConfigureAwait(false);
            PoolCount = await poolCountTask.ConfigureAwait(false);

            // Working/failed derived from last test status across active keys.
            (int working, int failed) = await keyStatusTask.ConfigureAwait(false);
            WorkingKeys = working;
            FailedKeys = failed;

            ProxySelection selection = await proxySelector.ResolveForProviderAsync(null, ct).ConfigureAwait(false);
            ActiveProxyName = selection.DisplayName;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
