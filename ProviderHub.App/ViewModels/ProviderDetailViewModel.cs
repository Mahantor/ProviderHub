using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.App.ViewModels;

public partial class ProviderModelRowViewModel : ObservableObject
{
    public required ProviderModel Model { get; init; }
    public string ModelId => Model.ModelId;
    public string? DisplayName => Model.DisplayName;
    public bool IsSynced => Model.IsSynced;
    public bool IsEnabled => Model.IsEnabled;
    public bool SupportsVision => Model.SupportsVision;
    public bool IsFree => Model.IsFree;
    public bool IsHidden => Model.IsHidden;
    public string Source => Model.IsSynced ? "Synced" : "Manual";

    /// <summary>
    /// Source badge colors: Manual = accent fill (white text);
    /// Synced = light blue fill with dark-blue text for contrast. NOTE: applied as
    /// LOCAL Border/TextBlock values (not the shared PillBadgeStyle) so no
    /// other badge in the app is affected.
    /// </summary>
    public string SourceBadgeBackground => Model.IsSynced ? "#D0E8FF" : "#0078D4";
    public string SourceBadgeForeground => Model.IsSynced ? "#0B3D91" : "#FFFFFF";

    [ObservableProperty] private string? testStatus;
    [ObservableProperty] private string? testLatency;
    [ObservableProperty] private string? testError;
    [ObservableProperty] private bool isTesting;

    // Transient "just imported" badge — shown for a few seconds after SyncModels,
    // then fades so only real test results remain visible.
    [ObservableProperty] private bool showFreshBadge;

    /// <summary>Badge text: Synced (fresh) · Available · Not Available · empty when untested.</summary>
    public string AvailabilityBadgeText
    {
        get
        {
            if (Model.LastTestStatus == null)
                return ShowFreshBadge && Model.IsSynced ? "Synced" : string.Empty;
            // NOTE: fully-qualified enum — the generated TestStatus string property shadows the enum name.
            return Model.LastTestStatus switch
            {
                ProviderHub.Core.Domain.Enums.TestStatus.Success => "Available",
                ProviderHub.Core.Domain.Enums.TestStatus.Failed or ProviderHub.Core.Domain.Enums.TestStatus.TimedOut => "Not Available",
                ProviderHub.Core.Domain.Enums.TestStatus.Warning => "Warning",
                ProviderHub.Core.Domain.Enums.TestStatus.Skipped => "Skipped",
                _ => string.Empty
            };
        }
    }

    /// <summary>Badge color hex: blue (fresh) · green · red · amber.</summary>
    public string AvailabilityBadgeColor => Model.LastTestStatus switch
    {
        null => "#0078D4",
        ProviderHub.Core.Domain.Enums.TestStatus.Success => "#108510",
        ProviderHub.Core.Domain.Enums.TestStatus.Failed or ProviderHub.Core.Domain.Enums.TestStatus.TimedOut => "#C42B1C",
        _ => "#8A7511"
    };

    public bool HasAvailabilityBadge => AvailabilityBadgeText.Length > 0;

    /// <summary>Ping next to the badge: "128 ms" when tested, empty otherwise.</summary>
    public string AvailabilityLatencyText => Model.LastLatencyMs.HasValue ? $"{Model.LastLatencyMs} ms" : string.Empty;

    /// <summary>Failure cause under the row (smaller red text). Hidden on success/untested.</summary>
    public string? AvailabilityErrorText => Model.LastTestStatus is ProviderHub.Core.Domain.Enums.TestStatus.Failed or ProviderHub.Core.Domain.Enums.TestStatus.TimedOut or ProviderHub.Core.Domain.Enums.TestStatus.Warning
        ? FriendlyFailureCause(Model.LastTestError)
        : null;

    public bool HasAvailabilityError => !string.IsNullOrEmpty(AvailabilityErrorText);

    /// <summary>Maps raw probe failures to the user-facing cause they asked for.</summary>
    private static string FriendlyFailureCause(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Unavailable.";
        string r = raw.Trim();
        string low = r.ToLowerInvariant();
        if (low.Contains("404") || low.Contains("not found"))
            return "Model not found on this provider.";
        if (low.Contains("401") || low.Contains("403") || low.Contains("auth"))
            return "Provider refused this key (auth).";
        if (low.Contains("429") || low.Contains("rate"))
            return "Rate limited — try again later.";
        if (low.Contains("402") || low.Contains("credit") || low.Contains("quota") || low.Contains("balance") || low.Contains("insufficient"))
            return "Out of credit / quota.";
        if (low.Contains("dns") || low.Contains("resolve") || low.Contains("network") || low.Contains("timed out") || low.Contains("timeout") || low.Contains("tls") || low.Contains("ssl"))
            return "Network unreachable (sanctions/VPN?).";
        return r.Length > 160 ? r[..157] + "…" : r;
    }

    private bool _isSelected;

    /// <summary>Multi-select flag — notifies the owner list so the toggle label stays correct.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SelectionChanged;

    /// <summary>Hidden rows render grayed with an eye-off affordance.</summary>
    public double RowOpacity => Model.IsHidden ? 0.45 : 1.0;

    /// <summary>
    /// Action glyph (what the button WILL do): hidden model → plain eye
    /// (E890 "View": click to show); visible model → crossed eye (E7B3
    /// "RedEye": click to hide). Verified against Segoe MDL2 Assets docs.
    /// </summary>
    public string VisibilityGlyph => Model.IsHidden ? "\uE890" : "\uE7B3";
    public string VisibilityLabel => Model.IsHidden ? "Unhide" : "Hide";

    public void RefreshTestState()
    {
        OnPropertyChanged(nameof(IsHidden));
        OnPropertyChanged(nameof(RowOpacity));
        OnPropertyChanged(nameof(VisibilityGlyph));
        OnPropertyChanged(nameof(VisibilityLabel));
        OnPropertyChanged(nameof(AvailabilityBadgeText));
        OnPropertyChanged(nameof(AvailabilityBadgeColor));
        OnPropertyChanged(nameof(HasAvailabilityBadge));
        OnPropertyChanged(nameof(AvailabilityLatencyText));
        OnPropertyChanged(nameof(AvailabilityErrorText));
        OnPropertyChanged(nameof(HasAvailabilityError));
    }
}

/// <summary>Row wrapper for one extra (tagged) Base URL shown in the Base URLs tab.</summary>
public partial class ProviderBaseUrlRowViewModel : ObservableObject
{
    public required ProviderBaseUrl Entry { get; init; }
    public string Url => Entry.Url.OriginalValue;
    public string? Tag => Entry.Tag;
    public bool HasTag => !string.IsNullOrWhiteSpace(Entry.Tag);
    public string DisplayLabel => Entry.DisplayLabel;

    public void Refresh()
    {
        OnPropertyChanged(nameof(Url));
        OnPropertyChanged(nameof(Tag));
        OnPropertyChanged(nameof(HasTag));
        OnPropertyChanged(nameof(DisplayLabel));
    }
}

