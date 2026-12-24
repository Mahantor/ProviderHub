using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Shared;

namespace ProviderHub.App.Views;

/// <summary>
/// Main shell: NavigationView sidebar + status bar with active proxy display.
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>Fixed launch size (px). Applied AFTER Activate via <see cref="ApplyStartupSize"/> — Resize before Activate is ignored by the OS.</summary>
    public const int StartupWidth = 1210;
    public const int StartupHeight = 700;

    /// <summary>Content frame accessor for cross-page navigation (e.g. Providers list → detail).</summary>
    public Frame NavFrame => ContentFrame;

    /// <summary>
    /// Heavy startup initialization (migrations, secret checks, snapshots)
    /// runs after first paint so the shell appears immediately.
    /// </summary>
    public async Task RunStartupInitializationAsync()
    {
        try
        {
            ProviderHub.App.Services.IStartupInitializer startup =
                App.Host.Services.GetRequiredService<ProviderHub.App.Services.IStartupInitializer>();
            await startup.InitializeAsync().ConfigureAwait(true);
            Serilog.Log.Information("Post-activation startup initialization complete.");
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Post-activation startup initialization failed.");
        }
        try { await RefreshStatusAsync().ConfigureAwait(true); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Post-activation status refresh failed."); }
        try { await App.RunOnUIThreadAsync(() => StatusDbState.Text = "Database ready").AsTask().ConfigureAwait(true); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Post-activation status label update failed."); }
    }

    public MainWindow()
    {
        try
        {
            InitializeComponent();
            Title = "ProviderHub";
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
            ApplyTitleBarTheming();
            // Resize is applied on first Activated (pre-Activate Resize is ignored by the OS)
            // plus once more from App.xaml.cs right after Activate — both write proof lines to the log.
            Activated += OnFirstActivated;
            ContentFrame.Navigate(typeof(DashboardPage));
            Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(m => (string?)m.Tag == "Dashboard");
            // Global click-outside-to-blur: Blur plucks glow + caret from any text
            // input when the user clicks empty space (panels don't take focus).
            Services.FocusBlur.Attach(Nav, () => ContentFrame.Content as Control ?? ContentFrame);
            // Global window-drag: empty space under the cursor drags the window;
            // interactive controls (buttons/inputs/lists) keep their own hits.
            Services.WindowDrag.Attach(Nav, () => AppWindow);
            // Global popup-cursor fix: stale resize/I-beam under open menus.
            try { Services.PopupCursorFix.Start(); } catch { }
            _ = RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Fatal(ex, "MainWindow construction failed.");
            Serilog.Log.CloseAndFlush();
            throw;
        }
    }

    /// <summary>Applies the FIXED startup size via AppWindow.Resize + SizeInt32. MUST be called after Activate — the OS ignores pre-Activate resizes.</summary>
    public void ApplyStartupSize()
    {
        try
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32(StartupWidth, StartupHeight));
            Windows.Graphics.SizeInt32 actual = AppWindow.Size;
            Serilog.Log.Information("Startup size applied: requested {W}x{H}, actual {AW}x{AH}.", StartupWidth, StartupHeight, actual.Width, actual.Height);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Applying fixed startup window size failed."); }
    }

    private bool _startupSizeApplied;

    /// <summary>First-Activated guard: guarantees Resize runs after the window is shown (the only ordering the OS honors).</summary>
    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_startupSizeApplied) return;
        _startupSizeApplied = true;
        try { Activated -= OnFirstActivated; } catch { }
        ApplyStartupSize();
    }

    /// <summary>
    /// Makes the Win32 title bar match the app theme (caption color follows
    /// System/Accent + light/dark), instead of the default gray strip.
    /// </summary>
    public void ApplyTitleBarTheming()
    {
        try
        {
            Microsoft.UI.Windowing.AppWindowTitleBar bar = AppWindow.TitleBar;
            bar.ExtendsContentIntoTitleBar = false;
            // Transparent buttons over our own background; keep the glyph visible in both themes.
            bar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(24, 127, 127, 127);
            bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(48, 127, 127, 127);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Applying title bar theming failed.");
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag) return;
        Type page = tag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Providers" => typeof(ProvidersPage),
            "Proxies" => typeof(ProxiesPage),
            "Import" => typeof(ImportPage),
            "Export" => typeof(ExportPage),
            "Settings" => typeof(SettingsPage),
            "About" => typeof(AboutPage),
            _ => typeof(DashboardPage)
        };
        if (ContentFrame.CurrentSourcePageType != page)
            ContentFrame.Navigate(page);
    }

    /// <summary>
    /// Re-clicking the active Providers tab: jump straight to the top of the
    /// list. (Genuine tab switches land on top via ProvidersPage Loaded;
    /// SelectionChanged never fires for a re-click, so ItemInvoked covers it.
    /// For switches FROM another tab this is a harmless no-op — Content is
    /// still the old page and the fresh navigation scrolls on its own.)
    /// </summary>
    private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        try
        {
            if (args.InvokedItemContainer is NavigationViewItem item
                && (string?)item.Tag == "Providers"
                && ContentFrame.Content is ProvidersPage providers)
            {
                providers.ScrollToTop();
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Scroll to top on tab re-click failed."); }
    }

    public async Task RefreshStatusAsync()
    {
        try
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            IProxySelector proxySelector = App.Host.Services.GetRequiredService<IProxySelector>();
            await db.LoadOrCreateSettingsAsync();
            ProxySelection selection = await proxySelector.ResolveForProviderAsync(null);
            await App.RunOnUIThreadAsync(() => StatusProxyName.Text = selection.DisplayName);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Status bar refresh failed.");
            await App.RunOnUIThreadAsync(() => StatusProxyName.Text = "Direct Connection");
        }
    }

    /// <summary>
    /// Click the footer route label → cycle the GLOBAL default proxy:
    /// Direct → proxy 1 → proxy 2 → … → Direct → …
    /// (ordered by Priority, then Name — same order as the Proxies tab).
    /// Every click re-reads the list from the DB, so newly added proxies
    /// join the cycle immediately with no restart.
    /// </summary>
    private async void OnStatusProxyCycle(object sender, RoutedEventArgs e)
    {
        try
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            Core.Domain.Entities.AppSettings settings = await db.LoadOrCreateSettingsAsync();
            PagedResult<Core.Domain.Entities.Proxy> page =
                await db.Proxies.GetPagedAsync(1, 500, ct: CancellationToken.None).ConfigureAwait(false);
            IReadOnlyList<Core.Domain.Entities.Proxy> proxies = page.Items;
            List<Core.Domain.Entities.Proxy> ordered = proxies
                .Where(p => p.IsEnabled)
                .OrderBy(p => p.Priority)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (ordered.Count == 0)
            {
                Serilog.Log.Information("Proxy cycle: no proxies — staying Direct.");
                return;
            }
            // Current position: Direct (-1) or index of the active proxy.
            int current = -1;
            if (settings.ActiveProxyScope == Core.Domain.Enums.ProxyScope.Global && settings.ActiveGlobalProxyId.HasValue)
            {
                current = ordered.FindIndex(p => p.Id == settings.ActiveGlobalProxyId.Value);
                if (current < 0) current = -1; // stale id (deleted proxy) → treat as Direct
            }
            int next = current + 1;
            if (next >= ordered.Count)
            {
                // Wrap around → Direct connection.
                settings.UpdateProxySettings(Core.Domain.Enums.ProxyScope.Direct, null, null);
                await db.SaveSettingsAsync(settings);
                Serilog.Log.Information("Proxy cycle → Direct Connection.");
            }
            else
            {
                Core.Domain.Entities.Proxy pick = ordered[next];
                settings.UpdateProxySettings(Core.Domain.Enums.ProxyScope.Global, pick.Id, settings.ActiveDefaultProxyPoolId);
                await db.SaveSettingsAsync(settings);
                Serilog.Log.Information("Proxy cycle → '{Name}' ({Index}/{Total}).", pick.Name, next + 1, ordered.Count);
            }
            await RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Proxy cycle failed.");
        }
    }
}
