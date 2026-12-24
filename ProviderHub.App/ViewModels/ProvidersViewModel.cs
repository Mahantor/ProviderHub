using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Application.Services;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using ProviderHub.Infrastructure.Testing;

namespace ProviderHub.App.ViewModels;

/// <summary>Card sort order for the Providers tab (matches the SortBox item order).</summary>
public enum ProviderSortMode
{
    RecentlyCreated,
    Name,
    MostKeys,
    MostWorkingKeys,
    MostWorkingModels
}

/// <summary>UI-friendly wrapper over Provider with per-provider key statistics.</summary>
public partial class ProviderCardViewModel : ObservableObject
{
    public required Provider Provider { get; init; }
    public required int KeyCount { get; init; }
    public required int WorkingKeys { get; init; }
    public required int FailedKeys { get; init; }
    public required int UntestedKeys { get; init; }
    public required int ModelCount { get; init; }
    public required int WorkingModels { get; init; }
    public required int FailedModels { get; init; }
    public required int UntestedModels { get; init; }
    /// <summary>True when this provider has a saved note (drives the 📝 badge).</summary>
    public required bool HasNote { get; init; }

    /// <summary>1-based position of the card in the current list order (bottom-right of the card).</summary>
    public int CardNumber { get; set; }

    public string DisplayName => Provider.DisplayName;
    public string BaseUrl => Provider.BaseUrl.OriginalValue;
    public bool IsEnabled => Provider.IsEnabled;
    public string AdapterType => Provider.AdapterType.ToString();

    /// <summary>
    /// Adapter badge colors (LOCAL to this card — no shared style touched):
    /// OpenAI = white fill + dark text; Anthropic = light-red fill + dark-red
    /// text; everything else keeps the current accent fill + white text.
    /// </summary>
    public string AdapterBadgeBackground => Provider.AdapterType switch
    {
        ProviderAdapterType.OpenAICompatible => "#FFFFFF",
        ProviderAdapterType.AnthropicCompatible => "#FFD0D0",
        _ => "#CA6C00"
    };
    public string AdapterBadgeForeground => Provider.AdapterType switch
    {
        ProviderAdapterType.OpenAICompatible => "#1B1B1B",
        ProviderAdapterType.AnthropicCompatible => "#8B0000",
        _ => "#FFFFFF"
    };

