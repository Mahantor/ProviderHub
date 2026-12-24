using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.App.ViewModels;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Services;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.App.Views;

public sealed partial class ProvidersPage : Page
{
    private readonly ProvidersViewModel _vm;

    public string SearchText
    {
        get => _vm.SearchTerm;
        set => _vm.SearchTerm = value;
    }

    public ProvidersViewModel Vm => _vm;

    public ProvidersPage()
    {
        InitializeComponent();
        _vm = App.Host.Services.GetRequiredService<ProvidersViewModel>();
        DataContext = _vm;
        // Keep this page cached: GoBack then returns to THIS instance (with its
        // _returnProviderId + scroller intact) instead of building a fresh page
        // that always starts at the top of the list.
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        Loaded += async (_, _) =>
        {
            try
            {
                // Guard: on GoBack OnNavigatedTo runs FIRST (load + restore),
                // then this cached page re-fires Loaded — skip it so we don't
                // reload again and ScrollToTop() over the restored position.
                if (_suppressLoadedReload)
                {
                    _suppressLoadedReload = false;
                    return;
                }
                // Entering via the Providers TAB (fresh navigation) plays the
                // card entrance animation and lands on TOP of the list; coming
                // back from Keys & Models restores the previous card with NO
                // animation replay (see OnNavigatedTo: only a Back keeps the
                // return target).
                bool returning = _returnProviderId.HasValue;
                SetCardAnimation(!returning);
                await _vm.LoadAsync(CancellationToken.None);
                if (returning)
                    RestoreScrollToReturnCard();
                else
                    ScrollToTop();
            }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Providers load failed."); }
        };
    }

    /// <summary>
    /// Tab clicks / fresh navigations (New) land on top of the list; a Back
    /// from Keys &amp; Models restores the previous card position.
    /// NOTE: this cached page ALSO re-fires Loaded after OnNavigatedTo on
    /// GoBack — the _suppressLoadedReload guard stops the double reload that
    /// used to jump back to the top of the list.
    /// </summary>
    /// <summary>
    /// Set when OnNavigatedTo already handled a Back return (load + scroll
    /// restore). The cached page re-fires Loaded AFTER OnNavigatedTo on GoBack
    /// — without this guard Loaded would reload again and ScrollToTop(),
    /// undoing the restore and jumping to the top of the list.
    /// </summary>
    private bool _suppressLoadedReload;

    protected override async void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        bool returning = e.NavigationMode == Microsoft.UI.Xaml.Navigation.NavigationMode.Back
            && _returnProviderId.HasValue;
        if (!returning)
            _returnProviderId = null;
        else
            _suppressLoadedReload = true; // Loaded re-fires right after — skip it.
        try
        {
            SetCardAnimation(!returning);
            await _vm.LoadAsync(CancellationToken.None);
            if (returning)
                RestoreScrollToReturnCard();
            else
                ScrollToTop();
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Providers reload failed."); }
    }

