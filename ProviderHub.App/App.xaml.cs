using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using ProviderHub.App.Services;
using ProviderHub.App.Views;
using Serilog;

namespace ProviderHub.App;

public partial class App : Application
{
    public static new IHost Host { get; private set; } = null!;

    public static MainWindow? MainWindow { get; private set; }

    private static DispatcherQueue? _uiDispatcher;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log.Fatal(e.Exception, "Unhandled XAML exception.");
        Log.CloseAndFlush();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _uiDispatcher = DispatcherQueue.GetForCurrentThread();

        Host = AppHostBuilder.Build();

        try
        {
            await Host.StartAsync().ConfigureAwait(true);

            Log.Information("ProviderHub started. Database: {DbPath}", AppHostBuilder.DatabasePath);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Fatal error during ProviderHub startup.");
            throw;
        }

        // Show the shell first so first paint isn't blocked by migration/DB work.
        MainWindow = Host.Services.GetRequiredService<MainWindow>();
        MainWindow.Activate();
        // Fixed startup size — MUST be after Activate (pre-Activate Resize is ignored).
        try { MainWindow.ApplyStartupSize(); }
        catch (Exception ex) { Log.Warning(ex, "Applying startup window size failed."); }
        await Services.ThemeService.ApplySavedThemeAsync().ConfigureAwait(true);
        // Heavy startup work runs after first paint with progress in the UI.
        try { await MainWindow.RunStartupInitializationAsync().ConfigureAwait(true); }
        catch (Exception ex) { Log.Warning(ex, "Post-activation startup initialization failed."); }
    }

    /// <summary>Runs an action on the UI thread. Safe to call from any thread.</summary>
    public static Windows.Foundation.IAsyncAction RunOnUIThreadAsync(Action action)
    {
        DispatcherQueue? queue = _uiDispatcher;
        ArgumentNullException.ThrowIfNull(action);
        if (queue != null)
        {
            TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            bool posted = queue.TryEnqueue(() =>
            {
                try { action(); tcs.SetResult(); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            if (posted)
                return tcs.Task.AsAsyncAction();
        }
        action();
        return Task.CompletedTask.AsAsyncAction();
    }

    public static void Shutdown()
    {
        _ = Host.StopAsync(TimeSpan.FromSeconds(5));
        Log.CloseAndFlush();
        (Current as App)?.Exit();
    }

    public static DispatcherQueue? UiDispatcher => _uiDispatcher;
}
