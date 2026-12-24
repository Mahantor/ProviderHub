using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProviderHub.App.ViewModels;
using ProviderHub.Core.Application.Abstractions.Data;

namespace ProviderHub.App.Views;

public sealed partial class DashboardPage : Page
{
    private readonly DashboardViewModel _vm;

    public DashboardViewModel Vm => _vm;

    public DashboardPage()
    {
        InitializeComponent();
        _vm = App.Host.Services.GetRequiredService<DashboardViewModel>();
        Loaded += async (_, _) =>
        {
            try { await _vm.LoadAsync(CancellationToken.None); }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Dashboard load failed.");
                StatusInfoBar.Message = ex.Message;
                StatusInfoBar.Severity = InfoBarSeverity.Error;
                StatusInfoBar.IsOpen = true;
            }
        };
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        try
        {
            await _vm.LoadAsync(CancellationToken.None);
            StatusInfoBar.Message = "Dashboard refreshed.";
            StatusInfoBar.Severity = InfoBarSeverity.Informational;
            StatusInfoBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Dashboard refresh failed.");
            StatusInfoBar.Message = ex.Message;
            StatusInfoBar.Severity = InfoBarSeverity.Error;
            StatusInfoBar.IsOpen = true;
        }
    }
}
