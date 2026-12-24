using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.App.ViewModels;

public partial class ImportPreviewRow
{
    public required string ProviderName { get; init; }
    public required string BaseUrl { get; init; }
    public required string ApiKey { get; init; }
    public bool IsValid { get; init; }
    public string? Error { get; init; }
}

public partial class ImportViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    public ObservableCollection<ImportPreviewRow> PreviewRows { get; } = new();

    [ObservableProperty] private string rawText = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasPreview;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private int validCount;
    [ObservableProperty] private int invalidCount;
    [ObservableProperty] private int newProviders;
    [ObservableProperty] private int existingProviders;
    [ObservableProperty] private int duplicateKeys;

    private Core.Application.Abstractions.ImportExport.ImportPreview? _preview;

    public ImportViewModel(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    /// <summary>Loads a picked import file into the raw-text box for preview.</summary>
    public async Task LoadFileAsync(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        try
        {
            string text = await File.ReadAllTextAsync(filePath, System.Text.Encoding.UTF8).ConfigureAwait(false);
            await App.RunOnUIThreadAsync(() => RawText = text).AsTask();
            StatusMessage = $"Loaded {Path.GetFileName(filePath)} — press Preview.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    public void PreviewImport() => _ = PreviewImportCoreAsync();

    private async Task PreviewImportCoreAsync()
    {
        IsBusy = true;
        try
        {
            IImportService importer = _services.GetRequiredService<IImportService>();
            _preview = await importer.PreviewAsync(RawText).ConfigureAwait(false);
            List<ImportPreviewRow> rows = new();
            foreach (ImportRow row in _preview.Rows)
            {
                rows.Add(new ImportPreviewRow
                {
                    ProviderName = row.ProviderName,
                    BaseUrl = row.BaseUrl,
                    ApiKey = MaskKey(row.ApiKey),
                    IsValid = row.IsValid,
                    Error = row.Error
                });
            }
            int valid = _preview.ValidCount, invalid = _preview.InvalidCount;
            int newP = _preview.NewProviderCount, existP = _preview.ExistingProviderCount, dup = _preview.DuplicateKeyCount;
            bool hasRows = _preview.Rows.Count > 0;
            await App.RunOnUIThreadAsync(() =>
            {
                PreviewRows.Clear();
                foreach (ImportPreviewRow r in rows) PreviewRows.Add(r);
                ValidCount = valid;
                InvalidCount = invalid;
                NewProviders = newP;
                ExistingProviders = existP;
                DuplicateKeys = dup;
                HasPreview = hasRows;
                StatusMessage = $"{valid} valid rows parsed.";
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
    public async Task ImportAsync()
    {
        if (_preview == null) return;
        IsBusy = true;
        try
        {
            IImportService importer = _services.GetRequiredService<IImportService>();
            // NOTE: marshal progress to the UI thread without blocking (GetResult deadlocks under WinUI).
            var progress = new Progress<string>(msg => _ = App.RunOnUIThreadAsync(() => StatusMessage = msg));
            Core.Shared.Result<int> result = await importer.ImportAsync(_preview, progress, CancellationToken.None).ConfigureAwait(false);
            StatusMessage = result.IsSuccess ? $"Imported {result.Value} new keys." : result.SanitizedErrorMessage;
            if (result.IsSuccess && result.Value > 0)
            {
                // Portable snapshot (Disabled backend only — the store no-ops otherwise).
                try
                {
                    Core.Application.Abstractions.Security.IProviderTxtStore txt =
                        _services.GetRequiredService<Core.Application.Abstractions.Security.IProviderTxtStore>();
                    await txt.WriteAllAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception txtEx)
                {
                    Serilog.Log.Warning(txtEx, "Provider txt snapshot failed after import.");
                }
            }
            PreviewRows.Clear();
            HasPreview = false;
            RawText = string.Empty;
            _preview = null;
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

    private static string MaskKey(string key)
    {
        if (key.Length <= 8) return new string('•', key.Length);
        return key[..4] + new string('•', 8) + key[^2..];
    }
}

public partial class ExportViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    [ObservableProperty] private bool includeKeys;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string output = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private int selectedFormatIndex;

    public ObservableCollection<string> Formats { get; } = new() { "JSON", "OmniRoute", "9Router", "OpenCode", "Text" };

    public ExportViewModel(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    /// <summary>Maps the format ComboBox index to the export format (matches XAML order).</summary>
    public static ExportFormat IndexToFormat(int index) => index switch
    {
        1 => ExportFormat.OmniRoute,
        2 => ExportFormat.NineRouter,
        3 => ExportFormat.OpenCode,
        4 => ExportFormat.Text,
        _ => ExportFormat.Json
    };

    /// <summary>Default file extension per format (for the Save picker).</summary>
    public static string ExtensionFor(ExportFormat format) => format switch
    {
        ExportFormat.Json or ExportFormat.OmniRoute or ExportFormat.NineRouter or ExportFormat.OpenCode => ".json",
        _ => ".txt"
    };

    /// <summary>File-type filter for the Save picker (WinUI needs the leading dot).</summary>
    public static IList<string> FilterFor(ExportFormat format) => new[] { ExtensionFor(format) };

    [RelayCommand]
    public async Task ExportAsync()
    {
        IsBusy = true;
        try
        {
            IExportService exporter = _services.GetRequiredService<IExportService>();
            ExportFormat format = IndexToFormat(SelectedFormatIndex);
            // NOTE: marshal progress to the UI thread without blocking (GetResult deadlocks under WinUI).
            var progress = new Progress<string>(msg => _ = App.RunOnUIThreadAsync(() => StatusMessage = msg));
            Output = await exporter.ExportAsync(format, IncludeKeys, progress, CancellationToken.None).ConfigureAwait(false);
            StatusMessage = "Export ready.";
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

    /// <summary>
    /// Exports to a user-picked file (Save picker). ALWAYS includes real API
    /// keys — a file export without keys is useless for backup/restore.
    /// Supports all 5 formats via the same format ComboBox.
    /// </summary>
    public async Task ExportToFileAsync(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        IsBusy = true;
        try
        {
            IExportService exporter = _services.GetRequiredService<IExportService>();
            ExportFormat format = IndexToFormat(SelectedFormatIndex);
            var progress = new Progress<string>(msg => _ = App.RunOnUIThreadAsync(() => StatusMessage = msg));
            string content = await exporter.ExportAsync(format, includeKeys: true, progress, CancellationToken.None).ConfigureAwait(false);
            await File.WriteAllTextAsync(filePath, content, System.Text.Encoding.UTF8).ConfigureAwait(false);
            Output = content;
            StatusMessage = $"Exported with keys to {Path.GetFileName(filePath)}.";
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
    public async Task CopyAsync()
    {
        if (string.IsNullOrEmpty(Output)) return;
        await ProvidersViewModel.CopyToClipboardAsync(Output);
        StatusMessage = "Copied to clipboard.";
    }
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    public ObservableCollection<string> ProxyScopeOptions { get; } = new() { "Direct", "Global", "Pool" };
    public ObservableCollection<string> ThemeOptions { get; } = new() { "System", "Light", "Dark" };
    public ObservableCollection<string> BackendOptions { get; } = new() { "Disabled", "DPAPI (User)", "Credential Manager" };

    [ObservableProperty] private int proxyScopeIndex;
    [ObservableProperty] private int themeIndex;
    [ObservableProperty] private int backendIndex;
    [ObservableProperty] private int testTimeoutSeconds = 30;
    [ObservableProperty] private int maxParallelTests = 10;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string activeProxyName = "Direct Connection";

    public SettingsViewModel(IServiceProvider services)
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
            AppSettings settings = await db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);
            ProxyScopeIndex = (int)settings.ActiveProxyScope;
            ThemeIndex = (int)settings.ThemeMode;
            BackendIndex = BackendToIndex(settings.DefaultStorageBackend);
            TestTimeoutSeconds = settings.TestTimeoutSeconds;
            MaxParallelTests = settings.MaxParallelTests;

            Core.Application.Abstractions.Networking.ProxySelection selection =
                await _services.GetRequiredService<Core.Application.Abstractions.Networking.IProxySelector>()
                    .ResolveForProviderAsync(null, ct).ConfigureAwait(false);
            ActiveProxyName = selection.DisplayName;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        IsBusy = true;
        try
        {
            IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
            AppSettings settings = await db.LoadOrCreateSettingsAsync(CancellationToken.None).ConfigureAwait(false);

            int scope = ProxyScopeIndex;
            settings.UpdateProxySettings((Core.Domain.Enums.ProxyScope)scope, settings.ActiveGlobalProxyId, settings.ActiveDefaultProxyPoolId);
            settings.UpdateUiSettings((Core.Domain.Enums.ThemeMode)ThemeIndex, settings.WindowWidth, settings.WindowHeight);
            settings.UpdateTestSettings(Math.Clamp(TestTimeoutSeconds, 5, 300), Math.Clamp(MaxParallelTests, 1, 50));
            settings.UpdateSecuritySettings(IndexToBackend(BackendIndex), settings.AutoLockSeconds);

            await db.SaveSettingsAsync(settings).ConfigureAwait(false);

            // When the user just switched to Disabled, immediately move existing
            // OS-bound secrets to portable plaintext so the data folder becomes
            // machine-portable without waiting for the next restart — then
            // (re)write the per-provider txt snapshot files.
            if (settings.DefaultStorageBackend == SecureStorageBackend.Disabled)
            {
                try
                {
                    Core.Application.Abstractions.Security.ILegacySecretMigrator migrator =
                        _services.GetRequiredService<Core.Application.Abstractions.Security.ILegacySecretMigrator>();
                    Core.Application.Abstractions.Security.LegacySecretMigrationResult migration =
                        await migrator.MigrateToPlaintextAsync(CancellationToken.None).ConfigureAwait(false);
                    Core.Application.Abstractions.Security.IProviderTxtStore txt =
                        _services.GetRequiredService<Core.Application.Abstractions.Security.IProviderTxtStore>();
                    await txt.WriteAllAsync(CancellationToken.None).ConfigureAwait(false);
                    StatusMessage = migration.TotalMigrated > 0
                        ? $"Settings saved. {migration.TotalMigrated} secret(s) moved to portable storage."
                        : "Settings saved.";
                }
                catch (Exception migEx)
                {
                    StatusMessage = "Settings saved. Secret migration will retry at startup: " + migEx.Message;
                }
            }
            else
            {
                StatusMessage = "Settings saved.";
            }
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

    /// <summary>
    /// ComboBox order: Disabled(0) / DPAPI(1) / CredentialManager(2) — matches
    /// the SecureStorageBackend numeric values, so the index maps directly.
    /// Unknown/future values fall back to Disabled (index 0).
    /// </summary>
    public static int BackendToIndex(SecureStorageBackend backend) => backend switch
    {
        SecureStorageBackend.DpapiUser => 1,
        SecureStorageBackend.CredentialManager => 2,
        _ => 0
    };

    public static SecureStorageBackend IndexToBackend(int index) => index switch
    {
        1 => SecureStorageBackend.DpapiUser,
        2 => SecureStorageBackend.CredentialManager,
        _ => SecureStorageBackend.Disabled
    };
}