    /// <summary>Instant jump to the top of the list (tab entries, tab re-clicks).</summary>
    public void ScrollToTop()
    {
        try { ProvidersScroller?.ChangeView(null, 0, null, true); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Scroll to top failed."); }
    }

    /// <summary>
    /// Toggles the card entrance animation. The XAML keeps
    /// ItemContainerTransitions ON for fresh tab entries; on return from
    /// detail the transition collection is cleared so rows appear instantly
    /// with no replay. Re-enabled on the next fresh entry (see Loaded).
    /// </summary>
    private static readonly Microsoft.UI.Xaml.Media.Animation.TransitionCollection NoCardAnimation = new();

    private void SetCardAnimation(bool enabled)
    {
        try
        {
            if (enabled)
            {
                if (Application.Current.Resources.TryGetValue("FastItemTransitions", out object? t)
                    && t is Microsoft.UI.Xaml.Media.Animation.TransitionCollection tc)
                    ProvidersList.ItemContainerTransitions = tc;
            }
            else
            {
                ProvidersList.ItemContainerTransitions = NoCardAnimation;
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Card animation toggle failed."); }
    }

    /// <summary>
    /// Remembers which provider card opened Keys &amp; Models. On return
    /// (GoBack → same cached page → Loaded → LoadAsync), the list is rebuilt
    /// and the scroller jumps back to that card instead of the top.
    /// Cleared after use so plain visits always start at the top.
    /// </summary>
    private Guid? _returnProviderId;

    /// <summary>
    /// Exact scroll offset when leaving to detail (position-based restore —
    /// immune to container/virtualization timing; card lookup is the fallback).
    /// </summary>
    private double _returnScrollOffset;

    /// <summary>Finds the FrameworkElement (card root) bound to a provider id.</summary>
    private FrameworkElement? FindCardElement(Guid providerId)
    {
        try
        {
            int scanned = 0, containers = 0;
            foreach (object item in ProvidersList.Items)
            {
                scanned++;
                if (item is not ProviderCardViewModel card || card.Provider.Id != providerId)
                    continue;
                object? c = ProvidersList.ContainerFromItem(item);
                if (c is FrameworkElement el)
                    return el;
                Serilog.Log.Warning("Return card {Id} found in Items but container is {Container}.", providerId, c?.GetType().Name ?? "(null)");
                return null;
            }
            Serilog.Log.Warning("Return card {Id} not in Items (scanned {Scanned}, total {Total}).", providerId, scanned, ProvidersList.Items.Count);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Card lookup failed."); }
        return null;
    }

    private async void RestoreScrollToReturnCard()
    {
        Guid? id = _returnProviderId;
        double savedOffset = _returnScrollOffset;
        _returnProviderId = null;
        _returnScrollOffset = 0;
        try
        {
            // Wait for layout to settle first: right after LoadAsync the
            // ScrollableHeight is stale (0 or old), so ChangeView either
            // rejects or lands somewhere else. One layout pass fixes it.
            for (int w = 0; w < 10; w++)
            {
                try { ProvidersScroller.UpdateLayout(); } catch { }
                await Task.Delay(30);
                try
                {
                    if (ProvidersScroller.ScrollableHeight > 0) break;
                }
                catch { }
            }
            // Primary: jump straight to the saved offset (exact position we
            // left from — no container lookup, no timing dependence).
            if (savedOffset > 0)
            {
                double clamped = savedOffset;
                try
                {
                    if (clamped > ProvidersScroller.ScrollableHeight)
                        clamped = ProvidersScroller.ScrollableHeight;
                }
                catch { }
                for (int i = 0; i < 5; i++)
                {
                    try
                    {
                        if (ProvidersScroller.ChangeView(null, clamped, null, true) == true)
                        {
                            await Task.Delay(80);
                            double landed = 0;
                            try { landed = ProvidersScroller.VerticalOffset; } catch { }
                            Serilog.Log.Information("Scrolled back to offset {Offset} (landed {Landed}).", clamped, landed);
                            // Verify: if we landed >2px off (card heights
                            // shifted after reload), correct via the card.
                            if (Math.Abs(landed - clamped) > 2 && id.HasValue)
                                await CorrectScrollToCardAsync(id.Value);
                            return;
                        }
                    }
                    catch { }
                    await Task.Delay(60);
                }
            }
            if (!id.HasValue) return;
            // Fallback: locate the card element (may need layout frames).
            FrameworkElement? el = null;
            for (int attempt = 0; attempt < 10 && el == null; attempt++)
            {
                el = FindCardElement(id.Value);
                if (el != null) break;
                await Task.Delay(50);
                // Let layout run between attempts.
                try { ProvidersList.UpdateLayout(); } catch { }
            }
            if (el == null)
            {
                Serilog.Log.Warning("Return card {Id} not found — staying at top.", id.Value);
                return;
            }
            // Instant jump, NO animation on return. Direct ChangeView on the
            // outer scroller (computed from the card position) — reliable,
            // unlike StartBringIntoView which silently no-ops here.
            try
            {
                // p.Y is ALREADY content-relative (TransformToVisual(Content)),
                // so target = p.Y directly. Adding VerticalOffset again would
                // overshoot (the old "landed on card 9 instead of 5" bug) and
                // ChangeView clamps/rejects out-of-range targets.
                Windows.Foundation.Point p = el.TransformToVisual((UIElement)ProvidersScroller.Content)
                    .TransformPoint(new Windows.Foundation.Point(0, 0));
                double target = p.Y;
                if (target < 0) target = 0;
                if (target > ProvidersScroller.ScrollableHeight) target = ProvidersScroller.ScrollableHeight;
                bool ok = ProvidersScroller.ChangeView(null, target, null, true);
                Serilog.Log.Information("Scroll restore: cardY={CardY} target={Target} max={Max} changeView={Ok}.",
                    p.Y, target, ProvidersScroller.ScrollableHeight, ok);
            }
            catch
            {
                el.StartBringIntoView(new BringIntoViewOptions
                {
                    VerticalAlignmentRatio = 0,
                    VerticalOffset = 0,
                    AnimationDesired = false
                });
            }
            Serilog.Log.Information("Scrolled back to card {Id}.", id.Value);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Scroll restore failed."); }
    }

    /// <summary>
    /// Second-pass correction: after an offset jump, the card may sit a few px
    /// off (its height changed on reload — new NOTE badge / new test counts
    /// rewrap the stats line). Nudge exactly onto the card top.
    /// </summary>
    private async Task CorrectScrollToCardAsync(Guid providerId)
    {
        try
        {
            FrameworkElement? el = null;
            for (int attempt = 0; attempt < 6 && el == null; attempt++)
            {
                el = FindCardElement(providerId);
                if (el != null) break;
                await Task.Delay(50);
                try { ProvidersList.UpdateLayout(); } catch { }
            }
            if (el == null) return;
            Windows.Foundation.Point p = el.TransformToVisual((UIElement)ProvidersScroller.Content)
                .TransformPoint(new Windows.Foundation.Point(0, 0));
            if (Math.Abs(p.Y) < 1.5) return; // already exact
            double target = p.Y;
            if (target < 0) target = 0;
            if (target > ProvidersScroller.ScrollableHeight) target = ProvidersScroller.ScrollableHeight;
            ProvidersScroller.ChangeView(null, target, null, true);
            Serilog.Log.Information("Scroll corrected onto card {Id} (was off by {Off}px).", providerId, p.Y);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Scroll correction failed."); }
    }

    /// <summary>
    /// Live search: every keystroke re-filters immediately (debounced 300ms —
    /// LoadAsync hits SQLite per keystroke, so rapid typing collapses into one
    /// query and never floods the DB).
    /// </summary>
    private System.Threading.CancellationTokenSource? _searchCts;

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new System.Threading.CancellationTokenSource();
        System.Threading.CancellationToken ct = _searchCts.Token;
        _ = DebouncedSearchAsync(_vm, ct);

        static async Task DebouncedSearchAsync(ProvidersViewModel vm, System.Threading.CancellationToken ct)
        {
            try
            {
                await Task.Delay(300, ct).ConfigureAwait(false);
                await vm.LoadAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Live search failed."); }
        }
    }

    private async void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        _searchCts?.Cancel();
        await _vm.SearchAsync();
    }

    /// <summary>Sort ComboBox → ViewModel sort mode (re-applies immediately).</summary>
    private async void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox box) return;
        ProviderSortMode mode = box.SelectedIndex switch
        {
            1 => ProviderSortMode.Name,
            2 => ProviderSortMode.MostKeys,
            3 => ProviderSortMode.MostWorkingKeys,
            4 => ProviderSortMode.MostWorkingModels,
            _ => ProviderSortMode.RecentlyCreated
        };
        try { await _vm.SetSortModeAsync(mode); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Sort change failed."); }
    }

    /// <summary>Tab-wide Test All Keys (stoppable via OnStopKeyTests).</summary>
    private async void OnTestAllKeys(object sender, RoutedEventArgs e)
    {
        try
        {
            await _vm.TestAllKeysAsync();
            ShowProvidersBar("Key tests finished.", InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Tab-wide key tests failed.");
            ShowProvidersBar(ex.Message, InfoBarSeverity.Error);
        }
    }

    private void OnStopKeyTests(object sender, RoutedEventArgs e) => _vm.CancelKeyTests();

    /// <summary>Tab-wide Test All Models (stoppable via OnStopModelTests).</summary>
    private async void OnTestAllModels(object sender, RoutedEventArgs e)
    {
        try
        {
            await _vm.TestAllModelsAsync();
            ShowProvidersBar("Model tests finished.", InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Tab-wide model tests failed.");
            ShowProvidersBar(ex.Message, InfoBarSeverity.Error);
        }
    }

    private void OnStopModelTests(object sender, RoutedEventArgs e) => _vm.CancelModelTests();

    /// <summary>
    /// Resolves the card behind a button click. Tag carries it in the normal
    /// path; DataContext is the fallback when virtualization recycles the tag.
    /// </summary>
    private static ProviderCardViewModel? CardFrom(object sender)
    {
        if ((sender as FrameworkElement)?.Tag is ProviderCardViewModel fromTag)
            return fromTag;
        if ((sender as FrameworkElement)?.DataContext is ProviderCardViewModel fromCtx)
            return fromCtx;
        return null;
    }

    /// <summary>
    /// Builds a small clipboard "paste" affordance bound to a TextBox: replaces
    /// the box content with the clipboard text (never appends). Used for
    /// Base URL / Display name (Add+Edit provider) and Model ID (Add model).
    /// </summary>
    internal static Button BuildPasteButton(TextBox target)
    {
        ArgumentNullException.ThrowIfNull(target);
        Button paste = new()
        {
            Tag = target,
            MinWidth = 0,
            MinHeight = 0,
            MaxWidth = 104,
            // NOTE: 40px matches the app-wide button/input height
            // (TouchMinButtonHeight) so the button aligns 1:1 with the text
            // field. Bottom-aligned (not Centered): the target TextBox carries
            // a Header row on top, so centering against the WHOLE TextBox would
            // float the button above the field. Bottom + 40px height pins it
            // exactly over the 40px input field.
            Height = 40,
            Padding = new Thickness(6, 4, 6, 4),
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Bottom,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new FontIcon { Glyph = "\uE8C8", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 },
                    new TextBlock { Text = "Paste", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.85 }
                }
            }
        };
        ToolTipService.SetToolTip(paste, "Replace with clipboard text");
        paste.Click += OnPasteReplaceClick;
        return paste;
    }

    internal static async void OnPasteReplaceClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is not TextBox target) return;
            Windows.ApplicationModel.DataTransfer.DataPackageView data = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (!data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
            string text = (await data.GetTextAsync())?.Trim() ?? string.Empty;
            if (text.Length == 0) return;
            // REPLACE the whole content (never append).
            target.Text = text;
            target.Focus(FocusState.Programmatic);
            target.SelectionStart = target.Text.Length;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard paste failed.");
        }
    }

    /// <summary>
    /// Wraps a TextBox + trailing Paste button in one row. The Paste button is
    /// width-CAPPED (MaxWidth) and the row clips to bounds so the button can
    /// never overflow the dialog's right edge (fixes the clipped/overflowing
    /// Paste buttons on narrow dialogs).
    /// Single-line fields pin the button to the BOTTOM (aligned with the 40px
    /// input under its header); multiline fields (keys / manual models) pin it
    /// to the TOP so it sits next to the first line, not the middle.
    /// </summary>
    internal static Grid WrapWithPasteButton(TextBox target, bool alignTop = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        Grid row = new() { ColumnSpacing = 6, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Stretch };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 110 });
        Grid.SetColumn(target, 0);
        // NOTE: BOTH bottom-aligned by default: the TextBox total height =
        // header + 40px field, the Paste button is exactly 40px — bottom-pinning
        // lines the button up with the input field itself, never floating by
        // the header.
        target.VerticalAlignment = alignTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        target.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.Children.Add(target);
        Button paste = BuildPasteButton(target);
        paste.MaxWidth = 104;
        paste.VerticalAlignment = alignTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        // NOTE: multiline header + field is tall — nudge the top-pinned button
        // down past the header row so it aligns with the first text line.
        if (alignTop) paste.Margin = new Thickness(0, 28, 0, 0);
        Grid.SetColumn(paste, 1);
        row.Children.Add(paste);
        return row;
    }

    /// <summary>Detaches a shared TextBox from its previous paste-row wrapper.</summary>
    internal static void DetachFromParent(FrameworkElement element)
    {
        if ((element.Parent as Panel)?.Children is UIElementCollection siblings)
            siblings.Remove(element);
    }

    private void ShowProvidersBar(string message, InfoBarSeverity severity)
    {
        ProvidersBar.Message = message;
        ProvidersBar.Severity = severity;
        ProvidersBar.IsOpen = true;
    }

