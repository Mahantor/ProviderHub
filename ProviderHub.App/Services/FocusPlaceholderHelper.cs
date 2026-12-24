using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ProviderHub.App.Services;

/// <summary>
/// Attached behavior: hides placeholder/help text while a text field has focus
/// and restores it on blur when the field is still empty. Enabled app-wide via
/// the TextBox/PasswordBox/AutoSuggestBox styles in App.xaml, so every field —
/// including ones created in code-behind dialogs — behaves the same.
/// </summary>
public static class FocusPlaceholder
{
    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(FocusPlaceholder), new PropertyMetadata(false, OnChanged));

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Control control)
        {
            if (e.NewValue is true)
            {
                control.GotFocus += HideOnFocus;
                control.LostFocus += RestoreOnBlur;
            }
            else
            {
                control.GotFocus -= HideOnFocus;
                control.LostFocus -= RestoreOnBlur;
            }
        }
    }

    private static void HideOnFocus(object sender, RoutedEventArgs e)
    {
        switch (sender)
        {
            case TextBox box:
                if (box.Tag is not string)
                    box.Tag = box.PlaceholderText ?? string.Empty;
                box.PlaceholderText = string.Empty;
                break;
            case PasswordBox pass:
                if (pass.Tag is not string)
                    pass.Tag = pass.PlaceholderText ?? string.Empty;
                pass.PlaceholderText = string.Empty;
                break;
            case AutoSuggestBox suggest:
                if (suggest.Tag is not string)
                    suggest.Tag = suggest.PlaceholderText ?? string.Empty;
                suggest.PlaceholderText = string.Empty;
                break;
        }
    }

    private static void RestoreOnBlur(object sender, RoutedEventArgs e)
    {
        switch (sender)
        {
            case TextBox box when string.IsNullOrEmpty(box.Text):
                if (box.Tag is string saved)
                    box.PlaceholderText = saved;
                break;
            case PasswordBox pass when string.IsNullOrEmpty(pass.Password):
                if (pass.Tag is string savedPass)
                    pass.PlaceholderText = savedPass;
                break;
            case AutoSuggestBox suggest when string.IsNullOrEmpty(suggest.Text):
                if (suggest.Tag is string savedSuggest)
                    suggest.PlaceholderText = savedSuggest;
                break;
        }
    }
}
