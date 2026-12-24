using System.Collections.Concurrent;
using System.Diagnostics;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using Microsoft.Extensions.Logging;

namespace ProviderHub.Infrastructure.Testing;

/// <summary>Live progress of a bulk test run.</summary>
public sealed record BulkTestProgress
{
    public required string Phase { get; init; }
    public int Completed { get; init; }
    public int Total { get; init; }
    public int WorkingCount { get; init; }
    public int FailedCount { get; init; }
    public int WarningCount { get; init; }
}

public sealed record BulkTestSummary
{
    public int Total { get; init; }
    public int Working { get; init; }
    public int Failed { get; init; }
    public int Warning { get; init; }
    public int Skipped { get; init; }
    public TimeSpan Elapsed { get; init; }
}

/// <summary>
/// Central bulk test runner: executes provider/key/proxy/worker tests with bounded
/// parallelism, live progress, cooperative cancellation, and persists results
/// to TestHistory + entity status fields.
/// </summary>
public sealed class TestRunner(
    IUnitOfWork db,
    IProxySelector proxySelector,
    IProviderTester providerTester,
    IApiKeyTester apiKeyTester,
    IProxyTester proxyTester,
    ICloudflareWorkerTester workerTester,
    Microsoft.Extensions.Logging.ILogger<TestRunner> log)
{
    private readonly IUnitOfWork _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IProxySelector _proxySelector = proxySelector ?? throw new ArgumentNullException(nameof(proxySelector));
    private readonly IProviderTester _providerTester = providerTester ?? throw new ArgumentNullException(nameof(providerTester));
    private readonly IApiKeyTester _apiKeyTester = apiKeyTester ?? throw new ArgumentNullException(nameof(apiKeyTester));
    private readonly IProxyTester _proxyTester = proxyTester ?? throw new ArgumentNullException(nameof(proxyTester));
    private readonly ICloudflareWorkerTester _workerTester = workerTester ?? throw new ArgumentNullException(nameof(workerTester));
    private readonly ILogger<TestRunner> _log = log ?? throw new ArgumentNullException(nameof(log));

    public async Task<BulkTestSummary> TestAllProvidersAsync(IProgress<BulkTestProgress>? progress, CancellationToken ct)
    {
        IReadOnlyList<Provider> providers = await _db.Providers.GetAllEnabledAsync(ct).ConfigureAwait(false);
        return await RunAsync("Testing providers", providers,
            async provider =>
            {
                ProxySelection selection = await _proxySelector.ResolveForProviderAsync(provider.Id, ct).ConfigureAwait(false);
                return await _providerTester.TestProviderConnectivityAsync(provider, selection.Proxy, ct).ConfigureAwait(false);
            },
            async (provider, outcome) =>
            {
                // Providers do not persist status fields; only history is recorded.
                await RecordHistoryAsync(provider.Id, null, null, null, outcome).ConfigureAwait(false);
            }, progress, ct).ConfigureAwait(false);
    }

    public async Task<BulkTestSummary> TestAllKeysAsync(IProgress<BulkTestProgress>? progress, CancellationToken ct)
    {
        IReadOnlyList<ApiKey> keys = await _db.ApiKeys.GetAllActiveAsync(ct).ConfigureAwait(false);
        Dictionary<Guid, Provider> providers = new();
        foreach (ApiKey key in keys)
        {
            if (!providers.ContainsKey(key.ProviderId))
            {
                Provider? p = await _db.Providers.GetByIdAsync(key.ProviderId, ct: ct).ConfigureAwait(false);
                if (p != null) providers[key.ProviderId] = p;
            }
        }

        return await RunAsync("Testing API keys", keys,
            async key =>
            {
                if (!providers.TryGetValue(key.ProviderId, out Provider? provider) || provider == null)
                {
                    return new TestOutcome { TestType = TestType.ApiKey, Status = TestStatus.Skipped, SanitizedErrorMessage = "Parent provider missing.", Latency = new LatencyMilliseconds(0) };
                }
                ProxySelection selection = await _proxySelector.ResolveForProviderAsync(provider.Id, ct).ConfigureAwait(false);
                return await _apiKeyTester.TestApiKeyAsync(provider, key, selection.Proxy, ct).ConfigureAwait(false);
            },
            async (key, outcome) =>
            {
                key.UpdateTestResult(outcome.Status == TestStatus.Success ? TestStatus.Success : outcome.Status,
                    outcome.Latency);
                await _db.ApiKeys.UpdateAsync(key, ct).ConfigureAwait(false);
                await RecordHistoryAsync(null, key.Id, null, null, outcome).ConfigureAwait(false);
            }, progress, ct).ConfigureAwait(false);
    }

    public async Task<BulkTestSummary> TestAllProxiesAsync(IProgress<BulkTestProgress>? progress, CancellationToken ct)
    {
        IReadOnlyList<Proxy> proxies = await _db.Proxies.GetAllEnabledAsync(ct).ConfigureAwait(false);
        return await RunAsync("Testing proxies", proxies,
            async proxy => await _proxyTester.TestProxyAsync(proxy, ct).ConfigureAwait(false),
            async (proxy, outcome) =>
            {
                proxy.UpdateTestResult(outcome.Status, outcome.Latency, outcome.SanitizedErrorMessage);
                await _db.Proxies.UpdateAsync(proxy, ct).ConfigureAwait(false);
                await RecordHistoryAsync(null, null, proxy.Id, null, outcome).ConfigureAwait(false);
            }, progress, ct).ConfigureAwait(false);
    }

    public async Task<BulkTestSummary> TestAllWorkersAsync(IProgress<BulkTestProgress>? progress, CancellationToken ct)
    {
        IReadOnlyList<CloudflareWorker> workers = await _db.CloudflareWorkers.GetAllEnabledAsync(ct).ConfigureAwait(false);
        return await RunAsync("Testing Cloudflare workers", workers,
            async worker => await _workerTester.TestWorkerAsync(worker, ct).ConfigureAwait(false),
            async (worker, outcome) =>
            {
                worker.UpdateHealthResult(outcome.Status, outcome.Latency);
                await _db.CloudflareWorkers.UpdateAsync(worker, ct).ConfigureAwait(false);
                await RecordHistoryAsync(null, null, null, worker.Id, outcome).ConfigureAwait(false);
            }, progress, ct).ConfigureAwait(false);
    }

    private async Task<BulkTestSummary> RunAsync<T>(
        string phase,
        IReadOnlyList<T> items,
        Func<T, Task<TestOutcome>> test,
        Func<T, TestOutcome, Task> persist,
        IProgress<BulkTestProgress>? progress,
        CancellationToken ct)
    {
        int total = items.Count;
        int completed = 0, working = 0, failed = 0, warning = 0, skipped = 0;
        AppSettings settings = await _db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);
        int maxParallel = Math.Clamp(settings.MaxParallelTests, 1, 50);

        Stopwatch sw = Stopwatch.StartNew();
        using SemaphoreSlim throttle = new(maxParallel);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken token = linked.Token;

        try
        {
            await Task.WhenAll(items.Select(async item =>
            {
                await throttle.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    TestOutcome outcome;
                    try
                    {
                        outcome = await test(item).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        // One bad item must never abort the whole bulk run.
                        _log.LogWarning(ex, "Bulk test item failed in '{Phase}'.", phase);
                        outcome = new TestOutcome
                        {
                            TestType = TestType.Provider,
                            Status = TestStatus.Failed,
                            ErrorCategory = ErrorCategory.NetworkError,
                            SanitizedErrorMessage = ex.Message,
                            Latency = new LatencyMilliseconds(0)
                        };
                    }
                    try
                    {
                        await persist(item, outcome).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning(ex, "Bulk test persist failed in '{Phase}'.", phase);
                    }
                    Interlocked.Increment(ref completed);
                    switch (outcome.Status)
                    {
                        case TestStatus.Success: Interlocked.Increment(ref working); break;
                        case TestStatus.Failed: Interlocked.Increment(ref failed); break;
                        case TestStatus.Warning: Interlocked.Increment(ref warning); break;
                        case TestStatus.Skipped or TestStatus.TimedOut: Interlocked.Increment(ref skipped); break;
                    }
                    progress?.Report(new BulkTestProgress
                    {
                        Phase = phase,
                        Completed = Volatile.Read(ref completed),
                        Total = total,
                        WorkingCount = Volatile.Read(ref working),
                        FailedCount = Volatile.Read(ref failed),
                        WarningCount = Volatile.Read(ref warning)
                    });
                }
                finally
                {
                    throttle.Release();
                }
            })).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.LogInformation("Bulk test '{Phase}' was cancelled after {Completed}/{Total}.", phase, completed, total);
            throw;
        }
        finally
        {
            sw.Stop();
        }

        return new BulkTestSummary { Total = total, Working = working, Failed = failed, Warning = warning, Skipped = skipped, Elapsed = sw.Elapsed };
    }

    private async Task RecordHistoryAsync(Guid? providerId, Guid? apiKeyId, Guid? proxyId, Guid? workerId, TestOutcome outcome)
    {
        try
        {
            TestHistoryEntry entry = TestHistoryEntry.CreateNew(
                providerId, apiKeyId, proxyId, workerId,
                outcome.TestType, outcome.Status, outcome.ErrorCategory, outcome.SanitizedErrorMessage,
                outcome.Latency.Value, outcome.HttpResponseCode, outcome.RateLimitRemaining, outcome.RateLimitResetSec,
                outcome.DiscoveredModels?.Count, DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Math.Max(0, outcome.Latency.Value)), DateTimeOffset.UtcNow);
            await _db.TestHistory.AddAsync(entry, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Failed to persist test history entry.");
        }
    }
}