    private async void OnCopyUrl(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ProviderCardViewModel card)
        {
            Serilog.Log.Warning("Copy Base URL clicked but no card resolved.");
            return;
        }
        try
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            IReadOnlyList<ProviderBaseUrl> extras = await db.BaseUrls.GetAllByProviderAsync(card.Provider.Id);
            if (extras.Count > 0)
            {
                await ProviderDetailPage.ShowBaseUrlPickerAsync(card.DisplayName, card.Provider.BaseUrl.OriginalValue, extras, XamlRoot);
                return;
            }
            await _vm.CopyBaseUrlAsync(card);
            ShowProvidersBar($"Base URL of '{card.DisplayName}' copied.", InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Copy Base URL failed.");
            ShowProvidersBar(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void OnCopyAllKeys(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ProviderCardViewModel card)
        {
            Serilog.Log.Warning("Copy All Keys clicked but no card resolved.");
            return;
        }
        try
        {
            await _vm.CopyAllKeysAsync(card, CancellationToken.None);
            ShowProvidersBar($"Keys of '{card.DisplayName}' copied.", InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Copy All Keys failed for '{Name}'.", card.DisplayName);
            ShowProvidersBar(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void OnOpenKeys(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ProviderCardViewModel card)
        {
            Serilog.Log.Warning("Keys & Models clicked but no card resolved.");
            ShowProvidersBar("Could not open this provider — card context lost.", InfoBarSeverity.Error);
            return;
        }
        Serilog.Log.Information("Opening detail for '{Name}'.", card.DisplayName);
        // Remember the card + exact scroll offset BEFORE navigating: on return
        // (GoBack) the offset is restored directly (immune to container timing);
        // the card id is the fallback.
        _returnProviderId = card.Provider.Id;
        try { _returnScrollOffset = ProvidersScroller?.VerticalOffset ?? 0; } catch { }
        bool ok = await _vm.ShowKeysAsync(card);
        if (!ok)
        {
            ShowProvidersBar(_vm.StatusMessage.Length > 0 ? _vm.StatusMessage : $"Could not open '{card.DisplayName}'.", InfoBarSeverity.Error);
            return;
        }
        // Clear the search on the way into detail: when the user comes back,
        // the box is empty and the full unfiltered list is showing.
        try
        {
            _searchCts?.Cancel();
            await _vm.ClearSearchAsync();
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Clearing search after opening detail failed."); }
    }

    private bool _deleteBusy;

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ProviderCardViewModel card)
        {
            Serilog.Log.Warning("Delete clicked but no card resolved.");
            return;
        }
        // Guard: double-clicking Delete opened TWO stacked confirms; the first
        // confirm's result then raced the second dialog (WinUI allows only one
        // open ContentDialog) and the delete silently never ran — looking like
        // "first delete does nothing, second works".
        if (_deleteBusy)
        {
            Serilog.Log.Warning("Delete already in progress for '{Name}' — ignoring double-click.", card.DisplayName);
            return;
        }
        _deleteBusy = true;
        try
        {
            ContentDialog dialog = new()
            {
                Title = "Delete provider?",
                Content = $"'{card.DisplayName}' and all its API keys will be deleted.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot
            };
            try
            {
                ContentDialogResult result = await dialog.ShowAsync();
                Serilog.Log.Information("Delete confirm for '{Name}': result={Result}.", card.DisplayName, result);
                if (result == ContentDialogResult.Primary)
                {
                    await _vm.DeleteAsync(card, CancellationToken.None);
                    Serilog.Log.Information("Deleted provider '{Name}'.", card.DisplayName);
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Delete provider failed for '{Name}'.", card.DisplayName);
                ShowProvidersBar(ex.Message, InfoBarSeverity.Error);
            }
        }
        finally
        {
            _deleteBusy = false;
        }
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (CardFrom(sender) is not ProviderCardViewModel card)
        {
            Serilog.Log.Warning("Edit clicked but no card resolved.");
            return;
        }
        try
        {
            EditProviderDialog dialog = new(card.Provider) { XamlRoot = XamlRoot };
            // NOTE: the dialog closes via Hide() (result None) on save — WasSaved is the signal.
            await dialog.ShowAsync();
            if (dialog.WasSaved)
                await _vm.LoadAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Edit provider failed for '{Name}'.", card.DisplayName);
            ShowProvidersBar(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void OnAddProvider(object sender, RoutedEventArgs e)
    {
        // NOTE: window-level XamlRoot (not the page's) so the popup centers on
        // the WINDOW instead of docking toward the content area.
        Microsoft.UI.Xaml.XamlRoot root = App.MainWindow?.Content?.XamlRoot ?? XamlRoot;
        AddProviderDialog dialog = new() { XamlRoot = root };
        ContentDialogResult result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && dialog.CreatedProvider != null)
        {
            await _vm.LoadAsync(CancellationToken.None);
            // NOTE: no auto-navigation to Keys & Models (per user request) —
            // stay on the Providers list showing the new card.
        }
    }
}

/// <summary>
/// OmniRoute-style add-provider wizard: pick a catalog preset (or custom) →
/// enter credentials → "Validate, save and test" → result summary.
/// </summary>
public sealed class AddProviderDialog : ContentDialog
{
    private enum Step { Catalog, Credentials, Result }

    // NOTE: ContentDialogMaxWidth is the REAL width cap (the plain MaxWidth
    // above is ignored by the dialog template). Usable content stays below it
    // so inner TextBox chrome (e.g. the × clear button) never clips on the right.
    // Uniform 12px rhythm across all three steps (catalog / credentials / result).
    // Width math: dialog cap 700 − ContentDialogPadding 24×2 = 652 usable.
    // Inner 600 + 16 right gutter = 616 < 652, so text stretches to the bar
    // with a gap and never wraps early.
    private readonly StackPanel _root = new() { Spacing = 12, MinWidth = 480, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Stretch };
    // Scrollable BODY ONLY: covers form fields, never the dialog button row.
    // ContentDialog renders its own buttons OUTSIDE Content, so they stay fixed
    // (sticky) while the body scrolls.
    // PINK-ARROW FIX #1 (extra scrollbar): the outer bar is enabled ONLY for
    // the Credentials/Result steps (long forms on small viewports) via
    // SetOuterScroll(true). The Catalog step calls SetOuterScroll(false) — the
    // _catalogList scrolls INTERNALLY with its own bar, so no stray bar ever
    // sits on the right of the picker window when everything fits.
    // NOTE: the bar is the NATIVE WinUI 3 ScrollBar — it follows the app theme
    // automatically (dark theme → dark bar via ThemeService), so no custom
    // retemplate. The 16px right gutter below keeps text clear of any thumb,
    // and scroll chaining lets the inner key-box hand scroll off to this bar.
    private readonly ScrollViewer _scroller = new()
    {
        VerticalScrollMode = ScrollMode.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        IsVerticalScrollChainingEnabled = true,
        MaxHeight = 460
    };
    /// <summary>
    /// Toggles the OUTER dialog scrollbar. Catalog = OFF (list scrolls
    /// internally); Credentials/Result/Testing = ON (long forms need it).
    /// </summary>
    private void SetOuterScroll(bool enabled)
    {
        _scroller.VerticalScrollMode = enabled ? ScrollMode.Auto : ScrollMode.Disabled;
        _scroller.VerticalScrollBarVisibility = enabled ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }
    // PINK-ARROW FIX #2 ("empty box"): the old bare TextBox looked like an
    // empty rectangle. AutoSuggestBox with a loupe (QueryIcon) reads
    // unmistakably as a search field; same Text/TextChanged API as before.
    private readonly AutoSuggestBox _searchBox = new() { PlaceholderText = "Search providers…", QueryIcon = new SymbolIcon(Symbol.Find), MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListView _catalogList = new() { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 320, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _nameBox = new() { Header = "Display name" };
    private readonly TextBox _urlBox = new() { Header = "Base URL", PlaceholderText = "https://api.example.com/v1" };
    private readonly ComboBox _typeBox = new()
    {
        Header = "API type",
        ItemsSource = new[] { "OpenAI Compatible", "Anthropic Compatible", "Custom REST" },
        SelectedIndex = 0,
        MaxWidth = 600,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly TextBox _keyBox = new()
    {
        Header = "API keys (optional — one per line)",
        PlaceholderText = "sk-abc123...\nsk-def456...\nMy label|sk-ghi789...",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 96,
        // NOTE: true multiline box with its OWN internal scroll (capped) so it
        // never stretches the dialog: long pastes scroll inside the box; the
        // outer _scroller is the fallback for small viewports.
        MaxHeight = 200,
        MaxWidth = 600,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    // Manual models typed up-front (same kind the user can add later on the
    // Keys & Models page): one model id per line, saved as IsSynced=false.
    private readonly TextBox _modelBox = new()
    {
        Header = "Manual models (optional — one per line)",
        PlaceholderText = "gpt-4o-mini\ngpt-4o\nmy-finetune-v1...",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 72,
        MaxHeight = 160,
        MaxWidth = 600,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly Button _getKeyButton = new() { Content = "↗ Get API Key" };
    private readonly TextBlock _hintBlock = new() { Opacity = 0.75, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontSize = 13 };
    private readonly StackPanel _credentialsPanel = new() { Spacing = 12 };
    private readonly StackPanel _resultPanel = new() { Spacing = 12 };

    // Standard centered loading state (replaces the old bare _busy ring):
    // animated ProgressRing + live status line, centered in the dialog.
    private readonly ProgressRing _busyRing = new()
    {
        Width = 40,
        Height = 40,
        IsActive = false,
        Visibility = Visibility.Collapsed,
        HorizontalAlignment = HorizontalAlignment.Center
    };
    private readonly TextBlock _busyText = new()
    {
        Text = "Working…",
        Opacity = 0.85,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed
    };
    private readonly StackPanel _busyPanel = new()
    {
        Spacing = 10,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed
    };

    // Optional auto-import switch (OFF by default): placed above the action
    // row in BuildCredentialsStep so it sits just above the dialog buttons.
    // HORIZONTAL layout: label text left, switch right (same row), so the
    // thumb + On/Off label can never slide under the text or clip.
    // Standard WinUI 3 ToggleSwitch: On/Off label is part of the switch
    // itself (OnContent/OffContent), so the state is never a stray "Off"
    // text next to the row. Title + hint stay as separate TextBlocks in the
    // horizontal card row (label left, switch right).
    private readonly ToggleSwitch _autoImportSwitch = new()
    {
        IsOn = false,
        OnContent = "On",
        OffContent = "Off",
        MinWidth = 0,
        MinHeight = 0,
        Padding = new Thickness(0),
        Margin = new Thickness(0),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _autoImportTitle = new()
    {
        Text = "Import models automatically",
        FontSize = 14,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Left
    };
    private readonly TextBlock _autoImportHint = new()
    {
        Text = "Fetch model list after connecting",
        Opacity = 0.65,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 6)
    };

    // Header title + conditional Retry button (top-right of the dialog, same row
    // as the title — NOT next to Done/Cancel). Shown only when the last attempt
    // ended with an error/warning; hidden on full success.
    private readonly TextBlock _titleText = new()
    {
        Text = "Add provider",
        FontSize = 20,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Button _retryButton = new()
    {
        Visibility = Visibility.Collapsed,
        MinWidth = 0,
        MinHeight = 0,
        Height = 32,
        Padding = new Thickness(10, 6, 10, 6),
        CornerRadius = new CornerRadius(6),
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 202, 108, 0)),
        Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Right,
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new FontIcon { Glyph = "\uE72C", FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = "Retry", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }
            }
        }
    };

    /// <summary>True when the last result-step render had any error/warning (drives Retry visibility).</summary>
    private bool _resultHasIssues;

    private ProviderCatalogEntry? _selected;
    private Step _step = Step.Catalog;
    private ProviderValidateResult? _lastValidation;

    public Provider? CreatedProvider { get; private set; }
    public ProviderValidateResult? ValidationResult => _lastValidation;

    /// <summary>Single persistent header row (built once — re-added at the top of
    /// every step so the shared _titleText/_retryButton instances never get two
    /// parents): title left, Retry right.</summary>
    private readonly Grid _headerRow;

    public AddProviderDialog()
    {
        // No built-in title — every step renders its own header row (title text
        // left + conditional Retry right) at the top of the content, which is
        // visually the dialog's title row.
        Title = null;
        CloseButtonText = "Cancel";
        PrimaryButtonText = "Next →";
        // NOTE: the REAL width cap is the ContentDialogMaxWidth resource in
        // App.xaml (780px) — the template ignores plain MaxWidth on the dialog
        // instance, so no per-dialog width code here.
        // No alignment overrides — the template centers the popup on the
        // XamlRoot by itself.
        // Scrollable body, fixed dialog button row (ContentDialog's own).
        // 16px right gutter: text stops before any scrollbar thumb instead of
        // running underneath it (pink-arrow fix — the early-wrap complaint).
        _scroller.Content = _root;
        _scroller.Padding = new Thickness(0, 0, 16, 0);
        Content = _scroller;
        DefaultButton = ContentDialogButton.Primary;
        _headerRow = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 2) };
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_titleText, 0);
        _headerRow.Children.Add(_titleText);
        Grid.SetColumn(_retryButton, 1);
        _headerRow.Children.Add(_retryButton);
        UpdateRetryVisibility();
        _retryButton.Click += (_, _) => RetryValidate();
        // Global click-outside-to-blur inside this dialog (same as MainWindow shell).
        Loaded += (_, _) => Services.FocusBlur.AttachDialog(this);
        // Diagnostic telemetry: measure the INNER content card (the _root panel),
        // not the ContentDialog frame — the frame spans the full XamlRoot by
        // design, so its bounds always look "not centered". The inner card is
        // what the user perceives as the dialog.
        Loaded += (_, _) =>
        {
            try
            {
                _root.UpdateLayout();
                double w = _root.ActualWidth, h = _root.ActualHeight;
                var t = _root.TransformToVisual(null);
                var p = t.TransformPoint(new Windows.Foundation.Point(0, 0));
                double winW = App.MainWindow?.AppWindow.Size.Width ?? 0;
                double winH = App.MainWindow?.AppWindow.Size.Height ?? 0;
                Serilog.Log.Information(
                    "AddProviderDialog card: card={W}x{H} at ({X},{Y}); window={WW}x{WH}; offset-from-center=({DX},{DY}).",
                    (int)w, (int)h, (int)p.X, (int)p.Y, winW, winH,
                    (int)(p.X + w / 2 - winW / 2), (int)(p.Y + h / 2 - winH / 2));
            }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Dialog telemetry failed."); }
        };
        // Compose the centered loading panel once (children order: ring, text).
        _busyPanel.Children.Add(_busyRing);
        _busyPanel.Children.Add(_busyText);
        // keyBox + modelBox scroll internally past their caps (attached property, code form).
        ScrollViewer.SetVerticalScrollBarVisibility(_keyBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_modelBox, ScrollBarVisibility.Auto);
        // Catalog list owns its INTERNAL scrollbar (the outer dialog bar stays
        // OFF on this step) — this is the pink-arrow fix: with MaxWidth gone
        // the list stretches to the gutter, text uses the full row width, and
        // the bar appears only when rows actually overflow MaxHeight.
        ScrollViewer.SetVerticalScrollBarVisibility(_catalogList, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollMode(_catalogList, ScrollMode.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_catalogList, ScrollBarVisibility.Disabled);
        ScrollViewer.SetHorizontalScrollMode(_catalogList, ScrollMode.Disabled);
        ScrollViewer.SetIsVerticalScrollChainingEnabled(_catalogList, true);
        BuildCatalogStep();
        PrimaryButtonClick += OnPrimaryButtonClick;
        SecondaryButtonClick += (_, _) =>
        {
            if (_step == Step.Credentials)
                BuildCatalogStep();
        };
    }

    /// <summary>Pins the shared header row at the top of the content.</summary>
    private void ShowHeader(string titleText)
    {
        _titleText.Text = titleText;
        // NOTE: _root was just Cleared by the caller, so re-adding detaches cleanly.
        _root.Children.Add(_headerRow);
        UpdateRetryVisibility();
    }

    /// <summary>Retry is visible only on the Result step when issues exist.</summary>
    private void UpdateRetryVisibility()
    {
        bool show = _step == Step.Result && _resultHasIssues && !_validating;
        _retryButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _retryButton.IsEnabled = show;
    }

    /// <summary>Re-runs the same Base URL probe without closing the dialog.</summary>
    private void RetryValidate()
    {
        if (_validating) return;
        _resultHasIssues = false;
        UpdateRetryVisibility();
        ShowTestingState("Testing…");
        _ = ValidateAndSaveAsync();
    }

    /// <summary>Intermediate "Connecting/Testing" state inside the open dialog.</summary>
    private void ShowTestingState(string statusText)
    {
        _step = Step.Credentials;
        _resultHasIssues = false;
        SetOuterScroll(true);
        _root.Children.Clear();
        ShowHeader("Add provider");
        _resultPanel.Children.Clear();
        if (!_root.Children.Contains(_busyPanel))
            _root.Children.Add(_busyPanel);
        _root.Children.Add(_resultPanel);
        SetBusy(true, statusText);
    }

    // ---------- Step: catalog ----------

    private bool _eventsWired;

    private void BuildCatalogStep()
    {
        _step = Step.Catalog;
        _resultHasIssues = false;
        // PINK-ARROW FIX #1: no outer scrollbar on the picker — the list owns
        // its own internal bar (see ctor wiring below).
        SetOuterScroll(false);
        _root.Children.Clear();
        ShowHeader("Add provider");
        PrimaryButtonText = "Next →";

        _root.Children.Add(new TextBlock
        {
            Text = "Choose a provider preset, or pick a Custom option to enter any OpenAI/Anthropic-compatible endpoint.",
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap
        });
        _root.Children.Add(_searchBox);

        // NOTE: preserve the user's query + selection across "← Back"
        // (BuildCatalogStep re-runs on every Back). Never reset to empty here.
        RefreshCatalog(_searchBox.Text);
        if (!_eventsWired)
        {
            // NOTE: BuildCatalogStep runs again on every "← Back" — wire once or handlers fire multiple times.
            _catalogList.SelectionChanged += (_, _) => SetPrimaryEnabled(_catalogList.SelectedItem != null);
            _searchBox.TextChanged += (_, _) => RefreshCatalog(_searchBox.Text);
            // NOTE: double-click / Enter on a row jumps forward (same as Next).
            _catalogList.DoubleTapped += (_, _) =>
            {
                if (_step == Step.Catalog && _catalogList.SelectedItem is ProviderCatalogEntry entry)
                {
                    _selected = entry;
                    BuildCredentialsStep();
                }
            };
            _nameBox.TextChanged += (_, _) => RefreshCredentialsValid();
            _urlBox.TextChanged += (_, _) => RefreshCredentialsValid();
            _getKeyButton.Click += (_, _) =>
            {
                if (_selected?.ApiKeyUrl != null)
                    _ = Windows.System.Launcher.LaunchUriAsync(new Uri(_selected.ApiKeyUrl));
            };
            _eventsWired = true;
        }
        _catalogList.ItemTemplate = CreateCatalogItemTemplate();
        _root.Children.Add(_catalogList);

        SecondaryButtonText = "";
    }

    /// <summary>Catalog card: provider logo (or colored monogram fallback) + name + free badge + description + base URL.</summary>
    private static DataTemplate CreateCatalogItemTemplate()
    {
        string xaml = """
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                          xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                          xmlns:pc="using:ProviderHub.Core.Application.Services">
                <Grid Padding="10,8" ColumnSpacing="12">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="Auto" />
                        <ColumnDefinition Width="*" />
                    </Grid.ColumnDefinitions>
                    <Border Grid.Column="0" Width="38" Height="38" CornerRadius="8"
                            Background="{Binding TileBackground}" VerticalAlignment="Center"
                            BorderThickness="0" UseLayoutRounding="True">
                        <Grid Width="30" Height="30" HorizontalAlignment="Center" VerticalAlignment="Center">
                            <Image Width="30" Height="30" Source="{Binding IconPath}" Stretch="Uniform" HorizontalAlignment="Center" VerticalAlignment="Center" UseLayoutRounding="True"
                                   Visibility="{Binding HasIcon, Converter={StaticResource BoolToVisibilityConverter}}" />
                            <TextBlock Text="{Binding TextIcon}" Foreground="White" FontWeight="SemiBold"
                                       HorizontalAlignment="Center" VerticalAlignment="Center" FontSize="14"
                                       Visibility="{Binding HasIcon, Converter={StaticResource InverseBoolToVisibilityConverter}}" />
                        </Grid>
                    </Border>
                    <StackPanel Grid.Column="1" Spacing="2">
                        <StackPanel Orientation="Horizontal" Spacing="8">
                            <TextBlock Text="{Binding Name}" FontWeight="SemiBold" />
                            <Border Background="#0078D4" CornerRadius="8" Padding="6,1"
                                    Visibility="{Binding IsCustom, Converter={StaticResource BoolToVisibilityConverter}}">
                                <TextBlock Text="CUSTOM" Foreground="White" FontSize="10" FontWeight="SemiBold" />
                            </Border>
                            <Border Background="#2E7D32" CornerRadius="8" Padding="6,1"
                                    Visibility="{Binding HasFree, Converter={StaticResource BoolToVisibilityConverter}}">
                                <TextBlock Text="FREE" Foreground="White" FontSize="10" FontWeight="SemiBold" />
                            </Border>
                        </StackPanel>
                        <TextBlock Text="{Binding Description}" Opacity="0.7" FontSize="13" TextWrapping="Wrap" />
                        <TextBlock Text="{Binding BaseUrl}" Opacity="0.6" FontSize="12" FontFamily="Consolas" />
                    </StackPanel>
                </Grid>
            </DataTemplate>
            """;
        return (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(xaml);
    }

    private void RefreshCatalog(string query)
    {
        // NOTE: preserve selection across keystrokes — replacing ItemsSource
        // clears SelectedItem, which would wrongly disable Next while typing.
        // Match by stable Id; if exactly ONE row matches and nothing was
        // selected, auto-select it so Next enables (fixes the "typed '1',
        // Next still grey" UX dead-end).
        string? keepId = (_catalogList.SelectedItem as ProviderCatalogEntry)?.Id ?? _selected?.Id;
        List<ProviderCatalogEntry> matches = ProviderCatalog.Search(query).ToList();
        _catalogList.ItemsSource = matches;
        ProviderCatalogEntry? restore = !string.IsNullOrEmpty(keepId)
            ? matches.FirstOrDefault(m => string.Equals(m.Id, keepId, StringComparison.OrdinalIgnoreCase))
            : null;
        restore ??= matches.Count == 1 ? matches[0] : null;
        if (restore != null && !Equals(_catalogList.SelectedItem, restore))
            _catalogList.SelectedItem = restore;
        else
            SetPrimaryEnabled(_catalogList.SelectedItem != null);
        // NOTE: when SelectedItem is assigned above, SelectionChanged fires and
        // updates the Next button; the else-branch covers the no-change path.
    }

    // ---------- Step: credentials ----------

    private void BuildCredentialsStep()
    {
        _step = Step.Credentials;
        _resultHasIssues = false;
        // Long form → outer scrollbar allowed (only appears on overflow).
        SetOuterScroll(true);
        _root.Children.Clear();
        ShowHeader("Add provider");
        // NOTE: button row is the stock ContentDialog template (Primary /
        // Secondary / Close in template order — the WinUI platform standard).
        // No custom footer Grid here: Primary = confirm ("Validate, save and
        // test"), Secondary = "← Back" to the picker, Close = "Cancel".
        PrimaryButtonText = "Validate, save and test";
        // NOTE: seed the guard memory too — otherwise the first
        // RefreshCredentialsValid() (same value, false) could still churn.
        _appliedPrimaryEnabled = false;
        IsPrimaryButtonEnabled = false;

        _root.Children.Add(new TextBlock
        {
            Text = _selected != null ? $"Add {_selected.Name}" : "Custom provider",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 17
        });

        string? subTitle = null;
        if (_selected != null)
        {
            // NOTE: show BOTH description and hint when they differ (e.g.
            // Together has a Description plus a prepaid ApiHint) — joined, never
            // duplicated. Custom rows lead with the protocol hint.
            List<string> parts = new();
            if (_selected.IsCustom)
            {
                if (!string.IsNullOrEmpty(_selected.ApiHint)) parts.Add(_selected.ApiHint);
                if (!string.IsNullOrEmpty(_selected.Description) && _selected.Description != _selected.ApiHint) parts.Add(_selected.Description);
            }
            else
            {
                if (!string.IsNullOrEmpty(_selected.Description)) parts.Add(_selected.Description);
                if (!string.IsNullOrEmpty(_selected.ApiHint) && _selected.ApiHint != _selected.Description) parts.Add(_selected.ApiHint);
            }
            if (parts.Count > 0) subTitle = string.Join("\n", parts);
        }

        if (!string.IsNullOrEmpty(subTitle))
        {
            _hintBlock.Text = subTitle;
            _root.Children.Add(_hintBlock);
        }

        if (_selected != null && _selected.HasFree && !string.IsNullOrEmpty(_selected.FreeNote))
        {
            Border freeBadge = new()
            {
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.DarkGreen),
                CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6),
                Padding = new Thickness(10, 4, 10, 4),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            freeBadge.Child = new TextBlock { Text = "FREE: " + _selected.FreeNote, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            _root.Children.Add(freeBadge);
        }

        // NOTE: subTitle above already covers ApiHint/Description — no second
        // hint block here (adding both would detach/re-add _hintBlock twice
        // and duplicate the text).

        _credentialsPanel.Children.Clear();
        _nameBox.Text = _selected?.Name ?? string.Empty;
        // NOTE: never reuse a stale secret from a previous wizard run.
        _keyBox.Text = string.Empty;
        _modelBox.Text = string.Empty;
        // Detach shared boxes from their previous paste-row wrapper (a UIElement
        // can have only one parent; BuildCredentialsStep runs on every visit).
        ProvidersPage.DetachFromParent(_nameBox);
        ProvidersPage.DetachFromParent(_urlBox);
        ProvidersPage.DetachFromParent(_keyBox);
        ProvidersPage.DetachFromParent(_modelBox);
        // Order: API type FIRST, then name / URL / keys / manual models.
        // Paste buttons sit next to every free-text field (name, URL, keys,
        // models) — same pattern as the first rows. Multiline boxes pin the
        // button at the top (first line), single-line at the bottom (field).
        _credentialsPanel.Children.Add(_typeBox);
        _credentialsPanel.Children.Add(ProvidersPage.WrapWithPasteButton(_nameBox));
        _credentialsPanel.Children.Add(ProvidersPage.WrapWithPasteButton(_urlBox));
        _credentialsPanel.Children.Add(ProvidersPage.WrapWithPasteButton(_keyBox, alignTop: true));
        _credentialsPanel.Children.Add(ProvidersPage.WrapWithPasteButton(_modelBox, alignTop: true));

        // "Get API Key" only for custom (user-typed URL) providers: brand
        // presets have a fixed URL and the button just adds clutter there.
        // NOTE: the whole row is collapsed (not just the button) so no empty
        // gap remains in the layout.
        StackPanel keyRow = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        keyRow.Children.Add(_getKeyButton);
        bool isCustom = _selected == null
            || string.Equals(_selected.Id, "custom-openai", StringComparison.OrdinalIgnoreCase)
            || string.Equals(_selected.Id, "custom-anthropic", StringComparison.OrdinalIgnoreCase);
        keyRow.Visibility = (isCustom && _selected?.ApiKeyUrl != null) ? Visibility.Visible : Visibility.Collapsed;
        _credentialsPanel.Children.Add(keyRow);

        // Pre-fill from the catalog.
        if (_selected?.BaseUrl != null)
        {
            _urlBox.Text = _selected.BaseUrl;
            _urlBox.IsEnabled = false; // preset URL is fixed
        }
        else
        {
            _urlBox.IsEnabled = true;
            _urlBox.Text = string.Empty;
        }
        _typeBox.SelectedIndex = _selected?.AdapterType switch
        {
            ProviderAdapterType.AnthropicCompatible => 1,
            ProviderAdapterType.CustomRest => 2,
            _ => 0
        };

        RefreshCredentialsValid();

        _root.Children.Add(_credentialsPanel);
        // Auto-import switch (OFF by default) sits directly above the dialog
        // action row — last content element before the buttons. HORIZONTAL row:
        // label text left, switch right; hint below spanning both columns.
        // Dedicated card with breathing room + bottom margin so nothing clips
        // against the button row.
        _autoImportSwitch.IsOn = false;
        Grid autoImportGrid = new() { ColumnSpacing = 12 };
        autoImportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        autoImportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        autoImportGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        autoImportGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_autoImportTitle, 0);
        Grid.SetColumn(_autoImportTitle, 0);
        autoImportGrid.Children.Add(_autoImportTitle);
        Grid.SetRow(_autoImportSwitch, 0);
        Grid.SetColumn(_autoImportSwitch, 1);
        autoImportGrid.Children.Add(_autoImportSwitch);
        Grid.SetRow(_autoImportHint, 1);
        Grid.SetColumnSpan(_autoImportHint, 2);
        autoImportGrid.Children.Add(_autoImportHint);
        Border autoImportCard = new()
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 2, 0, 4),
            MinHeight = 0,
            MaxWidth = 600,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            BorderThickness = new Thickness(1),
            BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center,
            Child = autoImportGrid
        };
        _root.Children.Add(autoImportCard);
        // Centered loading panel (hidden until Validate runs).
        if (!_root.Children.Contains(_busyPanel))
            _root.Children.Add(_busyPanel);

        SecondaryButtonText = "← Back";
    }

    private void RefreshCredentialsValid()
    {
        SetPrimaryEnabled(
            !string.IsNullOrWhiteSpace(_nameBox.Text)
            && !string.IsNullOrWhiteSpace(_urlBox.Text)
            && Uri.TryCreate(_urlBox.Text.Trim(), UriKind.Absolute, out Uri? u) && u != null
            && (u.Scheme == "http" || u.Scheme == "https"));
    }

    // ---------- Step: result ----------

    private void BuildResultStep(ProviderValidateResult result, string providerName, bool saved)
    {
        _step = Step.Result;
        // Retry appears only when there is an error/warning to retry against.
        _resultHasIssues = !string.IsNullOrEmpty(result.Error) || !string.IsNullOrEmpty(result.Warning);
        // Long summary → outer scrollbar allowed (only appears on overflow).
        SetOuterScroll(true);
        _root.Children.Clear();
        ShowHeader("Add provider");
        _resultPanel.Children.Clear();
        PrimaryButtonText = "Done";
        SetPrimaryEnabled(true);
        SecondaryButtonText = "";

        bool valid = result.Valid;
        FontIcon icon = new()
        {
            Glyph = valid ? "\uE73E" : "\uE711",
            FontSize = 40,
            Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(valid ? Microsoft.UI.Colors.DarkGreen : Microsoft.UI.Colors.DarkRed)
        };

        StackPanel header = new() { Orientation = Orientation.Horizontal, Spacing = 14 };
        header.Children.Add(icon);
        StackPanel headerText = new() { Spacing = 2 };
        headerText.Children.Add(new TextBlock
        {
            Text = valid ? "Provider connected" : (saved ? "Provider saved with warnings" : "Validation failed"),
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        headerText.Children.Add(new TextBlock { Text = providerName, Opacity = 0.7 });
        header.Children.Add(headerText);
        _resultPanel.Children.Add(header);

        StackPanel stats = new() { Orientation = Orientation.Horizontal, Spacing = 18, Opacity = 0.85 };
        stats.Children.Add(new TextBlock { Text = $"{result.LatencyMs} ms" });
        if (result.StatusCode.HasValue) stats.Children.Add(new TextBlock { Text = $"HTTP {result.StatusCode}" });
        if (result.ModelsCount > 0) stats.Children.Add(new TextBlock { Text = $"{result.ModelsCount} models" });
        _resultPanel.Children.Add(stats);

        if (result.ModelsCount > 0 && result.SampleModels is { Count: > 0 })
        {
            _resultPanel.Children.Add(new TextBlock
            {
                Text = "Sample models: " + string.Join(", ", result.SampleModels),
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            });
        }

        if (!string.IsNullOrEmpty(result.Error))
        {
            _resultPanel.Children.Add(new Border
            {
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.MistyRose),
                CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6),
                Padding = new Thickness(10),
                // NOTE: explicit dark-red text — the default white-ish foreground
                // has no contrast on the light-pink fill and is unreadable.
                Child = new TextBlock
                {
                    Text = result.Error,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.DarkRed)
                }
            });
        }

        // Summary of what was persisted: key count, duplicates, imported models.
        // NOTE: explicit black text on the Honeydew fill — the default foreground
        // follows the theme (white-ish in dark theme) and is unreadable here.
        if (!string.IsNullOrEmpty(result.Warning))
        {
            _resultPanel.Children.Add(new Border
            {
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Honeydew),
                CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6),
                Padding = new Thickness(10),
                Child = new TextBlock
                {
                    Text = result.Warning,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black)
                }
            });
        }

        if (saved)
        {
            _resultPanel.Children.Add(new TextBlock
            {
                Text = "You can now open this provider to paste API keys and import its model list.",
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap
            });
        }

        _root.Children.Add(_resultPanel);
    }

