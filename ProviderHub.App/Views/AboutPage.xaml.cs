using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ProviderHub.App.Views;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            try
            {
                Version? v = typeof(AboutPage).Assembly.GetName().Version;
                VersionLine.Text = $"Version {v?.Major ?? 1}.{v?.Minor ?? 0}.{v?.Build ?? 0}";
            }
            catch { }
        };
    }

    private async void OnOpenLink(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is string url
                && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            {
                await Windows.System.Launcher.LaunchUriAsync(uri);
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Opening GitHub link failed.");
            AboutBar.Message = "Could not open the link.";
            AboutBar.Severity = InfoBarSeverity.Warning;
            AboutBar.IsOpen = true;
        }
    }
}
