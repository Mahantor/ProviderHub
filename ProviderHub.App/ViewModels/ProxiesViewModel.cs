using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.App.ViewModels;

public partial class ProxyRowViewModel : ObservableObject
{
    public required Proxy Proxy { get; init; }
    public string Name => Proxy.Name;
    public string Type => Proxy.Type.ToString();
    public string Endpoint => Proxy.Type == ProxyType.Cloudflare ? "☁ Cloudflare relay" : $"{Proxy.Host}:{Proxy.Port}";
    public bool IsEnabled => Proxy.IsEnabled;

    /// <summary>Tile icon: Cloudflare relay art for relay rows, shield art for plain proxies.</summary>
    public Uri IconUri => new(Proxy.Type == ProxyType.Cloudflare
        ? "ms-appx:///Assets/Proxies/cloudflare-relay.svg"
        : "ms-appx:///Assets/Proxies/proxy-generic.svg");

    /// <summary>Badge text: Not Tested · Working · Failed/Timed out · Warning.</summary>
    public string StatusText => Proxy.LastTestStatus switch
    {
        TestStatus.Success => "Working",
        TestStatus.Failed => "Failed",
        TestStatus.TimedOut => "Timed out",
        TestStatus.Warning => "Warning",
        _ => "Untested"
    };

    /// <summary>Badge color hex: gray · green · red · amber.</summary>
    public string StatusBrush => Proxy.LastTestStatus switch
    {
        TestStatus.Success => "#108510",
        TestStatus.Failed or TestStatus.TimedOut => "#C42B1C",
        TestStatus.Warning => "#8A7511",
        _ => "#9E9E9E"
    };

    /// <summary>Failure cause under the row (smaller red text). Hidden on success/untested.</summary>
    public string? StatusErrorText => Proxy.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut or TestStatus.Warning
        ? FriendlyProxyCause(Proxy.LastTestError)
        : null;

    public bool HasStatusError => !string.IsNullOrEmpty(StatusErrorText);

    /// <summary>Ping next to the badge: "128 ms" when tested, empty otherwise.</summary>
    public string LatencyText => Proxy.LastLatency.HasValue ? $"{Proxy.LastLatency.Value.Value} ms" : string.Empty;

    /// <summary>Per-row testing flag — drives the inline ProgressRing ("Testing…").</summary>
    [ObservableProperty] private bool isTesting;

    /// <summary>Refreshes the computed badge/latency/error bindings after an in-place test update.</summary>
    public void RefreshTestDisplay()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(StatusErrorText));
        OnPropertyChanged(nameof(HasStatusError));
        OnPropertyChanged(nameof(LatencyText));
    }

    /// <summary>Maps raw probe failures to a short user-facing cause.</summary>
    private static string FriendlyProxyCause(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Unreachable.";
        string r = raw.Trim();
        string low = r.ToLowerInvariant();
        if (low.Contains("timed out") || low.Contains("timeout"))
            return "Connection timed out.";
        if (low.Contains("dns") || low.Contains("resolv"))
            return "Could not resolve the proxy host (DNS).";
        if (low.Contains("tls") || low.Contains("ssl"))
            return "TLS handshake with the proxy failed.";
        if (low.Contains("refus") || low.Contains("reset") || low.Contains("auth") || low.Contains("401") || low.Contains("403") || low.Contains("407"))
            return "Proxy refused the connection (auth?).";
        if (low.Contains("relay"))
            return r.Length > 160 ? r[..157] + "…" : r;
        return r.Length > 160 ? r[..157] + "…" : r;
    }
}