/// <summary>
/// ViewModel for the provider detail page: key list + bulk key paste
/// + model catalog with auto-import from the provider and per-model testing.
/// </summary>
public partial class ProviderDetailViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    public ObservableCollection<ApiKeyRowViewModel> Keys { get; } = new();
    public ObservableCollection<ProviderModelRowViewModel> Models { get; } = new();
    public ObservableCollection<ProviderBaseUrlRowViewModel> BaseUrls { get; } = new();
    public ObservableCollection<string> DetectedLinks { get; } = new();

    public Guid ProviderId { get; set; }
    public string ProviderTitle { get; set; } = "Provider";
    public string ProviderUrl { get; set; } = string.Empty;

    [ObservableProperty] private string primaryTag = string.Empty;

    /// <summary>True when the primary URL carries a user tag (drives the badge visibility).</summary>
    public bool HasPrimaryTag => !string.IsNullOrWhiteSpace(PrimaryTag);

    partial void OnPrimaryTagChanged(string value) => OnPropertyChanged(nameof(HasPrimaryTag));

    [ObservableProperty] private bool isBusy;

    private string _statusMessage = string.Empty;

    /// <summary>
    /// Status text bound by compiled x:Bind. MUST always change on the UI thread —
    /// compiled bindings touch the TextBlock synchronously and crash (0x8001010E)
    /// when the property changes on a background thread. The setter marshals itself.
    /// </summary>
    public string StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (App.UiDispatcher?.HasThreadAccess == false)
            {
                string captured = value;
                _ = App.RunOnUIThreadAsync(() => StatusMessage = captured).AsTask();
                return;
            }
            if (_statusMessage != value)
            {
                _statusMessage = value;
                OnPropertyChanged();
            }
        }
    }
    [ObservableProperty] private int workingKeys;
    [ObservableProperty] private int failedKeys;
    [ObservableProperty] private int untestedKeys;

    // Bulk paste state
    [ObservableProperty] private string bulkKeyText = string.Empty;
    [ObservableProperty] private string bulkKeyResult = string.Empty;
    [ObservableProperty] private bool validateWhileAdding;

    // Clipboard Grabber: when on, every clipboard text change is appended as a key.
    [ObservableProperty] private bool isGrabberOn;
    [ObservableProperty] private string grabberStatus = string.Empty;

    // Provider note (RTF stored in DB; bound to nothing directly — code-behind loads/saves the RichEditBox).
    [ObservableProperty] private string noteRtf = string.Empty;
    [ObservableProperty] private int detectedLinkCount;

    // Bulk progress: key/model testing shows live progress + which item is under test.
    [ObservableProperty] private bool isTestingKeys;
    [ObservableProperty] private bool isTestingModels;
    [ObservableProperty] private int testCompleted;
    [ObservableProperty] private int testTotal;
    [ObservableProperty] private string testingLabel = string.Empty;

    // Live model counters (mirror of the key counters above the list).
    [ObservableProperty] private int workingModels;
    [ObservableProperty] private int failedModels;
    [ObservableProperty] private int untestedModels;

    // Multi-select state (keys)
    [ObservableProperty] private int selectedKeyCount;
    [ObservableProperty] private bool hasKeySelection;
    [ObservableProperty] private bool isAllSelected;
    [ObservableProperty] private string selectAllLabel = "Select All";

    // Multi-select state (models)
    [ObservableProperty] private int selectedModelCount;
    [ObservableProperty] private bool hasModelSelection;
    [ObservableProperty] private bool isAllModelsSelected;
    [ObservableProperty] private string modelSelectAllLabel = "Select All";

    private CancellationTokenSource? _freshBadgeCts;

    /// <summary>
    /// Shows the transient "Synced" badge on freshly imported untested models,
    /// then hides it after a few seconds so only real test results remain.
    /// </summary>
    private void FlashFreshBadges()
    {
        _freshBadgeCts?.Cancel();
        _freshBadgeCts?.Dispose();
        _freshBadgeCts = new CancellationTokenSource();
        CancellationToken token = _freshBadgeCts.Token;
        foreach (ProviderModelRowViewModel row in AllModelRows())
        {
            if (row.Model.LastTestStatus == null)
                row.ShowFreshBadge = true;
            row.RefreshTestState();
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                await App.RunOnUIThreadAsync(() =>
                {
                    foreach (ProviderModelRowViewModel row in AllModelRows())
                    {
                        row.ShowFreshBadge = false;
                        row.RefreshTestState();
                    }
                }).AsTask().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer import — the new batch owns the badges now.
            }
        }, token);
    }

    /// <summary>When on, "Test All Models" parks failed models as hidden (grayed) instead of deleting them.</summary>
    [ObservableProperty] private bool autoHideFailedModels;

    public ProviderDetailViewModel(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    private IUnitOfWork Db => _services.GetRequiredService<IUnitOfWork>();

    /// <summary>
    /// Best-effort refresh of this provider's card badges (keys/models/note
    /// counters) on the Providers list. The list page is cached, so without
    /// this the card would show stale results after in-detail tests.
    /// </summary>
    private async Task RefreshCardAsync()
    {
        try
        {
            ProvidersViewModel list = _services.GetRequiredService<ProvidersViewModel>();
            await list.RefreshCardAsync(ProviderId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Detail card refresh failed.");
        }
    }

    /// <summary>
    /// Manually added models (IsSynced=false), shown FIRST with their own list
    /// and an "Imported Models" divider below separating the auto-imported rows.
    /// Detection uses the existing IsSynced data flag — manual rows were never
    /// synced, so no new column is needed.
    /// </summary>
    public ObservableCollection<ProviderModelRowViewModel> ManualModels { get; } = new();

    /// <summary>True when both groups are non-empty (drives the divider visibility).</summary>
    public bool HasBothModelGroups => ManualModels.Count > 0 && Models.Count > 0;

    /// <summary>
    /// All model rows across both groups (manual first, synced after) — use for
    /// counters, tests, selection and progress. The two ItemsControls bind to
    /// the individual lists; logic always sees the union.
    /// </summary>
    private IEnumerable<ProviderModelRowViewModel> AllModelRows()
    {
        foreach (ProviderModelRowViewModel row in ManualModels) yield return row;
        foreach (ProviderModelRowViewModel row in Models) yield return row;
    }

    /// <summary>
    /// Best-effort refresh of this provider's portable txt snapshot (Disabled
    /// backend only — the store itself no-ops in other modes). Call after any
    /// key add/delete so providers/*.txt never goes stale.
    /// </summary>
    private async Task RefreshTxtSnapshotAsync()
    {
        try
        {
            Core.Application.Abstractions.Security.IProviderTxtStore txt =
                _services.GetRequiredService<Core.Application.Abstractions.Security.IProviderTxtStore>();
            await txt.WriteProviderFileAsync(ProviderId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Provider txt snapshot refresh failed.");
        }
    }

    [RelayCommand]
    public async Task LoadKeysAsync(CancellationToken ct)
    {
        // NOTE: no IsBusy here — callers (bulk add, sync, tests) own the busy flag.
        // Setting it here would clear a parent operation's flag while it still runs.
        // Capture the provider id up-front: this ViewModel is a singleton shared
        // across navigations, so a later navigation must not retarget this load.
        Guid providerId = ProviderId;
        IReadOnlyList<ApiKey> keys = await Db.ApiKeys.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() =>
        {
            if (ProviderId != providerId) return; // navigated away mid-load — drop stale rows.
            // Unhook old rows (page is reused across providers) then hook the new ones,
            // so manual taps also flip the Select/Deselect toggle label instantly.
            foreach (ApiKeyRowViewModel old in Keys)
                old.SelectionChanged -= OnRowSelectionChanged;
            Keys.Clear();
            foreach (ApiKey key in keys)
            {
                ApiKeyRowViewModel row = new() { Key = key };
                row.SelectionChanged += OnRowSelectionChanged;
                Keys.Add(row);
            }
            RefreshKeyCounters();
            RefreshSelection();
            // Force compiled x:Bind ItemsSource/Count bindings to re-evaluate.
            OnPropertyChanged(nameof(Keys));
        }).AsTask();
    }

    /// <summary>Recomputes the header counters from the live rows (UI thread).</summary>
    private void RefreshKeyCounters()
    {
        WorkingKeys = Keys.Count(k => k.Key.LastTestStatus == TestStatus.Success);
        FailedKeys = Keys.Count(k => k.Key.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut);
        UntestedKeys = Keys.Count(k => k.Key.LastTestStatus == null);
    }

    [RelayCommand]
    public async Task LoadModelsAsync(CancellationToken ct)
    {
        // NOTE: no IsBusy here — callers (sync, tests) own the busy flag.
        // Capture the provider id up-front: this ViewModel is a singleton shared
        // across navigations, so a later navigation must not retarget this load.
        Guid providerId = ProviderId;
        IReadOnlyList<ProviderModel> models = await Db.Models.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() =>
        {
            if (ProviderId != providerId) return; // navigated away mid-load — drop stale rows.
            foreach (ProviderModelRowViewModel old in Models)
                old.SelectionChanged -= OnModelSelectionChanged;
            foreach (ProviderModelRowViewModel old in ManualModels)
                old.SelectionChanged -= OnModelSelectionChanged;
            Models.Clear();
            ManualModels.Clear();
            // Manual rows FIRST (own list), synced rows after — detection via
            // the existing IsSynced data flag (manual rows were never synced).
            foreach (ProviderModel model in models)
            {
                ProviderModelRowViewModel row = new() { Model = model };
                row.RefreshTestState();
                row.SelectionChanged += OnModelSelectionChanged;
                if (model.IsSynced)
                    Models.Add(row);
                else
                    ManualModels.Add(row);
            }
                RefreshModelSelection();
                RefreshModelCounters();
                // Force compiled x:Bind ItemsSource/Count bindings to re-evaluate so a
                // fresh import paints immediately (no tab-switch needed).
                OnPropertyChanged(nameof(Models));
                OnPropertyChanged(nameof(ManualModels));
                OnPropertyChanged(nameof(HasBothModelGroups));
            }).AsTask();
    }

    /// <summary>Recomputes the model header counters from the live rows (UI thread).</summary>
    private void RefreshModelCounters()
    {
        WorkingModels = AllModelRows().Count(m => m.Model.LastTestStatus == TestStatus.Success);
        FailedModels = AllModelRows().Count(m => m.Model.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut);
        UntestedModels = AllModelRows().Count(m => m.Model.LastTestStatus == null);
    }

    /// <summary>Bulk-add keys pasted one per line ("label|key" or "key").</summary>
    [RelayCommand]
    public async Task ImportBulkKeysAsync()
    {
        if (string.IsNullOrWhiteSpace(BulkKeyText)) return;
        IsBusy = true;
        BulkKeyResult = string.Empty;
        try
        {
            // Continue auto-numbering from the existing key count so labels never collide.
            IReadOnlyList<ApiKey> existing = await Db.ApiKeys.GetAllByProviderAsync(ProviderId).ConfigureAwait(false);
            int autoStart = existing.Count + 1;

            Core.Application.Services.BulkKeyParseResult parse = Core.Application.Services.BulkKeyParser.Parse(BulkKeyText, autoStart);
            Core.Application.Abstractions.Security.IFingerprintService fingerprints = _services.GetRequiredService<Core.Application.Abstractions.Security.IFingerprintService>();

            int created = 0, skipped = 0, failed = 0;
            List<string> keyErrors = new();

            foreach (Core.Application.Services.BulkKeyEntry entry in parse.Entries)
            {
                try
                {
                    Fingerprint fp = fingerprints.ComputeApiKeyFingerprint(entry.ApiKey);
                    if (await Db.ApiKeys.ExistsByFingerprintAsync(ProviderId, fp).ConfigureAwait(false))
                    {
                        skipped++;
                        continue;
                    }

                    // Optional live validation (OmniRoute bulkValidateKeys): probe /models with this key.
                    if (ValidateWhileAdding)
                    {
                        Provider? p = await Db.Providers.GetByIdAsync(ProviderId).ConfigureAwait(false);
                        if (p != null)
                        {
                            Core.Application.Abstractions.Providers.IProviderValidator validator =
                                _services.GetRequiredService<Core.Application.Abstractions.Providers.IProviderValidator>();
                            Core.Application.Abstractions.Providers.ProviderValidateResult vr =
                                await validator.ValidateAsync(p.BaseUrl, p.AdapterType, entry.ApiKey).ConfigureAwait(false);
                            if (!vr.Valid)
                            {
                                keyErrors.Add($"{entry.Label}: {vr.Error}");
                                failed++;
                                continue;
                            }
                        }
                    }

                    ApiKey key = ApiKey.Create(ProviderId, entry.Label, entry.ApiKey, fp);
                    await Db.ApiKeys.AddAsync(key).ConfigureAwait(false);
                    try
                    {
                        // Persist the plaintext to secure storage — without this the secret
                        // only lives in memory and is lost on reload, breaking copy/test/sync.
                        Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                            _services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
                        AppSettings settings = await Db.LoadOrCreateSettingsAsync().ConfigureAwait(false);
                        using ProtectedString ps = ProtectedString.FromPlaintext(entry.ApiKey);
                        (string storageRef, Core.Domain.Enums.SecureStorageBackend actualBackend) = await storage.StoreDefaultWithBackendAsync(
                            "ApiKey", key.Id, "secret", ps, settings.DefaultStorageBackend).ConfigureAwait(false);
                        key.AttachStorageReference(storageRef, actualBackend);
                        await Db.ApiKeys.UpdateAsync(key).ConfigureAwait(false);
                    }
                    catch (Exception storeEx)
                    {
                        keyErrors.Add($"{entry.Label}: saved, but secret storage failed ({storeEx.Message})");
                    }
                    created++;
                }
                catch (Exception ex)
                {
                    failed++;
                    keyErrors.Add($"{entry.Label}: {ex.Message}");
                }
            }

            string summary = $"Added {created} · skipped {skipped} duplicates · failed {failed}"
                + (keyErrors.Count > 0 ? "\n" + string.Join("\n", keyErrors.Take(10)) : string.Empty)
                + (keyErrors.Count > 10 ? $"\n… {keyErrors.Count - 10} more" : string.Empty)
                + (parse.Warnings.Count > 0 ? "\n" + string.Join("\n", parse.Warnings.Take(5)) : string.Empty)
                + (parse.Entries.Count == 0 ? "\nNo keys were parsed from the input." : string.Empty);

            await App.RunOnUIThreadAsync(() => BulkKeyResult = summary).AsTask();
            await App.RunOnUIThreadAsync(() => BulkKeyText = string.Empty).AsTask();
            await LoadKeysAsync(CancellationToken.None);
            await RefreshTxtSnapshotAsync().ConfigureAwait(false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Auto-imports the model list from the provider's /models endpoint.</summary>
    [RelayCommand]
    public async Task SyncModelsAsync()
    {
        IsBusy = true;
        StatusMessage = string.Empty;
        try
        {
            Provider? provider = await Db.Providers.GetByIdAsync(ProviderId).ConfigureAwait(false);
            if (provider == null) return;

            Core.Application.Abstractions.Providers.IModelSyncService sync = _services.GetRequiredService<Core.Application.Abstractions.Providers.IModelSyncService>();
            Core.Application.Abstractions.Providers.ModelSyncResult result = await sync.SyncAsync(provider, removeStale: false).ConfigureAwait(false);

            StatusMessage = result.Success
                ? $"Synced {result.DiscoveredModels.Count} models — new: {result.AddedCount}, updated: {result.UpdatedCount}"
                : (result.Error ?? "Sync failed.")
                    + (result.Error != null && result.Error.Contains("No stored secret", StringComparison.OrdinalIgnoreCase)
                        ? "\nKeys saved before this fix have no stored secret — please re-add them via Bulk add."
                        : string.Empty);
            await LoadModelsAsync(CancellationToken.None);
            // Transient "Synced" badges on the fresh rows, auto-fading after 5s.
            await App.RunOnUIThreadAsync(() => FlashFreshBadges()).AsTask();
            Serilog.Log.Information("SyncModels finished: list now holds {Rows} rows for '{Name}'.",
                Models.Count, provider.DisplayName);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Tests every enabled model, with live per-row progress.</summary>
    [RelayCommand]
    public async Task TestAllModelsAsync()
    {
        List<ProviderModelRowViewModel> targets = AllModelRows().Where(r => r.IsEnabled).ToList();
        if (targets.Count == 0) return;
        await RunModelTestBatchAsync(targets).ConfigureAwait(false);
    }

    /// <summary>Cancellation for the running model-test batch (Stop button).</summary>
    private CancellationTokenSource? _modelTestCts;

    public void CancelModelTests()
    {
        try { _modelTestCts?.Cancel(); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Model test cancellation failed."); }
    }

    /// <summary>
    /// Shared batch runner for model tests (all / selected). On completion, failed
    /// models are parked as hidden (grayed) when <see cref="AutoHideFailedModels"/> is on.
    /// </summary>
    private async Task RunModelTestBatchAsync(List<ProviderModelRowViewModel> targets)
    {
        _modelTestCts?.Cancel();
        _modelTestCts?.Dispose();
        _modelTestCts = new CancellationTokenSource();
        CancellationToken ct = _modelTestCts.Token;
        IsBusy = true;
        try
        {
            Provider? provider = await Db.Providers.GetByIdAsync(ProviderId).ConfigureAwait(false);
            if (provider == null) return;
            IReadOnlyList<ApiKey> keys = await Db.ApiKeys.GetAllByProviderAsync(ProviderId, ApiKeyStatus.Active).ConfigureAwait(false);
            ApiKey? key = keys.Count > 0 ? keys[0] : null;
            Core.Application.Abstractions.Providers.IModelTester tester = _services.GetRequiredService<Core.Application.Abstractions.Providers.IModelTester>();

            await App.RunOnUIThreadAsync(() =>
            {
                IsTestingModels = true;
                TestCompleted = 0;
                TestTotal = targets.Count;
            }).AsTask();
            int done = 0;
            foreach (ProviderModelRowViewModel row in targets.ToList())
            {
                ct.ThrowIfCancellationRequested();
                if (!row.IsEnabled) continue;
                await App.RunOnUIThreadAsync(() =>
                {
                    row.IsTesting = true;
                    TestingLabel = $"Testing '{row.ModelId}'… ({done + 1}/{targets.Count})";
                }).AsTask();
                try
                {
                    TestOutcome outcome = await tester.TestModelAsync(provider, key, row.ModelId, null, ct).ConfigureAwait(false);
                    row.Model.UpdateTestResult(outcome.Status, outcome.Latency.Value, outcome.SanitizedErrorMessage);
                    if (AutoHideFailedModels && outcome.Status is TestStatus.Failed or TestStatus.TimedOut)
                        row.Model.SetHidden(true);
                    await Db.Models.UpdateAsync(row.Model).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Stop pressed: keep already-tested results, drop the rest.
                    ct.ThrowIfCancellationRequested();
                    throw;
                }
                finally
                {
                    done++;
                    int d = done;
                    await App.RunOnUIThreadAsync(() =>
                    {
                        row.IsTesting = false;
                        row.RefreshTestState();
                        RefreshModelCounters();
                        TestCompleted = d;
                    }).AsTask();
                }
            }
            // No summary message here (per user request) — the live counters and
            // per-row badges already show the outcome.
        }
        catch (OperationCanceledException)
        {
            // Stop pressed by the user — tested rows keep their results; the
            // progress section hides via the finally below.
            Serilog.Log.Information("Model test batch cancelled by user.");
        }
        finally
        {
            IsBusy = false;
            await App.RunOnUIThreadAsync(() =>
            {
                foreach (ProviderModelRowViewModel row in AllModelRows())
                    row.IsTesting = false;
                IsTestingModels = false;
                TestingLabel = string.Empty;
            }).AsTask();
            await RefreshCardAsync().ConfigureAwait(false);
        }
    }

    public async Task TestSingleModelAsync(ProviderModelRowViewModel row)
    {
        Provider? provider = await Db.Providers.GetByIdAsync(ProviderId).ConfigureAwait(false);
        if (provider == null) return;
        IReadOnlyList<ApiKey> keys = await Db.ApiKeys.GetAllByProviderAsync(ProviderId, ApiKeyStatus.Active).ConfigureAwait(false);
        ApiKey? key = keys.Count > 0 ? keys[0] : null;
        Core.Application.Abstractions.Providers.IModelTester tester = _services.GetRequiredService<Core.Application.Abstractions.Providers.IModelTester>();

        await App.RunOnUIThreadAsync(() => row.IsTesting = true).AsTask();
        try
        {
            TestOutcome outcome;
            try
            {
                outcome = await tester.TestModelAsync(provider, key, row.ModelId, null).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await App.RunOnUIThreadAsync(() => StatusMessage = $"Test failed: {ex.Message}").AsTask();
                return;
            }
            row.Model.UpdateTestResult(outcome.Status, outcome.Latency.Value, outcome.SanitizedErrorMessage);
            await Db.Models.UpdateAsync(row.Model).ConfigureAwait(false);
            await App.RunOnUIThreadAsync(() =>
            {
                row.RefreshTestState();
                StatusMessage = outcome.Status == ProviderHub.Core.Domain.Enums.TestStatus.Success
                    ? $"Model '{row.ModelId}' is available ({outcome.Latency.Value} ms)."
                    : $"Model '{row.ModelId}': {outcome.SanitizedErrorMessage ?? outcome.Status.ToString()}";
            }).AsTask();
        }
        finally
        {
            await App.RunOnUIThreadAsync(() => row.IsTesting = false).AsTask();
            await RefreshCardAsync().ConfigureAwait(false);
        }
    }

    public async Task AddManualModelAsync(string modelId, string? displayName, bool supportsVision, bool isFree)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return;
        if (await Db.Models.ExistsAsync(ProviderId, modelId.Trim()).ConfigureAwait(false))
        {
            StatusMessage = $"'{modelId}' already exists.";
            return;
        }
        ProviderModel model = ProviderModel.CreateManual(ProviderId, modelId.Trim(), string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(), "chat", supportsVision, isFree, null);
        await Db.Models.AddAsync(model).ConfigureAwait(false);
        await LoadModelsAsync(CancellationToken.None);
        await RefreshTxtSnapshotAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Bulk-adds manual models, one ID per line. Skips blanks, in-input
    /// duplicates and rows that already exist. Reports "N added, M skipped".
    /// </summary>
    public async Task AddManualModelsAsync(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return;
        List<string> ids = rawText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(id => id.Trim())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (ids.Count == 0) return;
        int added = 0, skipped = 0;
        foreach (string id in ids)
        {
            if (await Db.Models.ExistsAsync(ProviderId, id).ConfigureAwait(false))
            {
                skipped++;
                continue;
            }
            ProviderModel model = ProviderModel.CreateManual(ProviderId, id, null, "chat", false, false, null);
            await Db.Models.AddAsync(model).ConfigureAwait(false);
            added++;
        }
        await LoadModelsAsync(CancellationToken.None);
        StatusMessage = skipped > 0
            ? $"{added} model(s) added, {skipped} duplicate(s) skipped."
            : $"{added} model(s) added.";
        await RefreshTxtSnapshotAsync().ConfigureAwait(false);
    }

    public async Task DeleteModelAsync(ProviderModelRowViewModel row)
    {
        await Db.Models.DeleteAsync(row.Model.Id).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() =>
        {
            row.SelectionChanged -= OnModelSelectionChanged;
            Models.Remove(row);
            ManualModels.Remove(row);
            RefreshModelSelection();
            OnPropertyChanged(nameof(Models));
            OnPropertyChanged(nameof(ManualModels));
            OnPropertyChanged(nameof(HasBothModelGroups));
        }).AsTask();
        await RefreshTxtSnapshotAsync().ConfigureAwait(false);
    }

    public void RefreshModelSelection()
    {
        int selected = AllModelRows().Count(m => m.IsSelected);
        SelectedModelCount = selected;
        HasModelSelection = selected > 0;
        // Toggle rule: Deselect All ONLY when every row is on; otherwise Select All.
        int total = ManualModels.Count + Models.Count;
        bool all = total > 0 && selected == total;
        IsAllModelsSelected = all;
        ModelSelectAllLabel = all ? "Deselect All" : "Select All";
    }

    private void OnModelSelectionChanged(object? sender, EventArgs e) => RefreshModelSelection();

    public void ToggleSelectAllModels() => SetAllModelsSelected(!IsAllModelsSelected);

    public void SetAllModelsSelected(bool selected)
    {
        foreach (ProviderModelRowViewModel row in AllModelRows())
            row.IsSelected = selected;
        RefreshModelSelection();
    }

    /// <summary>Bulk-deletes all selected models.</summary>
    public async Task<int> DeleteSelectedModelsAsync()
    {
        List<ProviderModelRowViewModel> selected = AllModelRows().Where(m => m.IsSelected).ToList();
        if (selected.Count == 0) return 0;
        IsBusy = true;
        try
        {
            foreach (ProviderModelRowViewModel row in selected)
                await Db.Models.DeleteAsync(row.Model.Id).ConfigureAwait(false);
            await LoadModelsAsync(CancellationToken.None).ConfigureAwait(false);
            await RefreshTxtSnapshotAsync().ConfigureAwait(false);
            return selected.Count;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Tests every selected model, with live per-row progress.</summary>
    [RelayCommand]
    public async Task TestSelectedModelsAsync()
    {
        List<ProviderModelRowViewModel> targets = AllModelRows().Where(m => m.IsSelected && m.IsEnabled).ToList();
        if (targets.Count == 0) return;
        await RunModelTestBatchAsync(targets).ConfigureAwait(false);
    }

    /// <summary>Toggles the hidden flag of one row (grayed, kept in DB).</summary>
    public async Task ToggleModelHiddenAsync(ProviderModelRowViewModel row)
    {
        row.Model.SetHidden(!row.Model.IsHidden);
        await Db.Models.UpdateAsync(row.Model).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() => row.RefreshTestState()).AsTask();
    }

    /// <summary>Hides every selected model (grayed, kept in DB).</summary>
    public async Task<int> HideSelectedModelsAsync()
    {
        List<ProviderModelRowViewModel> selected = AllModelRows().Where(m => m.IsSelected).ToList();
        if (selected.Count == 0) return 0;
        foreach (ProviderModelRowViewModel row in selected)
        {
            row.Model.SetHidden(true);
            await Db.Models.UpdateAsync(row.Model).ConfigureAwait(false);
        }
        HashSet<Guid> ids = selected.Select(m => m.Model.Id).ToHashSet();
        await App.RunOnUIThreadAsync(() =>
        {
            foreach (ProviderModelRowViewModel row in AllModelRows().Where(m => ids.Contains(m.Model.Id)))
                row.RefreshTestState();
        }).AsTask();
        return selected.Count;
    }

    /// <summary>Unhides every hidden model of this provider.</summary>
    public async Task<int> UnhideAllModelsAsync()
    {
        List<ProviderModelRowViewModel> hidden = AllModelRows().Where(m => m.Model.IsHidden).ToList();
        if (hidden.Count == 0) return 0;
        foreach (ProviderModelRowViewModel row in hidden)
        {
            row.Model.SetHidden(false);
            await Db.Models.UpdateAsync(row.Model).ConfigureAwait(false);
        }
        await App.RunOnUIThreadAsync(() =>
        {
            foreach (ProviderModelRowViewModel row in AllModelRows())
                row.RefreshTestState();
        }).AsTask();
        return hidden.Count;
    }

    public async Task TestKeyAsync(ApiKeyRowViewModel row)
    {
        Provider? provider = await Db.Providers.GetByIdAsync(ProviderId).ConfigureAwait(false);
        if (provider == null) return;
        Core.Application.Abstractions.Testing.IApiKeyTester tester = _services.GetRequiredService<Core.Application.Abstractions.Testing.IApiKeyTester>();
        Core.Application.Abstractions.Networking.ProxySelection selection =
            await _services.GetRequiredService<Core.Application.Abstractions.Networking.IProxySelector>().ResolveForProviderAsync(ProviderId).ConfigureAwait(false);

        await App.RunOnUIThreadAsync(() =>
        {
            row.IsTesting = true;
            IsTestingKeys = true;
            TestCompleted = 0;
            TestTotal = 1;
            TestingLabel = $"Testing '{row.Label}'…";
        }).AsTask();
        TestOutcome outcome;
        try
        {
            outcome = await tester.TestApiKeyAsync(provider, row.Key, selection.Proxy).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await App.RunOnUIThreadAsync(() =>
            {
                StatusMessage = $"Test failed: {ex.Message}";
                row.IsTesting = false;
                IsTestingKeys = false;
                TestingLabel = string.Empty;
            }).AsTask();
            return;
        }
        row.Key.UpdateTestResult(outcome.Status, outcome.Latency, outcome.SanitizedErrorMessage);
        await Db.ApiKeys.UpdateAsync(row.Key).ConfigureAwait(false);
        Serilog.Log.Information("TestKey saved: '{Label}' status={Status} latency={Latency}ms.",
            row.Label, outcome.Status, outcome.Latency.Value);
        try
        {
            ApiKey? verify = await Db.ApiKeys.GetByIdAsync(row.Key.Id).ConfigureAwait(false);
            IReadOnlyList<ApiKey> allKeys = await Db.ApiKeys.GetAllByProviderAsync(ProviderId).ConfigureAwait(false);
            string rowId = row.Key.Id.ToString("N");
            string sampleIds = string.Join(",", allKeys.Take(3).Select(k => k.Id.ToString("N")[..8]));
            bool rowInList = allKeys.Any(k => k.Id == row.Key.Id);
            Serilog.Log.Information("TestKey verify: rowId={RowId} provId={ProvId} rowInList={InList} byId={ById} allCount={Count} sampleIds=[{Samples}] ok={Ok} fail={Fail} untested={U}.",
                rowId[..8], ProviderId.ToString("N")[..8], rowInList, verify?.LastTestStatus?.ToString() ?? "(null)", allKeys.Count, sampleIds,
                allKeys.Count(k => k.LastTestStatus == TestStatus.Success),
                allKeys.Count(k => k.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut),
                allKeys.Count(k => k.LastTestStatus == null));
        }
        catch (Exception vex) { Serilog.Log.Warning(vex, "TestKey verify read failed."); }
        await Db.TestHistory.AddAsync(TestHistoryEntry.CreateNew(
            ProviderId, row.Key.Id, null, null, TestType.ApiKey, outcome.Status, outcome.ErrorCategory,
            outcome.SanitizedErrorMessage, outcome.Latency.Value, outcome.HttpResponseCode,
            outcome.RateLimitRemaining, outcome.RateLimitResetSec, outcome.DiscoveredModels?.Count,
            DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Math.Max(0, outcome.Latency.Value)), DateTimeOffset.UtcNow)).ConfigureAwait(false);
        string resultText = outcome.Status == TestStatus.Success
            ? $"Key '{row.Label}' works — {outcome.Latency.Value} ms."
            : $"Key '{row.Label}': {outcome.SanitizedErrorMessage ?? outcome.Status.ToString()}";
        // Live badge update in place (no full reload — keeps scroll position + selection).
        // row.IsTesting is reset here on the success path too (it stuck forever before).
        await App.RunOnUIThreadAsync(() =>
        {
            StatusMessage = resultText;
            row.IsTesting = false;
            row.RefreshTestDisplay();
            RefreshKeyCounters();
            IsTestingKeys = false;
            TestCompleted = 1;
            TestingLabel = string.Empty;
        }).AsTask();
        await RefreshCardAsync().ConfigureAwait(false);
    }

    /// <summary>Cancellation for the running key-test batch (Stop button).</summary>
    private CancellationTokenSource? _keyTestCts;

    public void CancelKeyTests()
    {
        try { _keyTestCts?.Cancel(); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Key test cancellation failed."); }
    }

    /// <summary>Tests every key on this provider sequentially, with live per-row progress.</summary>
    [RelayCommand]
    public async Task TestAllKeysAsync()
    {
        _keyTestCts?.Cancel();
        _keyTestCts?.Dispose();
        _keyTestCts = new CancellationTokenSource();
        CancellationToken ct = _keyTestCts.Token;
        Provider? provider = await Db.Providers.GetByIdAsync(ProviderId).ConfigureAwait(false);
        if (provider == null) return;
        Core.Application.Abstractions.Testing.IApiKeyTester tester = _services.GetRequiredService<Core.Application.Abstractions.Testing.IApiKeyTester>();
        Core.Application.Abstractions.Networking.ProxySelection selection =
            await _services.GetRequiredService<Core.Application.Abstractions.Networking.IProxySelector>().ResolveForProviderAsync(ProviderId).ConfigureAwait(false);

        List<ApiKeyRowViewModel> rows = Keys.ToList();
        await App.RunOnUIThreadAsync(() =>
        {
            IsTestingKeys = true;
            TestCompleted = 0;
            TestTotal = rows.Count;
        }).AsTask();
        int done = 0, ok = 0;
        try
        {
            foreach (ApiKeyRowViewModel row in rows)
            {
                ct.ThrowIfCancellationRequested();
                await App.RunOnUIThreadAsync(() =>
                {
                    row.IsTesting = true;
                    TestingLabel = $"Testing '{row.Label}'… ({done + 1}/{rows.Count})";
                }).AsTask();
                try
                {
                    TestOutcome outcome = await tester.TestApiKeyAsync(provider, row.Key, selection.Proxy, ct).ConfigureAwait(false);
                    row.Key.UpdateTestResult(outcome.Status, outcome.Latency, outcome.SanitizedErrorMessage);
                    await Db.ApiKeys.UpdateAsync(row.Key).ConfigureAwait(false);
                    if (outcome.Status == TestStatus.Success) ok++;
                    await App.RunOnUIThreadAsync(() =>
                    {
                        row.RefreshTestDisplay();
                        RefreshKeyCounters();
                    }).AsTask();
                }
                catch (OperationCanceledException)
                {
                    // Stop pressed: keep already-tested results, drop the rest.
                    ct.ThrowIfCancellationRequested();
                    throw;
                }
                catch (Exception ex)
                {
                    Serilog.Log.Warning(ex, "Bulk key test failed for '{Label}'.", row.Label);
                }
                finally
                {
                    done++;
                    int d = done;
                    await App.RunOnUIThreadAsync(() =>
                    {
                        row.IsTesting = false;
                        TestCompleted = d;
                    }).AsTask();
                }
            }
            // Badges + header counters are already live — no summary message (per user request).
            await App.RunOnUIThreadAsync(() => RefreshKeyCounters()).AsTask();
        }
        catch (OperationCanceledException)
        {
            // Stop pressed by the user — tested rows keep their results; the
            // progress section hides via the finally below.
            Serilog.Log.Information("Key test batch cancelled by user.");
        }
        finally
        {
            await App.RunOnUIThreadAsync(() =>
            {
                foreach (ApiKeyRowViewModel row in Keys)
                    row.IsTesting = false;
                IsTestingKeys = false;
                TestingLabel = string.Empty;
            }).AsTask();
            await RefreshCardAsync().ConfigureAwait(false);
        }
    }

    public async Task DeleteKeyAsync(ApiKeyRowViewModel row)
    {
        await Db.ApiKeys.DeleteAsync(row.Key.Id).ConfigureAwait(false);
        await DeleteSecretBlobAsync(row.Key).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() => Keys.Remove(row)).AsTask();
        await RefreshTxtSnapshotAsync().ConfigureAwait(false);
    }

    /// <summary>Bulk-deletes all selected keys (multi-select) + their stored secrets.</summary>
    public async Task<int> DeleteSelectedKeysAsync()
    {
        List<ApiKeyRowViewModel> selected = Keys.Where(k => k.IsSelected).ToList();
        if (selected.Count == 0) return 0;
        IsBusy = true;
        try
        {
            foreach (ApiKeyRowViewModel row in selected)
            {
                await Db.ApiKeys.DeleteAsync(row.Key.Id).ConfigureAwait(false);
                await DeleteSecretBlobAsync(row.Key).ConfigureAwait(false);
            }
            await LoadKeysAsync(CancellationToken.None).ConfigureAwait(false);
            await RefreshTxtSnapshotAsync().ConfigureAwait(false);
            return selected.Count;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RefreshSelection()
    {
        int selected = Keys.Count(k => k.IsSelected);
        SelectedKeyCount = selected;
        HasKeySelection = selected > 0;
        // Toggle rule: Deselect All ONLY when every row is on; otherwise Select All.
        bool all = Keys.Count > 0 && selected == Keys.Count;
        IsAllSelected = all;
        SelectAllLabel = all ? "Deselect All" : "Select All";
    }

    private void OnRowSelectionChanged(object? sender, EventArgs e) => RefreshSelection();

    public void ToggleSelectAll()
    {
        SetAllSelected(!IsAllSelected);
    }

    public void SetAllSelected(bool selected)
    {
        foreach (ApiKeyRowViewModel row in Keys)
            row.IsSelected = selected;
        RefreshSelection();
    }

    /// <summary>
    /// Reveals the plaintext keys to put on the clipboard. With <paramref name="selectedOnly"/>
    /// false it returns every ACTIVE key — the same set the provider card's "Copy All Keys" uses —
    /// so the card and this page always copy the same thing; true returns the ticked rows.
    /// </summary>
    public async Task<List<string>> GetPlainKeysAsync(bool selectedOnly, CancellationToken ct = default)
    {
        Core.Application.Abstractions.Security.ISecretResolver secrets =
            _services.GetRequiredService<Core.Application.Abstractions.Security.ISecretResolver>();

        List<ApiKey> keys;
        if (selectedOnly)
        {
            keys = Keys.Where(k => k.IsSelected).Select(k => k.Key).ToList();
        }
        else
        {
            IReadOnlyList<ApiKey> active =
                await Db.ApiKeys.GetAllByProviderAsync(ProviderId, ApiKeyStatus.Active, ct).ConfigureAwait(false);
            keys = active.ToList();
        }

        List<string> plain = new(keys.Count);
        foreach (ApiKey key in keys)
        {
            string? value = await secrets.RevealApiKeySecretAsync(key, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(value)) plain.Add(value);
        }
        return plain;
    }

    private async Task DeleteSecretBlobAsync(ApiKey key)
    {
        if (string.IsNullOrEmpty(key.StorageReference)) return;
        try
        {
            Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                _services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
            await storage.For(key.StorageBackend).DeleteSecretAsync(key.StorageReference).ConfigureAwait(false);
        }
        catch
        {
            // Best effort — the DB row is already gone.
        }
    }

    /// <summary>
    /// Appends ONE grabbed clipboard text as a single key line ("label|key" also
    /// parsed). Returns a short status summary or null when nothing was added.
    /// </summary>
    public async Task<string?> AddGrabbedKeyAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string line = text.Trim();
        if (line.Length == 0 || line.StartsWith('#')) return null;

        Guid providerId = ProviderId;
        try
        {
            Core.Application.Services.BulkKeyParseResult parse =
                Core.Application.Services.BulkKeyParser.Parse(line, 1);
            if (parse.Entries.Count == 0) return $"Skipped: {SummarizeGrabbed(line)}";
            IReadOnlyList<ApiKey> existingKeys = await Db.ApiKeys.GetAllByProviderAsync(providerId).ConfigureAwait(false);
            int indexOffset = existingKeys.Count + 1;
            FingerprintServiceAdapter fpSvc = new FingerprintServiceAdapter(_services);
            int created = 0, skipped = 0;
            foreach (Core.Application.Services.BulkKeyEntry entry in parse.Entries)
            {
                string label = entry.Label.StartsWith("Key ", StringComparison.Ordinal)
                    ? $"Grabbed {indexOffset + created}"
                    : entry.Label;
                Fingerprint fp = fpSvc.Compute(entry.ApiKey);
                if (await Db.ApiKeys.ExistsByFingerprintAsync(providerId, fp).ConfigureAwait(false))
                {
                    skipped++;
                    continue;
                }
                ApiKey key = ApiKey.Create(providerId, label, entry.ApiKey, fp);
                await Db.ApiKeys.AddAsync(key).ConfigureAwait(false);
                try
                {
                    Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                        _services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
                    AppSettings settings = await Db.LoadOrCreateSettingsAsync().ConfigureAwait(false);
                    using ProtectedString ps = ProtectedString.FromPlaintext(entry.ApiKey);
                    (string storageRef, Core.Domain.Enums.SecureStorageBackend actualBackend) = await storage.StoreDefaultWithBackendAsync(
                        "ApiKey", key.Id, "secret", ps, settings.DefaultStorageBackend).ConfigureAwait(false);
                    key.AttachStorageReference(storageRef, actualBackend);
                    await Db.ApiKeys.UpdateAsync(key).ConfigureAwait(false);
                }
                catch { }
                created++;
            }
            await LoadKeysAsync(CancellationToken.None).ConfigureAwait(false);
            await RefreshTxtSnapshotAsync().ConfigureAwait(false);
            if (created > 0) return $"Grabbed: added {created}.";
            return skipped > 0 ? "Duplicate key — skipped." : null;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard grab add failed.");
            return "Grab failed: invalid key text.";
        }
    }

    private static string SummarizeGrabbed(string line) =>
        line.Length > 40 ? line[..37] + "…" : line;

    private sealed class FingerprintServiceAdapter
    {
        private readonly IServiceProvider _sp;
        public FingerprintServiceAdapter(IServiceProvider sp) => _sp = sp;
        public Fingerprint Compute(string key) =>
            _sp.GetRequiredService<Core.Application.Abstractions.Security.IFingerprintService>().ComputeApiKeyFingerprint(key);
    }

    /// <summary>Loads the extra tagged Base URLs of this provider.</summary>
    [RelayCommand]
    public async Task LoadBaseUrlsAsync(CancellationToken ct)
    {
        Guid providerId = ProviderId;
        IReadOnlyList<ProviderBaseUrl> rows = await Db.BaseUrls.GetAllByProviderAsync(providerId, ct).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() =>
        {
            if (ProviderId != providerId) return;
            BaseUrls.Clear();
            foreach (ProviderBaseUrl e in rows)
                BaseUrls.Add(new ProviderBaseUrlRowViewModel { Entry = e });
            OnPropertyChanged(nameof(BaseUrls));
        }).AsTask();
    }

    /// <summary>Adds one extra Base URL with an optional tag. Returns an error message or null on success.</summary>
    public async Task<string?> AddBaseUrlAsync(string url, string? tag)
    {
        if (string.IsNullOrWhiteSpace(url)) return "Enter a URL.";
        Guid providerId = ProviderId;
        try
        {
            ProviderBaseUrl entry = ProviderBaseUrl.Create(providerId, url.Trim(), tag);
            ProviderBaseUrl? dupe = await Db.BaseUrls.FindByUrlAsync(providerId, entry.Url).ConfigureAwait(false);
            if (dupe != null) return "This URL is already in the list.";
            await Db.BaseUrls.AddAsync(entry).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
        await LoadBaseUrlsAsync(CancellationToken.None).ConfigureAwait(false);
        return null;
    }

    public async Task<string?> UpdateBaseUrlAsync(ProviderBaseUrlRowViewModel row, string url, string? tag)
    {
        if (row == null) return "No row selected.";
        try
        {
            ProviderBaseUrl? fresh = await Db.BaseUrls.GetByIdAsync(row.Entry.Id).ConfigureAwait(false);
            if (fresh == null) return "This URL no longer exists.";
            fresh.Update(url.Trim(), tag);
            ProviderBaseUrl? dupe = await Db.BaseUrls.FindByUrlAsync(ProviderId, fresh.Url).ConfigureAwait(false);
            if (dupe != null && dupe.Id != fresh.Id) return "This URL is already in the list.";
            await Db.BaseUrls.UpdateAsync(fresh).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
        await LoadBaseUrlsAsync(CancellationToken.None).ConfigureAwait(false);
        return null;
    }

    public async Task DeleteBaseUrlAsync(ProviderBaseUrlRowViewModel row)
    {
        if (row == null) return;
        await Db.BaseUrls.DeleteAsync(row.Entry.Id).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() =>
        {
            BaseUrls.Remove(row);
            OnPropertyChanged(nameof(BaseUrls));
        }).AsTask();
    }

    /// <summary>Loads the provider note RTF (empty when none saved yet).</summary>
    [RelayCommand]
    public async Task LoadNoteAsync(CancellationToken ct)
    {
        Guid providerId = ProviderId;
        ProviderNote? note = await Db.Notes.GetByProviderAsync(providerId, ct).ConfigureAwait(false);
        string rtf = note?.RtfContent ?? string.Empty;
        await App.RunOnUIThreadAsync(() => NoteRtf = rtf).AsTask();
    }

    /// <summary>Saves the note RTF (upsert). Debounced by the caller.</summary>
    public async Task SaveNoteAsync(string rtf)
    {
        Guid providerId = ProviderId;
        ProviderNote? note = await Db.Notes.UpsertAsync(providerId, rtf ?? string.Empty).ConfigureAwait(false);
        string saved = note?.RtfContent ?? string.Empty;
        await App.RunOnUIThreadAsync(() => NoteRtf = saved).AsTask();
        await RefreshCardAsync().ConfigureAwait(false);
    }

    /// <summary>Clears the saved note.</summary>
    public async Task ClearNoteAsync()
    {
        Guid providerId = ProviderId;
        await Db.Notes.DeleteByProviderAsync(providerId).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() =>
        {
            NoteRtf = string.Empty;
            DetectedLinks.Clear();
        }).AsTask();
        await RefreshCardAsync().ConfigureAwait(false);
    }

    /// <summary>Silent clear used by the autosave race guard (no card refresh — caller owns it).</summary>
    internal async Task ClearNoteSilentAsync()
    {
        Guid providerId = ProviderId;
        await Db.Notes.DeleteByProviderAsync(providerId).ConfigureAwait(false);
        await App.RunOnUIThreadAsync(() =>
        {
            NoteRtf = string.Empty;
            DetectedLinks.Clear();
        }).AsTask();
    }

    /// <summary>Extracts http(s) links from plain text for the clickable-links list.</summary>
    public void RefreshDetectedLinks(string plainText)
    {
        List<string> links = ExtractLinks(plainText);
        _ = App.RunOnUIThreadAsync(() =>
        {
            DetectedLinks.Clear();
            foreach (string l in links.Distinct(StringComparer.OrdinalIgnoreCase).Take(50))
                DetectedLinks.Add(l);
            DetectedLinkCount = DetectedLinks.Count;
            OnPropertyChanged(nameof(DetectedLinks));
        }).AsTask();
    }

    internal static List<string> ExtractLinks(string? text)
    {
        List<string> links = new();
        if (string.IsNullOrWhiteSpace(text)) return links;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
            text, @"https?://[^\s<>\]\)}""]+",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            string url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'');
            if (url.Length > 8) links.Add(url);
        }
        return links;
    }
}
