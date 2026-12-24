using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.App.ViewModels;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.App.Views;

public sealed partial class SettingsPage : Page
{
    private readonly SettingsViewModel _vm;

    public SettingsPage()
    {
        InitializeComponent();
        _vm = App.Host.Services.GetRequiredService<SettingsViewModel>();
        // Hook/unhook per navigation — the VM is a singleton, pages are not.
        Loaded += async (_, _) =>
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            await LoadIntoUiAsync();
        };
        Unloaded += (_, _) => _vm.PropertyChanged -= OnVmPropertyChanged;
    }

    private async void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SettingsViewModel.StatusMessage))
        {
            string message = _vm.StatusMessage;
            await App.RunOnUIThreadAsync(() =>
            {
                SettingsBar.Message = message;
                SettingsBar.Severity = InfoBarSeverity.Informational;
                SettingsBar.IsOpen = true;
            }).AsTask().ConfigureAwait(false);
        }
    }

    private async Task LoadIntoUiAsync()
    {
        await _vm.LoadAsync(CancellationToken.None);
        // ComboBox order: System(0) / Light(1) / Dark(2) — map from ThemeMode enum (Light=0, Dark=1, System=2).
        ThemeBox.SelectedIndex = ThemeToIndex((ThemeMode)_vm.ThemeIndex);
        // ComboBox order: Direct(0) / Global(1) / Pool(2) — map from ProxyScope enum (Global=0, PerProvider=1, Pool=2, Direct=3).
        ProxyScopeBox.SelectedIndex = ScopeToIndex((ProxyScope)_vm.ProxyScopeIndex);
        BackendBox.SelectedIndex = ClampIndex(_vm.BackendIndex, 3);
        TimeoutBox.Value = _vm.TestTimeoutSeconds;
        ParallelBox.Value = _vm.MaxParallelTests;
        UpdateBackendHint(BackendBox.SelectedIndex);
    }

    private void OnBackendChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BackendHint != null)
            UpdateBackendHint((sender as ComboBox)?.SelectedIndex ?? 0);
    }

    /// <summary>Hint under the backend picker: portable-plaintext warning when
    /// Disabled is selected, OS-binding note otherwise.</summary>
    private void UpdateBackendHint(int index)
    {
        BackendHint.Text = index == 0
            ? "Secrets are stored in plain text. Data can be moved to another machine, but security is reduced."
            : "Secrets are bound to this Windows user account and cannot be moved to another machine.";
    }

    private static int ThemeToIndex(ThemeMode mode) => mode switch
    {
        ThemeMode.System => 0,
        ThemeMode.Light => 1,
        ThemeMode.Dark => 2,
        _ => 0
    };

    private static ThemeMode IndexToTheme(int index) => index switch
    {
        1 => ThemeMode.Light,
        2 => ThemeMode.Dark,
        _ => ThemeMode.System
    };

    private static int ScopeToIndex(ProxyScope scope) => scope switch
    {
        ProxyScope.Direct => 0,
        ProxyScope.Global => 1,
        ProxyScope.ProxyPool => 2,
        _ => 0 // PerProvider has no dedicated UI option — fall back to Direct
    };

    private static ProxyScope IndexToScope(int index) => index switch
    {
        1 => ProxyScope.Global,
        2 => ProxyScope.ProxyPool,
        _ => ProxyScope.Direct
    };

    private static int ClampIndex(int index, int max) => Math.Clamp(index, 0, max - 1);

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        try
        {
            _vm.ThemeIndex = (int)IndexToTheme(ThemeBox.SelectedIndex);
            _vm.ProxyScopeIndex = (int)IndexToScope(ProxyScopeBox.SelectedIndex);
            _vm.BackendIndex = BackendBox.SelectedIndex;
            _vm.TestTimeoutSeconds = (int)TimeoutBox.Value;
            _vm.MaxParallelTests = (int)ParallelBox.Value;
            await _vm.SaveAsync();
            Services.ThemeService.Apply((ThemeMode)_vm.ThemeIndex);
            App.MainWindow?.RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Settings save failed.");
        }
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        try { await LoadIntoUiAsync(); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Settings reload failed."); }
    }
}