    // ---------- Primary button dispatch ----------

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        switch (_step)
        {
            case Step.Catalog:
                if (_catalogList.SelectedItem is ProviderCatalogEntry entry)
                {
                    _selected = entry;
                    BuildCredentialsStep();
                }
                args.Cancel = true;
                break;

            case Step.Credentials:
                args.Cancel = true; // keep the dialog open while we validate asynchronously
                _ = ValidateAndSaveAsync();
                break;

            case Step.Result:
                // let the dialog close
                break;
        }
    }

    private bool _validating;

    // Last value actually applied to the dialog's primary button.
    // All writers go through SetPrimaryEnabled (change-guarded) so redundant
    // sets can never retrigger button visual states.
    private bool _appliedPrimaryEnabled;

    /// <summary>
    /// Single writer for the primary button's enabled state (change-guarded).
    /// ROOT-CAUSE NOTE (orange "flash" when toggling the auto-import switch):
    /// audited — the switch has NO wiring to this button (no Toggled handler;
    /// IsOn is only read inside ValidateAndSaveAsync). The flash was redundant
    /// IsEnabled sets re-firing the Normal/PointerOver visual state; guarding
    /// the assignment plus never re-enabling mid-flight removes it. Verified:
    /// RefreshCredentialsValid is only called from name/URL TextChanged.
    /// </summary>
    private void SetPrimaryEnabled(bool enabled)
    {
        if (enabled == _appliedPrimaryEnabled && IsPrimaryButtonEnabled == enabled) return;
        _appliedPrimaryEnabled = enabled;
        IsPrimaryButtonEnabled = enabled;
    }

    private async Task ValidateAndSaveAsync()
    {
        // NOTE: the primary button stays enabled while the async probe runs —
        // guard against double-tap creating duplicate providers.
        if (_validating) return;
        _validating = true;
        SetBusy(true, "Connecting to server…");
        // NOTE: set the guard's memory directly (no visual-state churn while the
        // button is ALREADY disabled — even a same-value set can flash it).
        _appliedPrimaryEnabled = false;
        IsPrimaryButtonEnabled = false;
        PrimaryButtonText = "Working…";
        try
        {
            string name = _nameBox.Text.Trim();
            NormalizedUrl url = NormalizedUrl.Parse(_urlBox.Text.Trim());
            ProviderAdapterType type = _typeBox.SelectedIndex switch
            {
                1 => ProviderAdapterType.AnthropicCompatible,
                2 => ProviderAdapterType.CustomRest,
                _ => ProviderAdapterType.OpenAICompatible
            };

            IProviderValidator validator = App.Host.Services.GetRequiredService<IProviderValidator>();
            // Multi-key input: one key per line ("label|key" or "key"). The probe
            // uses the first key; ALL keys are persisted after the provider is saved.
            // NOTE: BulkKeyParser.Parse throws on empty input — only call it when text exists.
            bool hasKeys = !string.IsNullOrWhiteSpace(_keyBox.Text);
            Core.Application.Services.BulkKeyParseResult? parsedKeys = hasKeys
                ? Core.Application.Services.BulkKeyParser.Parse(_keyBox.Text, 1)
                : null;
            if (parsedKeys != null && parsedKeys.Entries.Count == 0) hasKeys = false;
            string? probeKey = hasKeys ? parsedKeys!.Entries[0].ApiKey : null;
            SetBusy(true, hasKeys ? "Validating API keys…" : "Connecting to server…");
            ProviderValidateResult result = await validator.ValidateAsync(url, type, probeKey).ConfigureAwait(true);

            bool saved = false;
            int savedKeys = 0, skippedKeys = 0;
            int syncedModels = 0;
            List<string> keyNotes = new();
            try
            {
                IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
                IDuplicateDetector detector = App.Host.Services.GetRequiredService<IDuplicateDetector>();
                // Retry-safe: if this exact provider was already created by a previous
                // attempt in this dialog session (or exists), re-probe/update it
                // instead of throwing a duplicate error.
                Provider? provider = null;
                if (CreatedProvider != null)
                {
                    try { provider = await db.Providers.GetByIdAsync(CreatedProvider.Id).ConfigureAwait(true); }
                    catch { provider = null; }
                }
                if (provider == null)
                {
                    Provider candidate = Provider.Create(name, name, url, type, catalogId: _selected?.Id);
                    await detector.ThrowIfDuplicateAsync(candidate).ConfigureAwait(true);
                    await db.Providers.AddAsync(candidate).ConfigureAwait(true);
                    provider = candidate;
                }
                else
                {
                    // Retry after a previous attempt already created the row:
                    // sync any edited name/URL/type, then continue (keys/models).
                    provider.UpdateBasicInfo(name, url, type,
                        customAdapterConfigJson: provider.CustomAdapterConfigJson,
                        description: provider.Description,
                        defaultModelId: provider.DefaultModelId,
                        priority: provider.Priority,
                        isEnabled: provider.IsEnabled,
                        maxRequestsPerMinute: provider.MaxRequestsPerMinute);
                    provider.UpdateCatalogId(_selected?.Id ?? provider.CatalogId);
                    await db.Providers.UpdateAsync(provider).ConfigureAwait(true);
                }

                // Persist EVERY pasted key (incl. secure storage, otherwise the secret
                // only lives in memory and is lost on reload).
                if (hasKeys && parsedKeys != null)
                {
                    Core.Application.Abstractions.Security.IFingerprintService fingerprints =
                        App.Host.Services.GetRequiredService<Core.Application.Abstractions.Security.IFingerprintService>();
                    Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                        App.Host.Services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
                    AppSettings settings = await db.LoadOrCreateSettingsAsync().ConfigureAwait(true);
                    int autoIndex = 1;
                    foreach (Core.Application.Services.BulkKeyEntry entry in parsedKeys.Entries)
                    {
                        Fingerprint fp = fingerprints.ComputeApiKeyFingerprint(entry.ApiKey);
                        if (await db.ApiKeys.ExistsByFingerprintAsync(provider.Id, fp).ConfigureAwait(true))
                        {
                            skippedKeys++;
                            continue;
                        }
                        // Labels stay exactly as parsed ("Key 1", "Key 2", … or the
                        // user's own "label|key" label) — never prefixed with the
                        // provider name.
                        string label = entry.Label;
                        if (string.IsNullOrWhiteSpace(label)) label = $"Key {autoIndex}";
                        autoIndex++;
                        ApiKey key = ApiKey.Create(provider.Id, label, entry.ApiKey, fp);
                        await db.ApiKeys.AddAsync(key).ConfigureAwait(true);
                        try
                        {
                            using ProtectedString ps = ProtectedString.FromPlaintext(entry.ApiKey);
                            (string storageRef, SecureStorageBackend actualBackend) = await storage.StoreDefaultWithBackendAsync(
                                "ApiKey", key.Id, "secret", ps, settings.DefaultStorageBackend).ConfigureAwait(true);
                            key.AttachStorageReference(storageRef, actualBackend);
                            await db.ApiKeys.UpdateAsync(key).ConfigureAwait(true);
                        }
                        catch (Exception storeEx)
                        {
                            keyNotes.Add($"{label}: saved, but secret storage failed ({storeEx.Message})");
                        }
                        savedKeys++;
                    }
                    foreach (string w in parsedKeys.Warnings.Take(5))
                        keyNotes.Add(w);
                }

                // Manual models typed in the dialog (same kind the user adds on
                // the Keys & Models page): one id per line → CreateManual
                // (IsSynced=false), dedup by ModelId, skip blanks.
                int savedModels = 0, skippedModels = 0;
                List<string> modelIds = _modelBox.Text
                    .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(m => m.Trim())
                    .Where(m => m.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                foreach (string modelId in modelIds)
                {
                    try
                    {
                        if (await db.Models.ExistsAsync(provider.Id, modelId).ConfigureAwait(true))
                        {
                            skippedModels++;
                            continue;
                        }
                        ProviderModel model = ProviderModel.CreateManual(
                            provider.Id, modelId, null, "chat", false, false, null);
                        await db.Models.AddAsync(model).ConfigureAwait(true);
                        savedModels++;
                    }
                    catch (Exception modelEx)
                    {
                        keyNotes.Add($"Model '{modelId}' skipped ({modelEx.Message})");
                    }
                }

                // Import the models discovered by the probe — ONLY when the
                // auto-import switch is ON (OFF by default). Otherwise the user
                // imports manually later via "Import from Provider".
                if (_autoImportSwitch.IsOn)
                {
                    try
                    {
                        SetBusy(true, "Importing models…");
                        Core.Application.Abstractions.Providers.IModelSyncService sync =
                            App.Host.Services.GetRequiredService<Core.Application.Abstractions.Providers.IModelSyncService>();
                        Core.Application.Abstractions.Providers.ModelSyncResult syncResult =
                            await sync.SyncAsync(provider, removeStale: false).ConfigureAwait(true);
                        if (syncResult.Success)
                            syncedModels = syncResult.AddedCount + syncResult.UpdatedCount;
                        else if (!string.IsNullOrEmpty(syncResult.Error))
                            keyNotes.Add("Model import: " + syncResult.Error);
                    }
                    catch (Exception syncEx)
                    {
                        keyNotes.Add("Model import failed: " + syncEx.Message);
                    }
                }

                if (savedKeys > 0 || skippedKeys > 0 || savedModels > 0 || skippedModels > 0 || syncedModels > 0 || keyNotes.Count > 0)
                {
                    List<string> parts = new();
                    if (savedKeys > 0) parts.Add($"{savedKeys} key(s) saved");
                    if (skippedKeys > 0) parts.Add($"{skippedKeys} duplicate(s) skipped");
                    if (savedModels > 0) parts.Add($"{savedModels} manual model(s) saved");
                    if (skippedModels > 0) parts.Add($"{skippedModels} model(s) already existed");
                    if (syncedModels > 0) parts.Add($"{syncedModels} model(s) imported");
                    parts.AddRange(keyNotes);
                    result = result with { Valid = result.Valid, Warning = string.Join("\n", parts) };
                }

                CreatedProvider = provider;
                saved = true;
                // Portable snapshot (Disabled backend only — the store no-ops otherwise).
                try
                {
                    Core.Application.Abstractions.Security.IProviderTxtStore txt =
                        App.Host.Services.GetRequiredService<Core.Application.Abstractions.Security.IProviderTxtStore>();
                    await txt.WriteProviderFileAsync(provider.Id).ConfigureAwait(true);
                }
                catch (Exception txtEx)
                {
                    Serilog.Log.Warning(txtEx, "Provider txt snapshot failed for '{Name}'.", name);
                }
            }
            catch (Exception ex)
            {
                result = result with { Valid = false, Error = result.Valid ? ex.Message : (result.Error + "\n" + ex.Message) };
            }

            _lastValidation = result;
            BuildResultStep(result, name, saved);
        }
        catch (Exception ex)
        {
            BuildResultStep(new ProviderValidateResult { Valid = false, Error = ex.Message }, _nameBox.Text.Trim(), false);
        }
        finally
        {
            SetBusy(false);
            _validating = false;
        }
    }

    /// <summary>
    /// Shows/hides the centered loading state: animated ring + status line,
    /// centered in the dialog. The primary button stays disabled while busy
    /// (guarded by _validating + IsPrimaryButtonEnabled=false at call sites).
    /// </summary>
    private void SetBusy(bool busy, string? statusText = null)
    {
        _busyPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _busyRing.IsActive = busy;
        _busyRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _busyText.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy && !string.IsNullOrEmpty(statusText))
            _busyText.Text = statusText;
        UpdateRetryVisibility();
    }
}

