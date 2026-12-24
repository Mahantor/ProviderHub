using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.App.Services;

/// <summary>Applies the persisted theme (System/Light/Dark) to the app window.</summary>
public static class ThemeService
{
    public static async Task ApplySavedThemeAsync()
    {
        try
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            Core.Domain.Entities.AppSettings settings = await db.LoadOrCreateSettingsAsync().ConfigureAwait(false);
            await App.RunOnUIThreadAsync(() => Apply(settings.ThemeMode)).AsTask().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Applying saved theme failed.");
        }
    }

    public static void Apply(ThemeMode mode)
    {
        if (App.MainWindow?.Content is FrameworkElement root)
        {
            root.RequestedTheme = mode switch
            {
                ThemeMode.Light => ElementTheme.Light,
                ThemeMode.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
        App.MainWindow?.ApplyTitleBarTheming();
    }
}