    private ProviderCatalogEntry? MatchedPreset
    {
        get
        {
            // 1) Explicit pick at creation (custom rows have no BaseUrl to match on).
            if (!string.IsNullOrWhiteSpace(Provider.CatalogId))
            {
                ProviderCatalogEntry? byId = ProviderCatalog.Find(Provider.CatalogId!);
                if (byId != null) return byId;
            }
            // 2) URL match for brand presets.
            return ProviderCatalog.All.FirstOrDefault(p => p.BaseUrl != null &&
                Provider.BaseUrl.NormalizedValue.StartsWith(NormalizedRoot(p.BaseUrl), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Catalog monogram color (hex) when the provider matches a preset; null otherwise.</summary>
    public string MonogramColor => MatchedPreset?.Color ?? "#0078D4";

    /// <summary>
    /// Tile background: plain white when a logo image is shown (so white-background
    /// PNGs blend seamlessly, and black vector SVGs stay readable instead of
    /// sitting on the dark brand color), brand color only for the text-monogram
    /// fallback.
    /// </summary>
    public string TileBackground => HasIcon ? "#FFFFFF" : MonogramColor;
    /// <summary>Two-letter monogram for the card icon.</summary>
    public string MonogramText
    {
        get
        {
            string? icon = MatchedPreset?.TextIcon;
            if (!string.IsNullOrEmpty(icon)) return icon;
            return DisplayName.Length >= 2 ? DisplayName[..2].ToUpperInvariant() : "??";
        }
    }

    /// <summary>Logo file path when the provider matches a preset with an icon; null = monogram.</summary>
    public string? IconPath => MatchedPreset?.IconPath;

    public bool HasIcon => MatchedPreset?.HasIcon == true;

    /// <summary>True when the logo is a vector SVG (razor-sharp SvgImageSource path).</summary>
    public bool IsSvgIcon => HasIcon && IconPath != null && IconPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the logo is a raster PNG (classic Image.Source path).</summary>
    public bool IsPngIcon => HasIcon && !IsSvgIcon;

    /// <summary>ms-appx URI of the logo for SvgImageSource binding (null unless SVG).</summary>
    public Uri? IconUri => IsSvgIcon && IconPath != null ? new Uri(IconPath) : null;

    private static string NormalizedRoot(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? u) && u != null)
            return u.GetLeftPart(UriPartial.Authority);
        return url;
    }
}

public partial class ProvidersViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    public ObservableCollection<ProviderCardViewModel> Providers { get; } = new();

    [ObservableProperty] private string searchTerm = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int totalCount;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private ProviderSortMode sortMode = ProviderSortMode.RecentlyCreated;

    // Bulk test-all state (Keys / Models across ALL providers, stoppable).
    [ObservableProperty] private bool isTestingKeys;
    [ObservableProperty] private bool isTestingModels;
    [ObservableProperty] private int testCompleted;
    [ObservableProperty] private int testTotal;
    [ObservableProperty] private string testingLabel = string.Empty;

    /// <summary>True while either bulk run is active (drives the progress section).</summary>
    public bool IsBulkTesting => IsTestingKeys || IsTestingModels;

    private CancellationTokenSource? _keyTestCts;
    private CancellationTokenSource? _modelTestCts;

    /// <summary>
    /// True when RTF holds real content (text or an embedded image) — an empty
    /// RichEditBox still serializes non-empty RTF boilerplate (font table with
    /// the font NAME, generator tag, color table, bidi/par formatting), so a
    /// naive strip leaves "Segoe UI Variable…Riched20…" and would wrongly
    /// badge every cleared note. Whole header groups are dropped first, then
    /// every remaining control word + bare digits; only body text counts.
    /// </summary>
    internal static bool HasSavedNote(string? rtf)
    {
        if (string.IsNullOrWhiteSpace(rtf)) return false;
        try
        {
            if (rtf.Contains(@"\pict", StringComparison.OrdinalIgnoreCase)) return true;
            if (rtf.Contains(@"\object", StringComparison.OrdinalIgnoreCase)) return true;
            string s = rtf;
            // Drop header groups WITH their content by brace matching (regex
            // can't do nesting reliably): fonttbl / colortbl / stylesheet /
            // info / generator / font table entries.
            s = StripRtfGroups(s, "fonttbl", "colortbl", "stylesheet", "info", "generator");
            s = System.Text.RegularExpressions.Regex.Replace(s, "\\\\par(?![a-zA-Z])", "\n");
            s = s.Replace(@"\line", "\n").Replace(@"\tab", "\t");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\\'[0-9a-fA-F]{2}", " ");
            // Control words + optional numeric params + optional delimiter space.
            s = System.Text.RegularExpressions.Regex.Replace(s, "\\\\[a-zA-Z]+-?\\d* ?", " ");
            // Leftover group braces and stray backslashes/digits are formatting.
            s = s.Replace("{", " ").Replace("}", " ").Replace("\\", " ").Replace("*", " ");
            s = System.Text.RegularExpressions.Regex.Replace(s,
                "(?i)\\b(riched20|nouicompat|viewkind4|uc1|sectd|pard|ltrpar|rtlpar|qr|ql|qc|tx720|cf1|f0|fs\\d+|Segoe|UI|Variable|fbidis|ansicpg\\d+|deff0|deflang\\d+)\\b", " ");
            s = System.Text.RegularExpressions.Regex.Replace(s, "[\\d;.,]+", " ");
            // RichEdit appends NUL terminators that Trim() does not strip.
            s = s.Replace("\0", string.Empty);
            return s.Trim(' ', '\n', '\r', '\t').Length > 0;
        }
        catch { return false; }
    }

    /// <summary>Removes {\keyword …} groups (brace-matched, nesting-safe).</summary>
    private static string StripRtfGroups(string rtf, params string[] keywords)
    {
        try
        {
            System.Text.StringBuilder sb = new(rtf.Length);
            int i = 0;
            while (i < rtf.Length)
            {
                if (rtf[i] == '{' && GroupStartsWith(rtf, i + 1, keywords, out int skipTo))
                {
                    // Skip to the matching close brace (brace counter).
                    int depth = 0;
                    int j = i;
                    for (; j < rtf.Length; j++)
                    {
                        if (rtf[j] == '{') depth++;
                        else if (rtf[j] == '}')
                        {
                            depth--;
                            if (depth == 0) break;
                        }
                    }
                    i = j < rtf.Length ? j + 1 : rtf.Length;
                    _ = skipTo;
                    continue;
                }
                sb.Append(rtf[i]);
                i++;
            }
            return sb.ToString();
        }
        catch { return rtf; }
    }

    private static bool GroupStartsWith(string rtf, int pos, string[] keywords, out int skipTo)
    {
        skipTo = pos;
        try
        {
            // Group shapes: {\keyword …} or {\*\keyword …} (destination groups).
            int p = pos;
            if (p >= rtf.Length || rtf[p] != '\\') return false;
            p++;
            if (p < rtf.Length && rtf[p] == '*')
            {
                p++;
                if (p >= rtf.Length || rtf[p] != '\\') return false;
                p++;
            }
            int w0 = p;
            while (p < rtf.Length && char.IsLetter(rtf[p])) p++;
            string word = rtf.Substring(w0, Math.Max(0, p - w0));
            foreach (string k in keywords)
            {
                if (string.Equals(word, k, StringComparison.OrdinalIgnoreCase))
                {
                    skipTo = p;
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    public ProvidersViewModel(IServiceProvider services)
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
            PagedResult<Provider> page = await db.Providers.GetPagedAsync(1, 500, SearchTerm, ct: ct).ConfigureAwait(false);
            // Snapshot rows off-thread, then touch the bound collection ONLY on
            // the UI thread (same rule as DeleteAsync — background Clear/Add
            // silently leaves stale cards visible, see COMException 0x8001010E).
            List<ProviderCardViewModel> snapshot = new();
            foreach (Provider provider in page.Items)
            {
                IReadOnlyList<ApiKey> keys = await db.ApiKeys.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
                IReadOnlyList<ProviderModel> models = await db.Models.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
                bool hasNote = false;
                try
                {
                    ProviderNote? note = await db.Notes.GetByProviderAsync(provider.Id, ct).ConfigureAwait(false);
                    hasNote = HasSavedNote(note?.RtfContent);
                }
                catch { }
                snapshot.Add(new ProviderCardViewModel
                {
                    Provider = provider,
                    KeyCount = keys.Count,
                    WorkingKeys = keys.Count(k => k.LastTestStatus == TestStatus.Success),
                    FailedKeys = keys.Count(k => k.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut or TestStatus.Warning),
                    UntestedKeys = keys.Count(k => k.LastTestStatus == null),
                    ModelCount = models.Count,
                    WorkingModels = models.Count(m => m.LastTestStatus == TestStatus.Success),
                    FailedModels = models.Count(m => m.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut or TestStatus.Warning),
                    UntestedModels = models.Count(m => m.LastTestStatus == null),
                    HasNote = hasNote
                });
            }
            // Sort + 1-based card numbers (bottom-right of each card).
            // Default = creation order (CreatedAt ASC = oldest first, the
            // natural library order); the SortBox overrides per session.
            List<ProviderCardViewModel> ordered = SortMode switch
            {
                ProviderSortMode.Name => snapshot.OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
                ProviderSortMode.MostKeys => snapshot.OrderByDescending(c => c.KeyCount).ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
                ProviderSortMode.MostWorkingKeys => snapshot.OrderByDescending(c => c.WorkingKeys).ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
                ProviderSortMode.MostWorkingModels => snapshot.OrderByDescending(c => c.WorkingModels).ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
                _ => snapshot.OrderBy(c => c.Provider.CreatedAt).ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToList()
            };
            for (int n = 0; n < ordered.Count; n++)
                ordered[n].CardNumber = n + 1;
            await App.RunOnUIThreadAsync(() =>
            {
                Providers.Clear();
                foreach (ProviderCardViewModel card in ordered)
                    Providers.Add(card);
                // Visible count follows the filtered list (TotalCount drives the
                // "No providers yet" empty-state, so it must match the rows).
                TotalCount = ordered.Count;
                OnPropertyChanged(nameof(Providers));
                Serilog.Log.Information("Providers LoadAsync painted {Count} cards (search='{Search}').",
                    ordered.Count, SearchTerm);
            }).AsTask();
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        await LoadAsync(CancellationToken.None);
    }

    /// <summary>
    /// Clears the search box (used when returning from Keys &amp; Models so the
    /// user always lands on the full unfiltered list).
    /// </summary>
    public async Task ClearSearchAsync()
    {
        bool hadText = SearchTerm.Length > 0;
        await App.RunOnUIThreadAsync(() => SearchTerm = string.Empty).AsTask();
        if (hadText) await LoadAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Changes the card sort order and re-applies it immediately.</summary>
    public async Task SetSortModeAsync(ProviderSortMode mode)
    {
        await App.RunOnUIThreadAsync(() => SortMode = mode).AsTask();
        await LoadAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Cancellation for the running tab-wide key-test batch (Stop button).</summary>
    public void CancelKeyTests()
    {
        try { _keyTestCts?.Cancel(); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Providers key test cancellation failed."); }
    }

    /// <summary>Cancellation for the running tab-wide model-test batch (Stop button).</summary>
    public void CancelModelTests()
    {
        try { _modelTestCts?.Cancel(); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Providers model test cancellation failed."); }
    }

    /// <summary>
    /// Tests EVERY key of EVERY provider sequentially, with live progress
    /// (IsTestingKeys / TestCompleted / TestTotal / TestingLabel) and Stop
    /// support. Cards reload afterwards so ✓/✕/? counters repaint in place.
    /// </summary>
    public async Task TestAllKeysAsync()
    {
        _keyTestCts?.Cancel();
        _keyTestCts?.Dispose();
        _keyTestCts = new CancellationTokenSource();
        CancellationToken ct = _keyTestCts.Token;
        IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
        IApiKeyTester tester = _services.GetRequiredService<IApiKeyTester>();
        IProxySelector selector = _services.GetRequiredService<IProxySelector>();
        IReadOnlyList<Provider> providers = await db.Providers.GetAllEnabledAsync(ct).ConfigureAwait(false);
        List<(Provider Provider, ApiKey Key)> targets = new();
        foreach (Provider provider in providers)
        {
            IReadOnlyList<ApiKey> keys = await db.ApiKeys.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
            foreach (ApiKey key in keys)
                targets.Add((provider, key));
        }
        if (targets.Count == 0) return;
        await App.RunOnUIThreadAsync(() =>
        {
            IsTestingKeys = true;
            OnPropertyChanged(nameof(IsBulkTesting));
            TestCompleted = 0;
            TestTotal = targets.Count;
            TestingLabel = string.Empty;
        }).AsTask();
        int done = 0;
        try
        {
            foreach ((Provider provider, ApiKey key) in targets)
            {
                ct.ThrowIfCancellationRequested();
                await App.RunOnUIThreadAsync(() =>
                    TestingLabel = $"Testing key '{key.Label}' ({provider.DisplayName})… ({done + 1}/{targets.Count})").AsTask();
                try
                {
                    ProxySelection selection = await selector.ResolveForProviderAsync(provider.Id, ct).ConfigureAwait(false);
                    TestOutcome outcome = await tester.TestApiKeyAsync(provider, key, selection.Proxy, ct).ConfigureAwait(false);
                    key.UpdateTestResult(outcome.Status, outcome.Latency, outcome.SanitizedErrorMessage);
                    await db.ApiKeys.UpdateAsync(key, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); throw; }
                catch (Exception ex) { Serilog.Log.Warning(ex, "Tab-wide key test failed for '{Label}'.", key.Label); }
                finally
                {
                    done++;
                    int d = done;
                    await App.RunOnUIThreadAsync(() => TestCompleted = d).AsTask();
                }
            }
        }
        catch (OperationCanceledException)
        {
            Serilog.Log.Information("Providers tab key tests cancelled by user.");
        }
        finally
        {
            await App.RunOnUIThreadAsync(() =>
            {
                IsTestingKeys = false;
                OnPropertyChanged(nameof(IsBulkTesting));
                TestingLabel = string.Empty;
            }).AsTask();
            await LoadAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Tests EVERY model of EVERY provider sequentially, with live progress and
    /// Stop support. Cards reload afterwards so working-model counts repaint.
    /// </summary>
    public async Task TestAllModelsAsync()
    {
        _modelTestCts?.Cancel();
        _modelTestCts?.Dispose();
        _modelTestCts = new CancellationTokenSource();
        CancellationToken ct = _modelTestCts.Token;
        IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
        IModelTester tester = _services.GetRequiredService<IModelTester>();
        IProxySelector selector = _services.GetRequiredService<IProxySelector>();
        IReadOnlyList<Provider> providers = await db.Providers.GetAllEnabledAsync(ct).ConfigureAwait(false);
        List<(Provider Provider, ApiKey? Key, ProviderModel Model)> targets = new();
        foreach (Provider provider in providers)
        {
            IReadOnlyList<ProviderModel> models = await db.Models.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
            if (models.Count == 0) continue;
            IReadOnlyList<ApiKey> keys = await db.ApiKeys.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
            ApiKey? firstKey = keys.Count > 0 ? keys[0] : null;
            foreach (ProviderModel model in models)
                targets.Add((provider, firstKey, model));
        }
        if (targets.Count == 0) return;
        await App.RunOnUIThreadAsync(() =>
        {
            IsTestingModels = true;
            OnPropertyChanged(nameof(IsBulkTesting));
            TestCompleted = 0;
            TestTotal = targets.Count;
            TestingLabel = string.Empty;
        }).AsTask();
        int done = 0;
        try
        {
            foreach ((Provider provider, ApiKey? key, ProviderModel model) in targets)
            {
                ct.ThrowIfCancellationRequested();
                await App.RunOnUIThreadAsync(() =>
                    TestingLabel = $"Testing model '{model.ModelId}' ({provider.DisplayName})… ({done + 1}/{targets.Count})").AsTask();
                try
                {
                    ProxySelection selection = await selector.ResolveForProviderAsync(provider.Id, ct).ConfigureAwait(false);
                    TestOutcome outcome = await tester.TestModelAsync(provider, key, model.ModelId, selection.Proxy, ct).ConfigureAwait(false);
                    model.UpdateTestResult(outcome.Status, outcome.Latency.Value, outcome.SanitizedErrorMessage);
                    await db.Models.UpdateAsync(model, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); throw; }
                catch (Exception ex) { Serilog.Log.Warning(ex, "Tab-wide model test failed for '{Model}'.", model.ModelId); }
                finally
                {
                    done++;
                    int d = done;
                    await App.RunOnUIThreadAsync(() => TestCompleted = d).AsTask();
                }
            }
        }
        catch (OperationCanceledException)
        {
            Serilog.Log.Information("Providers tab model tests cancelled by user.");
        }
        finally
        {
            await App.RunOnUIThreadAsync(() =>
            {
                IsTestingModels = false;
                OnPropertyChanged(nameof(IsBulkTesting));
                TestingLabel = string.Empty;
            }).AsTask();
            await LoadAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    public async Task DeleteAsync(ProviderCardViewModel card, CancellationToken ct)
    {
        // Resolve everything needed for messages BEFORE any await that could
        // throw (strict ordering; see NOTE 2 in LoadAsync).
        IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
        Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
            _services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
        Guid providerId = card.Provider.Id;
        string doomedName = card.Provider.DisplayName;
        string doomedUrl = card.Provider.BaseUrl.OriginalValue;
        Guid doomedId = card.Provider.Id;

        // NOTE 2: never touch an ObservableCollection off the UI thread.
        // Loading first captures a snapshot, so even rows loaded on a worker
        // thread are safe — but Remove() MUST be marshalled (COMException
        // 0x8001010E in the logs when it isn't).
        IReadOnlyList<ApiKey> keys = await db.ApiKeys.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
        foreach (ApiKey key in keys)
        {
            if (string.IsNullOrEmpty(key.StorageReference)) continue;
            try { await storage.For(key.StorageBackend).DeleteSecretAsync(key.StorageReference, ct).ConfigureAwait(false); }
            catch { }
        }
        await db.Providers.DeleteAsync(providerId, ct).ConfigureAwait(false);
        // VERIFY: the row must actually be gone (guards against silent
        // no-op deletes — e.g. id mismatch — which previously looked like
        // "delete did nothing, second attempt worked").
        bool stillThere = await db.Providers.ExistsAsync(providerId, ct).ConfigureAwait(false);
        if (stillThere)
        {
            Serilog.Log.Error("Provider delete VERIFY FAILED for '{Name}' ({Id}) — row still in DB.", doomedName, providerId);
            throw new InvalidOperationException($"Could not delete '{doomedName}' — it is still in the database.");
        }
        try
        {
            Core.Application.Abstractions.Security.IProviderTxtStore txt =
                _services.GetRequiredService<Core.Application.Abstractions.Security.IProviderTxtStore>();
            await txt.DeleteProviderFilesAsync(doomedId, doomedName, doomedUrl, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Provider txt cleanup failed for '{Name}'.", doomedName);
        }
        await App.RunOnUIThreadAsync(() =>
        {
            // Remove BY ID (not by reference): if the list reloaded between
            // dialog-open and confirm, the old card instance is stale and
            // Remove(card) silently returns false — leaving a ghost row.
            List<ProviderCardViewModel> doomed = Providers.Where(c => c.Provider.Id == providerId).ToList();
            foreach (ProviderCardViewModel d in doomed)
                Providers.Remove(d);
            if (doomed.Count == 0)
                Serilog.Log.Warning("Provider '{Name}' deleted from DB but no matching card was in the list — reconciling.", doomedName);
            TotalCount = Math.Max(0, TotalCount - doomed.Count);
            OnPropertyChanged(nameof(Providers));
        }).AsTask();
    }

    public async Task CopyBaseUrlAsync(ProviderCardViewModel card)
    {
        IClipboardFormatter formatter = _services.GetRequiredService<IClipboardFormatter>();
        await CopyToClipboardAsync(formatter.FormatBaseUrl(card.Provider));
    }

    public async Task CopyAllKeysAsync(ProviderCardViewModel card, CancellationToken ct)
    {
        IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
        ISecretResolver secrets = _services.GetRequiredService<ISecretResolver>();
        IClipboardFormatter formatter = _services.GetRequiredService<IClipboardFormatter>();

        IReadOnlyList<ApiKey> keys = await db.ApiKeys.GetAllByProviderAsync(card.Provider.Id, ApiKeyStatus.Active, ct).ConfigureAwait(false);
        List<string> plainKeys = new();
        foreach (ApiKey key in keys)
        {
            string? plain = await secrets.RevealApiKeySecretAsync(key, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(plain)) plainKeys.Add(plain);
        }
        if (plainKeys.Count > 0)
            await CopyToClipboardAsync(formatter.FormatAllKeys(card.Provider, plainKeys));
    }

    internal static Task CopyToClipboardAsync(string text)
    {
        return App.RunOnUIThreadAsync(() =>
        {
            Windows.ApplicationModel.DataTransfer.DataPackage package = new();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }).AsTask();
    }

    /// <summary>
    /// Re-reads ONE provider's counters from the DB and swaps its card in
    /// place (no full reload, no scroll jump). Called after single key/model
    /// tests in the detail page so the card badges repaint immediately.
    /// </summary>
    public async Task RefreshCardAsync(Guid providerId, CancellationToken ct = default)
    {
        try
        {
            IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
            Provider? provider = await db.Providers.GetByIdAsync(providerId, ct: ct).ConfigureAwait(false);
            if (provider == null) return;
            IReadOnlyList<ApiKey> keys = await db.ApiKeys.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
            IReadOnlyList<ProviderModel> models = await db.Models.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
            bool hasNote = false;
            try
            {
                ProviderNote? note = await db.Notes.GetByProviderAsync(providerId, ct).ConfigureAwait(false);
                hasNote = HasSavedNote(note?.RtfContent);
            }
            catch { }
            ProviderCardViewModel fresh = new()
            {
                Provider = provider,
                KeyCount = keys.Count,
                WorkingKeys = keys.Count(k => k.LastTestStatus == TestStatus.Success),
                FailedKeys = keys.Count(k => k.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut),
                UntestedKeys = keys.Count(k => k.LastTestStatus == null),
                ModelCount = models.Count,
                WorkingModels = models.Count(m => m.LastTestStatus == TestStatus.Success),
                FailedModels = models.Count(m => m.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut),
                UntestedModels = models.Count(m => m.LastTestStatus == null),
                HasNote = hasNote
            };
            await App.RunOnUIThreadAsync(() =>
            {
                for (int i = 0; i < Providers.Count; i++)
                {
                    if (Providers[i].Provider.Id == providerId)
                    {
                        fresh.CardNumber = Providers[i].CardNumber;
                        Providers[i] = fresh;
                        Serilog.Log.Information("Card refreshed: {Name} keys={K} ok={Ok} fail={Fail} untested={U} note={Note}.",
                            fresh.DisplayName, fresh.KeyCount, fresh.WorkingKeys, fresh.FailedKeys, fresh.UntestedKeys, fresh.HasNote);
                        break;
                    }
                }
            }).AsTask();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Card refresh failed.");
        }
    }

    /// <summary>Navigates to the provider detail page. Returns false (instead of
    /// failing silently) when the frame is missing or Navigate rejects.</summary>
    public Task<bool> ShowKeysAsync(ProviderCardViewModel card)
    {
        try
        {
            // NOTE: MainWindow.Content is the NavigationView itself (not a Grid) —
            // navigate via the window's NavFrame accessor.
            Frame? frame = App.MainWindow?.NavFrame;
            if (frame == null)
            {
                Serilog.Log.Warning("ShowKeysAsync: ContentFrame not found — navigation skipped.");
                StatusMessage = "Could not open this provider — navigation frame not found.";
                return Task.FromResult(false);
            }
            Serilog.Log.Information("Navigating to detail for '{Name}'.", card.DisplayName);
            bool ok = frame.Navigate(typeof(Views.ProviderDetailPage), card.Provider.Id);
            Serilog.Log.Information("Navigate to detail for '{Name}' returned {Result} (now showing: {Current}).",
                card.DisplayName, ok, frame.CurrentSourcePageType?.Name ?? "(none)");
            if (!ok)
                StatusMessage = $"Could not open '{card.DisplayName}' — navigation was rejected.";
            return Task.FromResult(ok);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "ShowKeysAsync failed for '{Name}'.", card.DisplayName);
            StatusMessage = $"Could not open '{card.DisplayName}': {ex.Message}";
        }
        return Task.FromResult(false);
    }
}