/// <summary>
/// Edit-provider dialog: rename, change URL/type, toggle enabled, save.
/// Secret keys are managed on the detail page, not here.
/// </summary>
public sealed class EditProviderDialog : ContentDialog
{
    private readonly Provider _provider;
    private readonly TextBox _nameBox;
    private readonly TextBox _urlBox;
    private readonly ComboBox _typeBox;
    private readonly CheckBox _enabledBox;
    private readonly TextBlock _errorBlock;

    public bool WasSaved { get; private set; }

    public EditProviderDialog(Provider provider)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        Title = $"Edit — {provider.DisplayName}";
        PrimaryButtonText = "Save";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;

        _nameBox = new TextBox { Header = "Display name", Text = provider.DisplayName };
        _urlBox = new TextBox { Header = "Base URL", Text = provider.BaseUrl.OriginalValue };
        _typeBox = new ComboBox
        {
            Header = "API type",
            ItemsSource = new[] { "OpenAI Compatible", "Anthropic Compatible", "Custom REST" },
            SelectedIndex = (int)provider.AdapterType
        };
        _enabledBox = new CheckBox { Content = "Enabled", IsChecked = provider.IsEnabled };
        _errorBlock = new TextBlock { Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.DarkRed), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

        Content = new StackPanel
        {
            Spacing = 12,
            MinWidth = 420,
            Children = { ProvidersPage.WrapWithPasteButton(_nameBox), ProvidersPage.WrapWithPasteButton(_urlBox), _typeBox, _enabledBox, _errorBlock }
        };

