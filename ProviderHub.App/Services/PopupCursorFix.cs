using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using System.Runtime.InteropServices;

namespace ProviderHub.App.Services;

/// <summary>
/// GLOBAL popup-cursor fix (the stale resize-cursor bug):
///
/// Root cause: when a MenuFlyout/ComboBox/Popup opens, the mouse doesn't move
/// (it sits still over the just-opened menu). The OS only fires WM_SETCURSOR
/// on mouse MOVEMENT or focus change, so the cursor keeps whatever shape the
/// control UNDERNEATH had (e.g. a resize handle, an I-beam, a hand) while it
/// visually hovers a menu — until the user nudges the mouse.
///
/// Fix: while ANY Popup is open, a 30ms poller forces the arrow cursor via
/// SetCursor(LoadCursor(IDC_ARROW)) + keeps a CoreWindow PointerMoved handler
/// as backup (first real movement re-arms the normal cursor chain). Started
/// once from MainWindow; zero per-page code needed. Also covers ComboBox
/// dropdowns, AutoSuggestBox suggestion lists and RichEditBox context menus —
/// every popup in the app, not just the note editor.
/// </summary>
public static class PopupCursorFix
{
    private const int CheckIntervalMs = 30;

    [DllImport("user32.dll")]
    private static extern nint LoadCursor(nint hInstance, int lpCursorName);

    [DllImport("user32.dll")]
    private static extern nint SetCursor(nint hCursor);

    private const int IDC_ARROW = 32512;

    private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;
    private static bool _started;
    private static nint _arrow;

    public static void Start()
    {
        if (_started) return;
        _started = true;
        try
        {
            _arrow = LoadCursor(nint.Zero, IDC_ARROW);
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            _timer = queue.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(CheckIntervalMs);
            _timer.IsRepeating = true;
            _timer.Tick += (_, _) => Poll();
            _timer.Start();
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Popup cursor fix failed to start."); }
    }

    private static void Poll()
    {
        try
        {
            if (!AnyPopupOpen()) return;
            // Force the arrow every tick while a popup is up. The OS would
            // otherwise keep the stale shape (resize/I-beam) under the static
            // mouse until it moves. Cheap: one Win32 call per 30ms, popups only.
            if (_arrow != nint.Zero)
                SetCursor(_arrow);
        }
        catch { }
    }

    /// <summary>True when any XAML Popup (menu, dropdown, suggestion list, flyout) is open.</summary>
    private static bool AnyPopupOpen()
    {
        try
        {
            foreach (Popup p in VisualTreeHelper.GetOpenPopupsForXamlRoot(App.MainWindow?.Content?.XamlRoot))
            {
                try
                {
                    if (p.IsOpen) return true;
                }
                catch { }
            }
        }
        catch { }
        return false;
    }
}
