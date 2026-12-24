using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace ProviderHub.App.Services;

/// <summary>
/// Global window-drag from empty space: attaches a PointerPressed handler that
/// starts a manual window move ONLY when the press lands on a non-interactive
/// surface (panels, borders, scrollviewer background, text). Buttons, inputs,
/// list items, menu items, thumbs and nav items keep their natural behavior —
/// the drag never starts on them. Mouse + pen only (touch keeps scrolling).
/// Works app-wide: attach once to the shell root (bubbling covers all pages)
/// plus per-dialog for popups.
/// </summary>
public static class WindowDrag
{
    private const int MoveThresholdPx = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    public static void Attach(FrameworkElement root, Func<AppWindow?> getWindow)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(getWindow);
        root.AddHandler(
            UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((s, e) => OnPressed(root, getWindow, e)),
            true);
    }

    public static void AttachDialog(ContentDialog dialog, Func<AppWindow?> getWindow)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(getWindow);
        dialog.Loaded += (_, _) =>
        {
            if (dialog.Content is FrameworkElement contentRoot)
                Attach(contentRoot, getWindow);
        };
    }

    private static void OnPressed(FrameworkElement root, Func<AppWindow?> getWindow, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        try
        {
            Microsoft.UI.Input.PointerPoint pt = e.GetCurrentPoint(root);
            if (pt.PointerDeviceType != PointerDeviceType.Mouse && pt.PointerDeviceType != PointerDeviceType.Pen)
                return;
            if (!pt.Properties.IsLeftButtonPressed)
                return;
            if (IsInteractive(e.OriginalSource as DependencyObject))
                return;
            AppWindow? win = getWindow();
            if (win == null)
                return;
            if (!GetCursorPos(out POINT startCursor))
                return;
            PointInt32 startWin = win.Position;
            int offsetX = startCursor.X - startWin.X;
            int offsetY = startCursor.Y - startWin.Y;
            bool dragging = false;

            void End()
            {
                try
                {
                    root.PointerMoved -= OnMove;
                    root.PointerReleased -= OnUp;
                    root.PointerCaptureLost -= OnCancel;
                    root.ReleasePointerCapture(e.Pointer);
                }
                catch { }
            }
            void OnMove(object? ss, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs me)
            {
                try
                {
                    if (!me.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
                    {
                        End();
                        return;
                    }
                    if (!GetCursorPos(out POINT cur))
                        return;
                    if (!dragging
                        && Math.Abs(cur.X - startCursor.X) < MoveThresholdPx
                        && Math.Abs(cur.Y - startCursor.Y) < MoveThresholdPx)
                        return;
                    dragging = true;
                    win.Move(new PointInt32(cur.X - offsetX, cur.Y - offsetY));
                }
                catch { End(); }
            }
            void OnUp(object? ss, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs ue) => End();
            void OnCancel(object? ss, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs ce) => End();

            root.PointerMoved += OnMove;
            root.PointerReleased += OnUp;
            root.PointerCaptureLost += OnCancel;
            try { root.CapturePointer(e.Pointer); }
            catch { End(); }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Window drag failed."); }
    }

    /// <summary>True when the press hit an interactive control (drag must NOT start).</summary>
    private static bool IsInteractive(DependencyObject? node)
    {
        while (node != null)
        {
            if (node is TextBox or PasswordBox or RichEditBox or AutoSuggestBox
                or ComboBox or NumberBox or Slider or ToggleSwitch)
                return true;
            if (node is ButtonBase or AppBarButton or MenuFlyoutItem or SelectorItem
                or NavigationViewItem or PivotHeaderItem or Thumb or ScrollBar)
                return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }
}