        void Validate() => IsPrimaryButtonEnabled =
            !string.IsNullOrWhiteSpace(_nameBox.Text) && !string.IsNullOrWhiteSpace(_urlBox.Text);
        _nameBox.TextChanged += (_, _) => Validate();
        _urlBox.TextChanged += (_, _) => Validate();
        Validate();
        // Global click-outside-to-blur inside this dialog.
        Loaded += (_, _) => Services.FocusBlur.AttachDialog(this);

        PrimaryButtonClick += OnSave;
    }

    private async void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true; // keep open on validation failure
        _errorBlock.Visibility = Visibility.Collapsed;
        try
        {
            NormalizedUrl url = NormalizedUrl.Parse(_urlBox.Text.Trim());
            ProviderAdapterType type = _typeBox.SelectedIndex switch
            {
                1 => ProviderAdapterType.AnthropicCompatible,
                2 => ProviderAdapterType.CustomRest,
                _ => ProviderAdapterType.OpenAICompatible
            };
            _provider.UpdateBasicInfo(_nameBox.Text.Trim(), url, type,
                customAdapterConfigJson: _provider.CustomAdapterConfigJson,
                description: _provider.Description,
                defaultModelId: _provider.DefaultModelId,
                priority: _provider.Priority,
                isEnabled: _enabledBox.IsChecked == true,
                maxRequestsPerMinute: _provider.MaxRequestsPerMinute);
            // Keep the card icon in sync when the adapter type changes
            // (e.g. Custom OpenAI → Anthropic): custom presets follow the type,
            // brand presets keep their logo.
            string? catalogId = _provider.CatalogId;
            if (string.Equals(catalogId, "custom-openai", StringComparison.OrdinalIgnoreCase)
                || string.Equals(catalogId, "custom-anthropic", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(catalogId))
            {
                catalogId = type == ProviderAdapterType.AnthropicCompatible ? "custom-anthropic" : "custom-openai";
            }
            _provider.UpdateCatalogId(catalogId);
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            await db.Providers.UpdateAsync(_provider).ConfigureAwait(true);
            // Portable snapshot (rename-aware; Disabled backend only).
            try
            {
                Core.Application.Abstractions.Security.IProviderTxtStore txt =
                    App.Host.Services.GetRequiredService<Core.Application.Abstractions.Security.IProviderTxtStore>();
                await txt.WriteProviderFileAsync(_provider.Id).ConfigureAwait(true);
            }
            catch (Exception txtEx)
            {
                Serilog.Log.Warning(txtEx, "Provider txt snapshot failed for '{Name}'.", _provider.DisplayName);
            }
            WasSaved = true;
            Hide();
        }
        catch (Exception ex)
        {
            // NOTE: never ShowAsync() another dialog from inside this dialog —
            // WinUI allows only one open ContentDialog and crashes otherwise.
            _errorBlock.Text = ex.Message;
            _errorBlock.Visibility = Visibility.Visible;
        }
    }
}
