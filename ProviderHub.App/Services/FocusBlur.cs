using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ProviderHub.App.Services;

/// <summary>
/// Global click-to-blur: WinUI keeps the glow + caret on a TextBox when the
/// user clicks empty space, because panels are not focusable. This attaches a
/// PointerPressed handler (handledEventsToo, so inner handled presses are
/// still seen) that guarantees a focus transfer on every press:
/// - press on an editable text input → untouched (natural typing target);
/// - press on another interactive control (button, checkbox, combobox, list
///   item, …) → focused explicitly, so the old input always loses focus even
///   if the framework wouldn't move it;
/// - press on empty space → focus moves to the page/dialog container (blur).
/// The event is never marked handled so clicks pass through. Does not touch
/// Tag (used by FocusPlaceholder). Works app-wide: shell root covers all
/// pages, AttachDialog covers popups/dialogs built in code-behind.
/// </summary>
public static class FocusBlur
{
    public static void Attach(FrameworkElement root, Func<Control?> focusTarget)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(focusTarget);
        root.AddHandler(
            UIElement.PointerPressedEvent,
            new PointerEventHandler((s, e) =>
            {
                try
                {
                    DependencyObject? source = e.OriginalSource as DependencyObject;
                    if (IsEditableInput(source)) return;
                    Control? hit = NearestControl(source);
                    if (hit != null && !ReferenceEquals(hit, root))
                    {
                        hit.Focus(FocusState.Pointer);
                        return;
                    }
                    Control? target = focusTarget();
                    target?.Focus(FocusState.Pointer);
                }
                catch (Exception ex) { Serilog.Log.Warning(ex, "Click-to-blur failed."); }
            }),
            true);
    }

    public static void AttachDialog(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        dialog.Loaded += (_, _) =>
        {
            if (dialog.Content is FrameworkElement root)
            {
                Attach(root, () => dialog);
                // Window-drag from dialog empty space too (same interactive guard).
                WindowDrag.Attach(root, () => App.MainWindow?.AppWindow);
            }
        };
    }

    private static bool IsEditableInput(DependencyObject? node)
    {
        while (node != null)
        {
            if (node is TextBox or PasswordBox or RichEditBox or AutoSuggestBox)
                return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private static Control? NearestControl(DependencyObject? node)
    {
        while (node != null)
        {
            if (node is Control control) return control;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }
}
