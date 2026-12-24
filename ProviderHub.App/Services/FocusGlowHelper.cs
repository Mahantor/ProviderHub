using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ProviderHub.App.Services;

/// <summary>
/// Attached focus accent for text inputs — the XAML equivalent of the CSS
/// ":focus" pattern (this is a WinUI 3 / XAML project, so there is no
/// input[type], :focus-within or box-shadow here).
///
/// Rule 1 (vertical centering) is handled by the global styles in App.xaml
/// (VerticalContentAlignment=Center + symmetric Padding).
///
/// Rules 2–4 (focus): on GotFocus the border turns accent; on LostFocus the
/// original border is restored. The ring SHAPE itself is drawn by the stock
/// control template, which reads the App.xaml override
/// TextControlBorderThemeThicknessFocused = uniform 2px (the stock 1,1,1,2
/// value rendered as a stray right-edge line).
///
/// CRITICAL — what this helper must NEVER do (verified by user report):
/// assign Shadow / Translation. The old version set a shared ThemeShadow +
/// Translation Z=12 on focus. That lifted layer rendered as a translucent
/// "glassy box" floating over the text field (the thin right-edge line), and
/// behind the inner × DeleteButton it looked like a glassy square sticking
/// out of the box. BorderBrush is a flat uniform swap so it is safe; depth
/// effects are owned solely by the template now. GotFocus fires for BOTH
/// mouse clicks and keyboard Tab navigation, so the accent is a valid
/// accessible cue (the keyboard FocusVisual is additionally restyled — not
/// removed — via the FocusVisual* setters in App.xaml). Enabled app-wide via
/// the TextBox / PasswordBox / AutoSuggestBox / NumberBox styles, so
/// code-behind dialog fields get it too.
/// </summary>
public static class FocusGlow
{
    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(FocusGlow), new PropertyMetadata(false, OnChanged));

    private static readonly DependencyProperty OriginalBorderBrushProperty =
        DependencyProperty.RegisterAttached("OriginalBorderBrush", typeof(Brush), typeof(FocusGlow), new PropertyMetadata(null));

    private static readonly DependencyProperty HasSavedProperty =
        DependencyProperty.RegisterAttached("HasSaved", typeof(bool), typeof(FocusGlow), new PropertyMetadata(false));

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Control control)
        {
            if (e.NewValue is true)
            {
                control.GotFocus += ApplyGlow;
                control.LostFocus += RemoveGlow;
            }
            else
            {
                control.GotFocus -= ApplyGlow;
                control.LostFocus -= RemoveGlow;
            }
        }
    }

    private static void ApplyGlow(object sender, RoutedEventArgs e)
    {
        if (sender is not Control control) return;
        try
        {
            if (!(bool)control.GetValue(HasSavedProperty))
            {
                control.SetValue(OriginalBorderBrushProperty, control.BorderBrush);
                control.SetValue(HasSavedProperty, true);
            }
            // Uniform accent border (propagates via TemplateBinding — symmetric
            // on all sides). No Shadow / Translation: depth layers rendered as
            // a glassy overlay box + a glassy tile behind the × clear button.
            control.BorderBrush = ResolveAccentBrush();
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Focus glow apply failed."); }
    }

    private static void RemoveGlow(object sender, RoutedEventArgs e)
    {
        if (sender is not Control control) return;
        try
        {
            if ((bool)control.GetValue(HasSavedProperty))
            {
                control.BorderBrush = (Brush)control.GetValue(OriginalBorderBrushProperty);
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Focus glow remove failed."); }
    }

    private static Brush ResolveAccentBrush()
    {
        try
        {
            if (Application.Current.Resources.TryGetValue("AccentFillColorDefaultBrush", out object? brush) && brush is Brush b)
                return b;
            if (Application.Current.Resources.TryGetValue("SystemAccentColor", out object? color) && color is Color c)
                return new SolidColorBrush(c);
        }
        catch { }
        return new SolidColorBrush(Color.FromArgb(255, 0, 120, 212));
    }
}
