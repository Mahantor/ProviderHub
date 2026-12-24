using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.App.ViewModels;
using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.App.Views;

public sealed partial class ImportPage : Page
{
    private readonly ImportViewModel _vm;

    public ImportViewModel Vm => _vm;

    public ImportPage()
    {
        InitializeComponent();
        _vm = App.Host.Services.GetRequiredService<ImportViewModel>();
        DataContext = _vm;
        RawInput.TextChanged += (_, _) => _vm.RawText = RawInput.Text;
    }

    private void OnPreview(object sender, RoutedEventArgs e)
    {
        try
        {
            _vm.RawText = RawInput.Text;
            _vm.PreviewImport();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Import preview failed.");
        }
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        try
        {
            await _vm.ImportAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Import failed.");
        }
    }

    /// <summary>
    /// Import From File: Open picker (any of the 5 export formats — JSON lines,
    /// arrays, portable text blocks, pipe/CSV lines) → fills the raw box →
    /// auto-runs Preview. Same HWND init as the Save picker (unpackaged).
    /// </summary>
    private async void OnImportFile(object sender, RoutedEventArgs e)
    {
        try
        {
            Windows.Storage.Pickers.FileOpenPicker picker = new();
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
            picker.ViewMode = Windows.Storage.Pickers.PickerViewMode.List;
            picker.FileTypeFilter.Add(".json");
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add("*");
            nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            Windows.Storage.StorageFile? file = await picker.PickSingleFileAsync();
            if (file == null) return; // user cancelled
            await _vm.LoadFileAsync(file.Path);
            await App.RunOnUIThreadAsync(() => RawInput.Text = _vm.RawText).AsTask();
            _vm.RawText = RawInput.Text;
            _vm.PreviewImport();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Import from file failed.");
        }
    }
}

public sealed partial class ExportPage : Page
{
    private readonly ExportViewModel _vm;

    public ExportViewModel Vm => _vm;

    public ExportPage()
    {
        InitializeComponent();
        _vm = App.Host.Services.GetRequiredService<ExportViewModel>();
        DataContext = _vm;
        IncludeKeysBox.Checked += (_, _) => _vm.IncludeKeys = true;
        IncludeKeysBox.Unchecked += (_, _) => _vm.IncludeKeys = false;
        // Hook/unhook per navigation — the VM is a singleton, pages are not.
        Loaded += (_, _) => _vm.PropertyChanged += OnVmPropertyChanged;
        Unloaded += (_, _) => _vm.PropertyChanged -= OnVmPropertyChanged;
    }

    private async void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ExportViewModel.Output))
        {
            string output = _vm.Output;
            await App.RunOnUIThreadAsync(() => OutputBox.Text = output).AsTask().ConfigureAwait(false);
        }
        if (args.PropertyName == nameof(ExportViewModel.StatusMessage))
        {
            string message = _vm.StatusMessage;
            await App.RunOnUIThreadAsync(() =>
            {
                ExportBar.Message = message;
                ExportBar.Severity = InfoBarSeverity.Informational;
                ExportBar.IsOpen = true;
            }).AsTask().ConfigureAwait(false);
        }
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        try
        {
            _vm.SelectedFormatIndex = FormatBox.SelectedIndex;
            await _vm.ExportAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Export failed.");
        }
    }

    private async void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            await _vm.CopyAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Export copy failed.");
        }
    }

    /// <summary>
    /// Export As File: Save picker (all 5 formats) + real keys always included.
    /// WinUI unpackaged pickers need the window handle (HWND) or they crash —
    /// initialized via WinRT.Interop.InitializeWithWindow.
    /// </summary>
    private async void OnExportFile(object sender, RoutedEventArgs e)
    {
        try
        {
            _vm.SelectedFormatIndex = FormatBox.SelectedIndex;
            ExportFormat format = ExportViewModel.IndexToFormat(FormatBox.SelectedIndex);
            Windows.Storage.Pickers.FileSavePicker picker = new();
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
            picker.SuggestedFileName = $"providerhub-export-{DateTime.Now:yyyyMMdd-HHmmss}";
            picker.FileTypeChoices.Add(
                format == ExportFormat.Text ? "Text file" : "JSON file",
                ExportViewModel.FilterFor(format));
            nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            Windows.Storage.StorageFile? file = await picker.PickSaveFileAsync();
            if (file == null) return; // user cancelled
            await _vm.ExportToFileAsync(file.Path);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Export to file failed.");
        }
    }
}