public partial class ProxiesViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    public ObservableCollection<ProxyRowViewModel> Proxies { get; } = new();

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string activeProxyName = "Direct Connection";

    public ProxiesViewModel(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    private IUnitOfWork Db => _services.GetRequiredService<IUnitOfWork>();

    [RelayCommand]
    public async Task LoadAsync(CancellationToken ct)
    {
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            PagedResult<Proxy> proxyPage = await Db.Proxies.GetPagedAsync(1, 500, ct: ct).ConfigureAwait(false);
            ProxySelection selection = await _services.GetRequiredService<IProxySelector>()
                .ResolveForProviderAsync(null, ct).ConfigureAwait(false);

            await App.RunOnUIThreadAsync(() =>
            {
                Proxies.Clear();
                foreach (Proxy proxy in proxyPage.Items)
                    Proxies.Add(new ProxyRowViewModel { Proxy = proxy });
                ActiveProxyName = selection.DisplayName;
                OnPropertyChanged(nameof(Proxies));
            }).AsTask();
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            // NOTE: ProxiesPage now surfaces this via ProxiesBar — never silent.
            Serilog.Log.Warning(ex, "Proxies load failed.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Inserts (or replaces by Id) a single row on the UI thread so a newly
    /// created proxy appears INSTANTLY — even before the full reload below
    /// finishes. Must run on the UI thread (DispatcherQueue): WinUI throws
    /// when an ObservableCollection bound to x:Bind is touched elsewhere.
    /// </summary>
    public async Task AddProxyRowAsync(Proxy proxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        await App.RunOnUIThreadAsync(() =>
        {
            for (int i = 0; i < Proxies.Count; i++)
            {
                if (Proxies[i].Proxy.Id == proxy.Id)
                {
                    Proxies[i] = new ProxyRowViewModel { Proxy = proxy };
                    return;
                }
            }
            Proxies.Add(new ProxyRowViewModel { Proxy = proxy });
        }).AsTask().ConfigureAwait(false);
    }

    /// <summary>
    /// Reloads the list from the DB after a mutation (add/import/deploy/test).
    /// Returns false + StatusMessage when the reload failed so the page can
    /// show the error instead of leaving a stale list silently.
    /// When expectId is given, verifies the new row is actually VISIBLE in the
    /// bound collection (guards against silent refresh misses): one automatic
    /// retry, then loud logging either way so the log proves what the user sees.
    /// </summary>
    public async Task<bool> RefreshAfterChangeAsync(Guid? expectId = null, CancellationToken ct = default)
    {
        await LoadAsync(ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(StatusMessage)) return false;
        if (!expectId.HasValue) return true;
        bool present = await IsRowPresentAsync(expectId.Value).ConfigureAwait(false);
        if (!present)
        {
            Serilog.Log.Warning("Proxies reload missed new row {Id} — retrying once.", expectId.Value);
            await LoadAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(StatusMessage)) return false;
            present = await IsRowPresentAsync(expectId.Value).ConfigureAwait(false);
        }
        int count = await GetRowCountAsync().ConfigureAwait(false);
        Serilog.Log.Information("Proxies reloaded: {Count} rows; new row present={Present}.", count, present);
        return present;
    }

    private async Task<bool> IsRowPresentAsync(Guid id)
    {
        bool present = false;
        await App.RunOnUIThreadAsync(() =>
        {
            foreach (ProxyRowViewModel r in Proxies)
            {
                if (r.Proxy.Id == id) { present = true; break; }
            }
        }).AsTask().ConfigureAwait(false);
        return present;
    }

    private async Task<int> GetRowCountAsync()
    {
        int count = 0;
        await App.RunOnUIThreadAsync(() => count = Proxies.Count).AsTask().ConfigureAwait(false);
        return count;
    }

    public async Task TestProxyAsync(ProxyRowViewModel row, CancellationToken ct)
    {
        // Per-row Testing… indicator (like keys/models) — must run on the UI thread (bound via x:Bind).
        await App.RunOnUIThreadAsync(() => row.IsTesting = true).AsTask().ConfigureAwait(false);
        IsBusy = true;
        try
        {
            IProxyTester tester = _services.GetRequiredService<IProxyTester>();
            TestOutcome outcome;
            try
            {
                outcome = await tester.TestProxyAsync(row.Proxy, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A thrown probe must still flip the badge (Failed) instead of leaving "Untested".
                Serilog.Log.Warning(ex, "Proxy test threw for '{Name}'.", row.Name);
                outcome = new TestOutcome
                {
                    TestType = TestType.Proxy,
                    Status = TestStatus.Failed,
                    ErrorCategory = ErrorCategory.NetworkError,
                    SanitizedErrorMessage = ex.Message,
                    Latency = new LatencyMilliseconds(0)
                };
            }
            row.Proxy.UpdateTestResult(outcome.Status, outcome.Latency, outcome.SanitizedErrorMessage);
            try
            {
                await Db.Proxies.UpdateAsync(row.Proxy, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Persist failure must not block the live badge update below.
                Serilog.Log.Warning(ex, "Saving proxy test result failed for '{Name}'.", row.Name);
            }
            try
            {
                DateTimeOffset finished = DateTimeOffset.UtcNow;
                await Db.TestHistory.AddAsync(TestHistoryEntry.CreateNew(
                    null, null, row.Proxy.Id, null, TestType.Proxy, outcome.Status, outcome.ErrorCategory, outcome.SanitizedErrorMessage,
                    outcome.Latency.Value, outcome.HttpResponseCode, outcome.RateLimitRemaining, outcome.RateLimitResetSec,
                    null, finished - TimeSpan.FromMilliseconds(Math.Max(0, outcome.Latency.Value)), finished), ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Saving proxy test history failed for '{Name}'.", row.Name);
            }
            string message = outcome.Status == TestStatus.Success
                ? $"Working — {outcome.Latency.Value} ms"
                : outcome.SanitizedErrorMessage ?? "Test failed.";
            // Live badge update in place (no full reload — untested text flips immediately, like keys/models).
            await App.RunOnUIThreadAsync(() =>
            {
                StatusMessage = message;
                row.RefreshTestDisplay();
            }).AsTask().ConfigureAwait(false);
        }
        finally
        {
            IsBusy = false;
            await App.RunOnUIThreadAsync(() => row.IsTesting = false).AsTask().ConfigureAwait(false);
        }
    }

    /// <summary>Sets the given proxy as the GLOBAL active proxy (used by all provider tests unless a provider overrides it).</summary>
    public async Task UseProxyAsync(ProxyRowViewModel row, CancellationToken ct)
    {
        AppSettings settings = await Db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);
        settings.UpdateProxySettings(ProxyScope.Global, row.Proxy.Id, settings.ActiveDefaultProxyPoolId);
        await Db.SaveSettingsAsync(settings, ct).ConfigureAwait(false);
        StatusMessage = $"Active proxy set to: {row.Name}";
        await LoadAsync(ct);
    }

    /// <summary>Switches back to a direct connection.</summary>
    public async Task UseDirectAsync(CancellationToken ct)
    {
        AppSettings settings = await Db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);
        settings.UpdateProxySettings(ProxyScope.Direct, null, null);
        await Db.SaveSettingsAsync(settings, ct).ConfigureAwait(false);
        StatusMessage = "Direct connection active.";
        await LoadAsync(ct);
    }

    public async Task DeleteProxyAsync(ProxyRowViewModel row, CancellationToken ct)
    {
        // NOTE: delete the DPAPI password blob first so it doesn't leak on disk.
        if (!string.IsNullOrEmpty(row.Proxy.StorageReference))
        {
            try
            {
                Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                    _services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
                await storage.For(row.Proxy.PasswordStorageBackend).DeleteSecretAsync(row.Proxy.StorageReference, ct).ConfigureAwait(false);
            }
            catch { }
        }
        await Db.Proxies.DeleteAsync(row.Proxy.Id, ct).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() => Proxies.Remove(row)).AsTask();
    }
}
