using System.Text;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Storage.Streams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProviderHub.App.ViewModels;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.App.Views;

/// <summary>Option shown in the per-provider proxy picker (public so XAML binding can read Label).</summary>
public sealed record ProxyOption(string Label, Guid? ProxyId, bool IsDirect);

public sealed partial class ProviderDetailPage : Page
{
    private readonly ProviderDetailViewModel _vm;
    private Provider? _provider;

    public ProviderDetailViewModel Vm => _vm;

    public ProviderDetailPage()
    {
        InitializeComponent();
        _vm = App.Host.Services.GetRequiredService<ProviderDetailViewModel>();
        DataContext = _vm;
        // NOTE: StatusMessage is raised on background threads — marshal UI access.
        // NOTE 2: the VM is a singleton but pages are recreated per navigation, so
        // hook once and unhook on unload — otherwise handlers pile up (leak + N× InfoBar writes).
        Loaded += (_, _) => _vm.PropertyChanged += OnVmPropertyChanged;
        Unloaded += (_, _) =>
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            // The grabber + note autosave must never leak across providers/pages.
            try { SetGrabber(false); } catch { }
            try { StopNoteAutosave(); } catch { }
            try { FlushNoteSave(); } catch { }
        };
    }

    private async void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProviderDetailViewModel.StatusMessage) && _vm.StatusMessage.Length > 0)
        {
            string message = _vm.StatusMessage;
            await App.RunOnUIThreadAsync(() =>
            {
                DetailBar.Message = message;
                DetailBar.Severity = InfoBarSeverity.Informational;
                DetailBar.IsOpen = true;
            }).AsTask().ConfigureAwait(false);
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        // Leaving rules: the grabber + note saver must never leak across providers.
        try { SetGrabber(false); } catch { }
        StopNoteAutosave();
        base.OnNavigatedTo(e);
        Serilog.Log.Information("ProviderDetail OnNavigatedTo: parameter type = {Type}.",
            e.Parameter?.GetType().Name ?? "(null)");
        if (e.Parameter is Guid providerId)
        {
            try
            {
                _vm.ProviderId = providerId;
                IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
                _provider = await db.Providers.GetByIdAsync(providerId);
                Serilog.Log.Information("ProviderDetail loading: id={Id}, found={Found}, name={Name}.",
                    providerId, _provider != null, _provider?.DisplayName ?? "(missing)");
                if (_provider == null)
                {
                    ShowBar("This provider no longer exists — it may have been deleted.", InfoBarSeverity.Warning);
                    _vm.ProviderTitle = "Provider not found";
                    ProviderTitle.Text = _vm.ProviderTitle;
                    ProviderUrl.Text = string.Empty;
                    return;
                }
                _vm.ProviderTitle = _provider?.DisplayName ?? "Provider";
                _vm.ProviderUrl = _provider?.BaseUrl.OriginalValue ?? string.Empty;
                _vm.PrimaryTag = _provider?.PrimaryBaseUrlTag ?? string.Empty;
                ProviderTitle.Text = _vm.ProviderTitle;
                ProviderUrl.Text = _vm.ProviderUrl;
                try { PrimaryBaseUrlText.Text = _vm.ProviderUrl; } catch { }
                await LoadProxyPickerAsync();
                await _vm.LoadKeysAsync(CancellationToken.None);
                await _vm.LoadModelsAsync(CancellationToken.None);
                await _vm.LoadBaseUrlsAsync(CancellationToken.None);
                await _vm.LoadNoteAsync(CancellationToken.None);
                LoadNoteIntoEditor();
                Serilog.Log.Information("ProviderDetail loaded: {Keys} keys, {Models} models for '{Name}'.",
                    _vm.Keys.Count, _vm.Models.Count, _vm.ProviderTitle);
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Provider detail load failed.");
                ShowBar(ex.Message, InfoBarSeverity.Error);
            }
        }
        else
        {
            Serilog.Log.Warning("ProviderDetail OnNavigatedTo: unexpected parameter — expected a provider Guid.");
            ShowBar("Could not open this provider — invalid navigation parameter.", InfoBarSeverity.Error);
        }
    }

    /// <summary>Fills the per-provider proxy picker: Global chain / specific proxies / Direct.</summary>
    private async Task LoadProxyPickerAsync()
    {
        if (_provider == null) return;
        IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
        PagedResult<Proxy> proxies = await db.Proxies.GetPagedAsync(1, 500);

        List<ProxyOption> options = new()
        {
            new ProxyOption("Follow global setting", null, false)
        };
        foreach (Proxy proxy in proxies.Items)
        {
            string label = proxy.Type == ProxyType.Cloudflare
                ? $"{proxy.Name} (☁ Cloudflare relay)"
                : $"{proxy.Name} ({proxy.Type} {proxy.Host}:{proxy.Port})";
            options.Add(new ProxyOption(label, proxy.Id, false));
        }
        options.Add(new ProxyOption("Direct connection (no proxy)", null, true));

        _suppressProxyPick = true;
        ProxyPicker.ItemsSource = options;

        ProxyOption? current = options.FirstOrDefault(o => o.ProxyId != null && o.ProxyId == _provider.PreferredProxyId)
            ?? options.First(o => o.IsDirect == _provider.PreferDirect);
        ProxyPicker.SelectedItem = current;
        _suppressProxyPick = false;
    }

    private async void OnProxyPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_provider == null || _suppressProxyPick || ProxyPicker.SelectedItem is not ProxyOption option) return;
        try
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            if (option.IsDirect)
                _provider.SetPreferDirect(true);
            else
                _provider.SetPreferredProxy(option.ProxyId);
            await db.Providers.UpdateAsync(_provider);
        }
        catch (Exception ex)
        {
            ShowBar(ex.Message, InfoBarSeverity.Error);
            Serilog.Log.Warning(ex, "Saving provider proxy preference failed.");
        }
    }

    private bool _suppressProxyPick;

    /// <summary>Guards detail actions (test/sync) so failures surface as an InfoBar message instead of crashing the app.</summary>
    private async Task RunDetailActionAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowBar(ex.Message, InfoBarSeverity.Error);
            Serilog.Log.Warning(ex, "Provider detail action failed.");
        }
    }

    private void ShowBar(string message, InfoBarSeverity severity)
    {
        DetailBar.Message = message;
        DetailBar.Severity = severity;
        DetailBar.IsOpen = true;
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        // Stop the grabber + flush the note before leaving to the providers list.
        try { SetGrabber(false); } catch { }
        try { FlushNoteSave(); } catch { }
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private async void OnCopyUrl(object sender, RoutedEventArgs e)
    {
        if (_provider == null) return;
        // When extra Base URLs exist, let the user pick which one to copy.
        try
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            IReadOnlyList<ProviderBaseUrl> extras = await db.BaseUrls.GetAllByProviderAsync(_provider.Id);
            if (extras.Count > 0)
            {
                await ShowBaseUrlPickerAsync(_provider.DisplayName, _provider.BaseUrl.OriginalValue, extras, XamlRoot);
                return;
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Base URL picker failed — copying primary."); }
        IClipboardFormatter formatter = App.Host.Services.GetRequiredService<IClipboardFormatter>();
        await ProvidersViewModel.CopyToClipboardAsync(formatter.FormatBaseUrl(_provider));
        await App.RunOnUIThreadAsync(() =>
        {
            DetailBar.Message = "Base URL copied to clipboard.";
            DetailBar.Severity = InfoBarSeverity.Informational;
            DetailBar.IsOpen = true;
        }).AsTask().ConfigureAwait(false);
    }

    /// <summary>Shows every URL (primary + extras with tags) with a one-tap Copy button each.</summary>
    internal static async Task ShowBaseUrlPickerAsync(string providerName, string primaryUrl, IReadOnlyList<ProviderBaseUrl> extras, Microsoft.UI.Xaml.XamlRoot? root = null)
    {
        StackPanel list = new() { Spacing = 8, MinWidth = 420 };
        list.Children.Add(MakeUrlCopyRow("primary", primaryUrl));
        foreach (ProviderBaseUrl extra in extras)
            list.Children.Add(MakeUrlCopyRow(
                string.IsNullOrWhiteSpace(extra.Tag) ? extra.DisplayLabel : extra.Tag!,
                extra.Url.OriginalValue));
        ContentDialog pickDialog = new()
        {
            Title = $"Copy Base URL — {providerName}",
            Content = new ScrollViewer { Content = list, MaxHeight = 360 },
            CloseButtonText = "Close",
            XamlRoot = root ?? App.MainWindow?.Content?.XamlRoot
        };
        try { Services.FocusBlur.AttachDialog(pickDialog); } catch { }
        await pickDialog.ShowAsync();
    }

    private static Grid MakeUrlCopyRow(string label, string url)
    {
        Grid row = new() { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel text = new() { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 13 });
        text.Children.Add(new TextBlock { Text = url, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"), FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        Grid.SetColumn(text, 0);
        row.Children.Add(text);
        Button copy = new() { Content = "Copy", MinWidth = 80, VerticalAlignment = VerticalAlignment.Center };
        copy.Click += async (_, _) => await ProvidersViewModel.CopyToClipboardAsync(url);
        ToolTipService.SetToolTip(copy, $"Copy {url}");
        Grid.SetColumn(copy, 1);
        row.Children.Add(copy);
        return row;
    }

    // ---------- Base URLs tab ----------

    private async void OnCopyPrimaryBaseUrl(object sender, RoutedEventArgs e)
    {
        string url = PrimaryBaseUrlText.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(url)) return;
        await ProvidersViewModel.CopyToClipboardAsync(url);
        ShowBar("Primary Base URL copied to clipboard.", InfoBarSeverity.Informational);
    }

    private async void OnEditPrimaryBaseUrl(object sender, RoutedEventArgs e)
    {
        if (_provider == null) return;
        TextBox urlBox = new() { Header = "Primary Base URL", Text = _provider.BaseUrl.OriginalValue, MinWidth = 380 };
        TextBox tagBox = new() { Header = "Tag", Text = _provider.PrimaryBaseUrlTag ?? string.Empty, PlaceholderText = "openai, anthropic…", MinWidth = 380 };
        ContentDialog dialog = new()
        {
            Title = "Edit primary Base URL",
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel { Spacing = 10, Children = { urlBox, tagBox } },
            XamlRoot = XamlRoot
        };
        Services.FocusBlur.AttachDialog(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunDetailActionAsync(async () =>
        {
            string raw = urlBox.Text?.Trim() ?? string.Empty;
            if (!NormalizedUrl.TryParse(raw, out NormalizedUrl nu))
            {
                ShowBar("Invalid URL — must start with http:// or https://", InfoBarSeverity.Warning);
                return;
            }
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            _provider.UpdateBasicInfo(_provider.DisplayName, nu, _provider.AdapterType,
                _provider.CustomAdapterConfigJson, _provider.Description, _provider.DefaultModelId,
                _provider.Priority, _provider.IsEnabled, _provider.MaxRequestsPerMinute);
            _provider.SetPrimaryBaseUrlTag(tagBox.Text?.Trim());
            await db.Providers.UpdateAsync(_provider);
            _vm.ProviderUrl = _provider.BaseUrl.OriginalValue;
            _vm.PrimaryTag = _provider.PrimaryBaseUrlTag ?? string.Empty;
            ProviderUrl.Text = _vm.ProviderUrl;
            PrimaryBaseUrlText.Text = _vm.ProviderUrl;
            ShowBar("Primary Base URL updated.", InfoBarSeverity.Informational);
        });
    }

    private async void OnDeletePrimaryBaseUrl(object sender, RoutedEventArgs e)
    {
        if (_provider == null) return;
        await RunDetailActionAsync(async () =>
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            IReadOnlyList<ProviderBaseUrl> extras = await db.BaseUrls.GetAllByProviderAsync(_provider.Id);
            if (extras.Count == 0)
            {
                ShowBar("This is the only URL — a provider must keep at least one. Edit it instead, or delete the provider from the Providers list.", InfoBarSeverity.Warning);
                return;
            }
            ProviderBaseUrl oldest = extras[0];
            ContentDialog dialog = new()
            {
                Title = "Delete primary Base URL?",
                Content = $"'{oldest.DisplayLabel}' ({oldest.Url.OriginalValue}) will become the new primary URL.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            _provider.UpdateBasicInfo(_provider.DisplayName, oldest.Url, _provider.AdapterType,
                _provider.CustomAdapterConfigJson, _provider.Description, _provider.DefaultModelId,
                _provider.Priority, _provider.IsEnabled, _provider.MaxRequestsPerMinute);
            _provider.SetPrimaryBaseUrlTag(oldest.Tag);
            await db.Providers.UpdateAsync(_provider);
            await db.BaseUrls.DeleteAsync(oldest.Id);
            _vm.ProviderUrl = _provider.BaseUrl.OriginalValue;
            _vm.PrimaryTag = _provider.PrimaryBaseUrlTag ?? string.Empty;
            ProviderUrl.Text = _vm.ProviderUrl;
            PrimaryBaseUrlText.Text = _vm.ProviderUrl;
            await _vm.LoadBaseUrlsAsync(CancellationToken.None);
            ShowBar("Primary deleted — oldest extra promoted to primary.", InfoBarSeverity.Informational);
        });
    }

    private async void OnAddBaseUrl(object sender, RoutedEventArgs e) =>
        await RunDetailActionAsync(async () =>
        {
            string? error = await _vm.AddBaseUrlAsync(BaseUrlInput.Text?.Trim() ?? string.Empty, BaseUrlTagInput.Text?.Trim());
            if (error != null)
            {
                ShowBar(error, InfoBarSeverity.Warning);
                return;
            }
            BaseUrlInput.Text = string.Empty;
            BaseUrlTagInput.Text = string.Empty;
            ShowBar("Base URL added.", InfoBarSeverity.Informational);
        });

    private async void OnCopyBaseUrlRow(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProviderBaseUrlRowViewModel row) return;
        await ProvidersViewModel.CopyToClipboardAsync(row.Url);
        ShowBar($"Copied '{row.DisplayLabel}'.", InfoBarSeverity.Informational);
    }

    private async void OnEditBaseUrl(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProviderBaseUrlRowViewModel row) return;
        TextBox urlBox = new() { Header = "URL", Text = row.Url, MinWidth = 380 };
        TextBox tagBox = new() { Header = "Tag", Text = row.Tag ?? string.Empty, PlaceholderText = "openai, anthropic…", MinWidth = 380 };
        ContentDialog dialog = new()
        {
            Title = "Edit Base URL",
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel { Spacing = 10, Children = { urlBox, tagBox } },
            XamlRoot = XamlRoot
        };
        Services.FocusBlur.AttachDialog(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunDetailActionAsync(async () =>
        {
            string? error = await _vm.UpdateBaseUrlAsync(row, urlBox.Text?.Trim() ?? string.Empty, tagBox.Text?.Trim());
            ShowBar(error ?? "Base URL updated.", error == null ? InfoBarSeverity.Informational : InfoBarSeverity.Warning);
        });
    }

    private async void OnDeleteBaseUrl(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProviderBaseUrlRowViewModel row) return;
        ContentDialog dialog = new()
        {
            Title = "Delete Base URL?",
            Content = $"'{row.DisplayLabel}' will be removed.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunDetailActionAsync(async () =>
        {
            await _vm.DeleteBaseUrlAsync(row);
            ShowBar("Base URL deleted.", InfoBarSeverity.Informational);
        });
    }

    // ---------- Notes tab ----------

    private bool _noteLoading;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _noteSaveTimer;
    private bool _noteDirty;
    /// <summary>
    /// Generation counter: every Clear bumps it; any in-flight autosave from
    /// an older generation is dropped instead of resurrecting the note.
    /// </summary>
    private long _noteGeneration;

    private void LoadNoteIntoEditor()
    {
        try
        {
            _noteLoading = true;
            NoteFontSizeBox.SelectedIndex = 1;
            string savedRtf = _vm.NoteRtf ?? string.Empty;
            if (string.IsNullOrEmpty(savedRtf))
                NoteEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, string.Empty);
            else
            {
                try { NoteEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.FormatRtf, savedRtf); }
                catch
                {
                    // Corrupt RTF in DB — fall back to plain text so the note is never lost visually.
                    NoteEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, savedRtf);
                }
            }
            try
            {
                NoteEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out string plain);
                _vm.RefreshDetectedLinks(plain);
                ApplyLinkHighlighting();
            }
            catch { }
            NoteSaveState.Text = string.IsNullOrEmpty(_vm.NoteRtf) ? "No note yet — autosaves as you type" : "Note loaded";
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Loading note into editor failed."); }
        finally { _noteLoading = false; }
    }

    private void OnNoteTextChanged(object sender, RoutedEventArgs e)
    {
        if (_noteLoading) return;
        _noteDirty = true;
        NoteSaveState.Text = "Editing…";
        StartNoteAutosave();
        try
        {
            NoteEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out string plain);
            _vm.RefreshDetectedLinks(plain);
        }
        catch { }
    }

    private void OnNoteEditorGotFocus(object sender, RoutedEventArgs e)
    {
    }

    private void OnNoteEditorLostFocus(object sender, RoutedEventArgs e)
    {
        FlushNoteSave();
    }

    private void StartNoteAutosave()
    {
        StopNoteAutosave();
        try
        {
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            _noteSaveTimer = queue.CreateTimer();
            _noteSaveTimer.Interval = TimeSpan.FromSeconds(1.2);
            _noteSaveTimer.IsRepeating = false;
            _noteSaveTimer.Tick += (_, _) => FlushNoteSave();
            _noteSaveTimer.Start();
        }
        catch { FlushNoteSave(); }
    }

    private void StopNoteAutosave()
    {
        try { _noteSaveTimer?.Stop(); } catch { }
        _noteSaveTimer = null;
    }

    private void FlushNoteSave()
    {
        StopNoteAutosave();
        if (!_noteDirty) return;
        _noteDirty = false;
        long gen = _noteGeneration;
        try
        {
            NoteEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out string rtf);
            NoteEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out string plain);
            bool isEmpty = string.IsNullOrWhiteSpace(plain)
                && !rtf.Contains(@"\pict", StringComparison.OrdinalIgnoreCase);
            NoteSaveState.Text = "Saving…";
            _ = Task.Run(async () =>
            {
                // A Clear happened while this save was in flight → drop it.
                if (gen != _noteGeneration) return;
                if (isEmpty)
                    await _vm.ClearNoteSilentAsync().ConfigureAwait(false);
                else
                    await _vm.SaveNoteAsync(rtf ?? string.Empty).ConfigureAwait(false);
                if (gen != _noteGeneration) return;
                await App.RunOnUIThreadAsync(() =>
                {
                    NoteSaveState.Text = "Saved " + DateTime.Now.ToString("HH:mm:ss");
                    ApplyLinkHighlighting();
                }).AsTask().ConfigureAwait(false);
            });
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Note autosave failed.");
            _noteDirty = true;
        }
    }

    /// <summary>Paints detected links blue + underlined inside the editor (cut/copy/paste/undo untouched).</summary>
    private void ApplyLinkHighlighting()
    {
        try
        {
            NoteEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out string plain);
            List<(int Start, int Length)> hits = new();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                plain, @"https?://[^\s<>\]\)}""]+",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                string url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'');
                if (url.Length > 8) hits.Add((m.Index, url.Length));
            }
            if (hits.Count == 0) return;
            var doc = NoteEditor.Document;
            foreach ((int start, int len) in hits)
            {
                try
                {
                    var range = doc.GetRange(start, start + len);
                    range.CharacterFormat.ForegroundColor = Microsoft.UI.Colors.DodgerBlue;
                    range.CharacterFormat.Underline = Microsoft.UI.Text.UnderlineType.Single;
                    range.Link = plain.Substring(start, len);
                }
                catch { }
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Link highlighting failed."); }
    }

    private void OnNoteBold(object sender, RoutedEventArgs e)
    {
        try
        {
            var sel = NoteEditor.Document.Selection;
            sel.CharacterFormat.Bold = sel.CharacterFormat.Bold == Microsoft.UI.Text.FormatEffect.On
                ? Microsoft.UI.Text.FormatEffect.Off : Microsoft.UI.Text.FormatEffect.On;
            NoteEditor.Focus(FocusState.Programmatic);
        }
        catch { }
    }

    private void OnNoteItalic(object sender, RoutedEventArgs e)
    {
        try
        {
            var sel = NoteEditor.Document.Selection;
            sel.CharacterFormat.Italic = sel.CharacterFormat.Italic == Microsoft.UI.Text.FormatEffect.On
                ? Microsoft.UI.Text.FormatEffect.Off : Microsoft.UI.Text.FormatEffect.On;
            NoteEditor.Focus(FocusState.Programmatic);
        }
        catch { }
    }

    private void OnNoteUnderline(object sender, RoutedEventArgs e)
    {
        try
        {
            var sel = NoteEditor.Document.Selection;
            sel.CharacterFormat.Underline = sel.CharacterFormat.Underline == Microsoft.UI.Text.UnderlineType.None
                ? Microsoft.UI.Text.UnderlineType.Single : Microsoft.UI.Text.UnderlineType.None;
            NoteEditor.Focus(FocusState.Programmatic);
        }
        catch { }
    }

    private void OnNoteFontSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (NoteFontSizeBox.SelectedItem is ComboBoxItem item
                && float.TryParse(item.Content?.ToString(), out float size))
            {
                var sel = NoteEditor.Document.Selection;
                sel.CharacterFormat.Size = size;
            }
        }
        catch { }
    }

    private async void OnNoteClear(object sender, RoutedEventArgs e)
    {
        ContentDialog dialog = new()
        {
            Title = "Clear note?",
            Content = "The saved note for this provider will be deleted.",
            PrimaryButtonText = "Clear",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        // Stop any pending autosave FIRST and bump the generation: otherwise
        // an old 1.2s timer (or an already-running save Task) fires mid-clear
        // and re-saves the pre-clear RTF back into the DB.
        StopNoteAutosave();
        _noteDirty = false;
        _noteGeneration++;
        await RunDetailActionAsync(async () =>
        {
            _noteLoading = true;
            try
            {
                await _vm.ClearNoteAsync();
                NoteEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, string.Empty);
                NoteSaveState.Text = "Note cleared";
            }
            finally { _noteLoading = false; }
        });
        _noteDirty = false;
    }

    private async void OnNoteLinkClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as FrameworkElement)?.Tag is string url
                && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
                await Windows.System.Launcher.LaunchUriAsync(uri);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Opening note link failed."); }
    }

    // ---------- Notes context menu (cut/copy/paste + image actions) ----------

    private void ShowNoteBar(string message, InfoBarSeverity severity)
    {
        try
        {
            NoteBar.Message = message;
            NoteBar.Severity = severity;
            NoteBar.IsOpen = true;
        }
        catch { ShowBar(message, severity); }
    }

    // NOTE: the stale resize-cursor-under-open-menu bug is fixed GLOBALLY by
    // Services.PopupCursorFix (started in MainWindow) — no per-page code here.

    private void OnNoteCtxCut(object sender, RoutedEventArgs e)
    {
        try { NoteEditor.Document.Selection.Cut(); NoteEditor.Focus(FocusState.Programmatic); } catch { }
    }

    private void OnNoteCtxCopy(object sender, RoutedEventArgs e)
    {
        try { NoteEditor.Document.Selection.Copy(); NoteEditor.Focus(FocusState.Programmatic); } catch { }
    }

    private void OnNoteCtxPaste(object sender, RoutedEventArgs e)
    {
        try { NoteEditor.Document.Selection.Paste(0); NoteEditor.Focus(FocusState.Programmatic); } catch { }
    }

    private void OnNoteCtxSelectAll(object sender, RoutedEventArgs e)
    {
        try
        {
            var doc = NoteEditor.Document;
            doc.Selection.SetRange(0, int.MaxValue);
            NoteEditor.Focus(FocusState.Programmatic);
        }
        catch { }
    }

    private void OnNoteAlign(object sender, RoutedEventArgs e)
    {
        try
        {
            string mode = (sender as FrameworkElement)?.Tag as string ?? "Left";
            var para = NoteEditor.Document.Selection.ParagraphFormat;
            para.Alignment = mode switch
            {
                "Center" => Microsoft.UI.Text.ParagraphAlignment.Center,
                "Right" => Microsoft.UI.Text.ParagraphAlignment.Right,
                _ => Microsoft.UI.Text.ParagraphAlignment.Left
            };
            NoteEditor.Focus(FocusState.Programmatic);
            _noteDirty = true;
            NoteSaveState.Text = "Editing…";
            StartNoteAutosave();
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Paragraph alignment failed."); }
    }

    // In-note image display size = the RTF \picwgoal/\pichgoal values; the
    // handlers below rewrite them and reload the note to repaint in place.

    /// <summary>
    /// Finds the embedded image to act on. Strategy: (1) object char (U+FFFC)
    /// at/near the caret, (2) current selection holds one, (3) single image in
    /// the note = take it via full scan (no caret dependence — right-clicking
    /// an image doesn't move the caret, so caret-only lookup dead-ends), (4)
    /// several images and no caret hit = thumbnail picker dialog.
    /// Returns the run range + full RTF + content hash. Never throws.
    /// </summary>
    private sealed record NoteImageHit(Microsoft.UI.Text.ITextRange Range, string FullRtf, string Hash);

    private NoteImageHit? FindImageHit()
    {
        try
        {
            var doc = NoteEditor.Document;
            doc.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out string fullRtf);
            if (string.IsNullOrEmpty(fullRtf)) return null;
            List<string> picts = ExtractPictBlocks(fullRtf);
            if (picts.Count == 0) return null;
            int caret = doc.Selection.StartPosition;
            Microsoft.UI.Text.ITextRange? hit = ScanFffcNear(NoteEditor, caret);
            if (hit == null)
            {
                doc.Selection.GetText(Microsoft.UI.Text.TextGetOptions.None, out string sel);
                if (!string.IsNullOrEmpty(sel) && sel.Contains('\uFFFC'))
                    hit = doc.Selection;
            }
            if (hit == null)
            {
                // Caret-independent: locate EVERY FFFC run; single image = take
                // it, several = let the user pick via thumbnails.
                List<int> runs = FindAllFffcRuns(NoteEditor);
                if (runs.Count == 1)
                {
                    hit = NoteEditor.Document.GetRange(runs[0], runs[0] + 1);
                }
                else if (runs.Count > 1)
                {
                    int picked = PickImageRun(runs, picts);
                    if (picked < 0) return null; // user cancelled the picker
                    hit = NoteEditor.Document.GetRange(runs[picked], runs[picked] + 1);
                }
            }
            if (hit == null) return null;
            int runIndex = CountFffcBefore(NoteEditor, hit.StartPosition);
            string? pict = NthPictBlock(fullRtf, runIndex);
            if (pict == null) return null;
            return new NoteImageHit(hit, fullRtf, HashPict(pict));
        }
        catch { }
        return null;
    }

    /// <summary>Extracts raw {\pict …} blocks with a real brace counter (nested groups allowed).</summary>
    private static List<string> ExtractPictBlocks(string rtf)
    {
        List<string> blocks = new();
        try
        {
            int i = 0;
            while (true)
            {
                int start = rtf.IndexOf(@"\pict", i, StringComparison.Ordinal);
                if (start < 0) break;
                // Block starts at the '{' opening the pict group.
                int open = rtf.LastIndexOf('{', start);
                if (open < 0) { i = start + 5; continue; }
                int depth = 0;
                int j = open;
                for (; j < rtf.Length; j++)
                {
                    char c = rtf[j];
                    if (c == '{') depth++;
                    else if (c == '}')
                    {
                        depth--;
                        if (depth == 0) break;
                    }
                }
                if (depth != 0) break; // unbalanced — stop, keep what we have
                blocks.Add(rtf.Substring(open, j - open + 1));
                i = j + 1;
            }
        }
        catch { }
        return blocks;
    }

    /// <summary>Character offsets of every U+FFFC run in the document.</summary>
    private static List<int> FindAllFffcRuns(Microsoft.UI.Xaml.Controls.RichEditBox editor)
    {
        List<int> runs = new();
        try
        {
            editor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out string all);
            for (int s = 0; s < all.Length; s++)
            {
                if (all[s] != '\uFFFC') continue;
                try
                {
                    var one = editor.Document.GetRange(s, s + 1);
                    one.GetText(Microsoft.UI.Text.TextGetOptions.None, out string c);
                    if (c.Length > 0 && c[0] == '\uFFFC') runs.Add(s);
                }
                catch { }
            }
        }
        catch { }
        return runs;
    }

    /// <summary>
    /// Synchronous thumbnail picker: one button per image (decoded live).
    /// Returns the run index, or -1 on cancel.
    /// </summary>
    private int PickImageRun(List<int> runs, List<string> picts)
    {
        try
        {
            StackPanel list = new() { Spacing = 8, MinWidth = 320 };
            int picked = -1;
            ContentDialog dialog = new()
            {
                Title = "Which image?",
                Content = new ScrollViewer { Content = list, MaxHeight = 420 },
                CloseButtonText = "Cancel",
                XamlRoot = XamlRoot
            };
            for (int k = 0; k < runs.Count; k++)
            {
                int idx = k;
                string? pict = NthPictBlock(string.Join("\n", picts), k) ?? (k < picts.Count ? picts[k] : null);
                byte[]? bytes = pict != null ? DecodePictBytes(pict) : null;
                Button btn = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8) };
                if (bytes != null && bytes.Length > 0)
                {
                    try
                    {
                        var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                        using var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                        ms.WriteAsync(bytes.AsBuffer()).AsTask().GetAwaiter().GetResult();
                        ms.Seek(0);
                        bmp.SetSourceAsync(ms).AsTask().GetAwaiter().GetResult();
                        btn.Content = new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 10,
                            Children =
                            {
                                new Image { Source = bmp, Width = 96, Height = 96, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform },
                                new TextBlock { Text = $"Image {idx + 1} ({bmp.PixelWidth}×{bmp.PixelHeight})", VerticalAlignment = VerticalAlignment.Center }
                            }
                        };
                    }
                    catch { btn.Content = $"Image {idx + 1}"; }
                }
                else
                {
                    btn.Content = $"Image {idx + 1}";
                }
                btn.Click += (_, _) => { picked = idx; try { dialog.Hide(); } catch { } };
                list.Children.Add(btn);
            }
            dialog.ShowAsync().AsTask().GetAwaiter().GetResult();
            return picked;
        }
        catch { return -1; }
    }

    private static Microsoft.UI.Text.ITextRange? ScanFffcNear(
        Microsoft.UI.Xaml.Controls.RichEditBox editor, int caret, bool wholeDoc = false)
    {
        try
        {
            var doc = editor.Document;
            int from, to;
            if (wholeDoc)
            {
                from = 0;
                doc.GetText(Microsoft.UI.Text.TextGetOptions.None, out string all);
                to = all.Length;
            }
            else
            {
                from = Math.Max(0, caret - 2);
                to = from + 6;
            }
            // Probe shrinking windows first (exact), then scan char by char.
            for (int len = Math.Min(6, Math.Max(1, to - from)); len >= 1; len--)
            {
                try
                {
                    var probe = doc.GetRange(from, Math.Max(from + 1, from + len));
                    probe.GetText(Microsoft.UI.Text.TextGetOptions.None, out string t);
                    if (!string.IsNullOrEmpty(t) && t.Contains('\uFFFC'))
                    {
                        for (int s = from; s < from + len; s++)
                        {
                            var one = doc.GetRange(s, s + 1);
                            one.GetText(Microsoft.UI.Text.TextGetOptions.None, out string c);
                            if (c.Length > 0 && c[0] == '\uFFFC') return one;
                        }
                        return probe;
                    }
                }
                catch { }
            }
            if (wholeDoc)
            {
                // Full linear scan (notes are small — safe).
                doc.GetText(Microsoft.UI.Text.TextGetOptions.None, out string all);
                for (int s = 0; s < all.Length; s++)
                {
                    if (all[s] != '\uFFFC') continue;
                    try
                    {
                        var one = doc.GetRange(s, s + 1);
                        one.GetText(Microsoft.UI.Text.TextGetOptions.None, out string c);
                        if (c.Length > 0 && c[0] == '\uFFFC') return one;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return null;
    }

    private static int CountFffcBefore(Microsoft.UI.Xaml.Controls.RichEditBox editor, int pos)
    {
        try
        {
            var head = editor.Document.GetRange(0, Math.Max(0, pos));
            head.GetText(Microsoft.UI.Text.TextGetOptions.None, out string t);
            int n = 0;
            foreach (char c in t) if (c == '\uFFFC') n++;
            return n;
        }
        catch { return 0; }
    }

    private static string? NthPictBlock(string rtf, int index)
    {
        try
        {
            List<string> ms = ExtractPictBlocks(rtf);
            if (ms.Count == 0) return null;
            return ms[Math.Clamp(index, 0, ms.Count - 1)];
        }
        catch { return null; }
    }

    private static string HashPict(string pict)
    {
        try
        {
            using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
            byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(pict));
            return Convert.ToHexString(h)[..16];
        }
        catch { return pict.Length.ToString(); }
    }

    private static readonly Regex PictBlobKindRegex = new(
        @"\\(pngblip|jpegblip|dibblip|dibitmap\d*|wmetafile\d*|emfblip|wbitmap\d*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Decodes the bitmap bytes out of one raw \pict block
    /// (pngblip/jpegblip/dibblip/dibitmap/wmetafile).
    /// Forward header parsing: after the format keyword come size words like
    /// \picw123 \pichgoal1500 whose TRAILING DIGITS are hex characters too —
    /// the old backward grab prefixed e.g. "1500" onto the PNG bytes, hence
    /// Photos' "improper image header". Control words, numeric params,
    /// delimiter spaces and nested {...} groups are skipped first; only the
    /// hex run that follows is the blob. \binN raw-binary blobs supported.
    /// </summary>
    private static byte[]? DecodePictBytes(string pict)
    {
        try
        {
            Match m = PictBlobKindRegex.Match(pict);
            if (!m.Success) return null;
            string kind = m.Groups[1].Value.ToLowerInvariant();
            int end = pict.LastIndexOf('}');
            if (end <= 0) return null;
            int p = m.Index + m.Length;
            while (p < end)
            {
                char c = pict[p];
                if (char.IsWhiteSpace(c)) { p++; continue; }
                if (c == '\\')
                {
                    int q = p + 1;
                    if (q < end && pict[q] == '\'')
                    {
                        p = Math.Min(end, q + 3);
                        continue;
                    }
                    int r = q;
                    while (r < end && IsRtfLetter(pict[r])) r++;
                    string word = pict.Substring(q, Math.Max(0, r - q)).ToLowerInvariant();
                    int s = r;
                    if (s < end && pict[s] == '-') s++;
                    int d0 = s;
                    while (s < end && pict[s] >= '0' && pict[s] <= '9') s++;
                    if (word == "bin" && int.TryParse(pict.Substring(d0, s - d0), out int n) && n > 0)
                    {
                        // \binN: N raw bytes (not hex) follow; delimiter space is not data.
                        int dataStart = s;
                        if (dataStart < end && pict[dataStart] == ' ') dataStart++;
                        if (dataStart + n > end) return null;
                        byte[] bin = new byte[n];
                        for (int bi = 0; bi < n; bi++) bin[bi] = (byte)pict[dataStart + bi];
                        return FinishPictBytes(kind, bin);
                    }
                    p = s;
                    if (p < end && pict[p] == ' ') p++; // control-word delimiter
                    continue;
                }
                if (c == '{')
                {
                    int depth = 0;
                    int j = p;
                    for (; j < end; j++)
                    {
                        if (pict[j] == '{') depth++;
                        else if (pict[j] == '}')
                        {
                            depth--;
                            if (depth == 0) break;
                        }
                    }
                    p = (j < end) ? j + 1 : end;
                    continue;
                }
                if (Uri.IsHexDigit(c)) break; // blob starts here
                break; // unexpected char — stop, take nothing
            }
            StringBuilder hex = new();
            for (int k = p; k < end; k++)
            {
                char c = pict[k];
                if (Uri.IsHexDigit(c)) hex.Append(c);
                else if (char.IsWhiteSpace(c)) continue;
                else break;
            }
            if (hex.Length < 16 || hex.Length % 2 != 0) return null;
            byte[] raw = Convert.FromHexString(hex.ToString());
            return FinishPictBytes(kind, raw);
        }
        catch { return null; }
    }

    private static bool IsRtfLetter(char c) =>
        (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static byte[]? FinishPictBytes(string kind, byte[] raw)
    {
        if (kind.StartsWith("dib", StringComparison.Ordinal))
            return DibToBmp(raw);
        if (kind.StartsWith("wmetafile", StringComparison.Ordinal))
            return WmetafileToBmp(raw);
        return raw;
    }

    /// <summary>
    /// wmetafile blobs start with a 22-byte Aldus PLACEABLE header followed by
    /// a standard WMF — neither opens directly in Photos. Re-render to BMP via
    /// the Win2D-free path: parse WMF records is overkill, so fall back to BMP
    /// only when a DIB can be located; otherwise return null (caller reports
    /// unsupported with diagnostics).
    /// </summary>
    private static byte[]? WmetafileToBmp(byte[] raw)
    {
        try
        {
            // Strip the 22-byte placeable header when present (D7 CD C6 9A).
            int off = 0;
            if (raw.Length > 22 && raw[0] == 0xD7 && raw[1] == 0xCD && raw[2] == 0xC6 && raw[3] == 0x9A)
                off = 22;
            if (raw.Length - off < 40) return null;
            // A METAHEADER follows; a true DIB render needs GDI playback which
            // is unavailable — signal unsupported so the UI can say so clearly.
            return null;
        }
        catch { return null; }
    }

    /// <summary>Wraps a bare DIB (dibblip has no BMP file header) into a .bmp byte array.</summary>
    private static byte[]? DibToBmp(byte[] dib)
    {
        try
        {
            if (dib.Length < 40) return null;
            byte[] bmp = new byte[14 + dib.Length];
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            BitConverter.GetBytes(14 + dib.Length).CopyTo(bmp, 2);
            BitConverter.GetBytes(14).CopyTo(bmp, 10);
            dib.CopyTo(bmp, 14);
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>
    /// Right-click → View Image in Full Size: opens the image in the default
    /// Windows photo viewer (Photos). Strategy: (1) decode the \pict blob and
    /// save as PNG/JPG/BMP when the format allows; (2) otherwise save the whole
    /// note as .rtf and open it in the RTF viewer (WordPad/Word) — RTF always
    /// renders the image, so "view" never dead-ends on clipboard wmetafile art.
    /// </summary>
    private async void OnNoteViewImageFull(object sender, RoutedEventArgs e)
    {
        try
        {
            ShowNoteBar("Opening image…", InfoBarSeverity.Informational);
            NoteImageHit? hit = FindImageHit();
            if (hit == null)
            {
                int n = ExtractPictBlocks(GetNoteRtf()).Count;
                ShowNoteBar(n == 0
                    ? "No image found in this note — paste an image first."
                    : $"Found {n} image(s) but none is selected — click the image, then right-click → View Image in Full Size.",
                    InfoBarSeverity.Warning);
                return;
            }
            string? pict = NthPictBlock(hit.FullRtf, CountFffcBefore(NoteEditor, hit.Range.StartPosition));
            if (pict == null)
            {
                ShowNoteBar("Could not find this image in the note.", InfoBarSeverity.Warning);
                return;
            }
            string dir = Path.Combine(Path.GetTempPath(), "ProviderHub");
            Directory.CreateDirectory(dir);
            byte[]? bytes = DecodePictBytes(pict);
            if (bytes != null && bytes.Length > 0)
            {
                string ext = DetectImageExtension(bytes);
                string file = Path.Combine(dir, $"note-image-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}{ext}");
                await File.WriteAllBytesAsync(file, bytes);
                var tmp = await Windows.Storage.StorageFile.GetFileFromPathAsync(file);
                bool launched = await Windows.System.Launcher.LaunchFileAsync(tmp);
                ShowNoteBar(launched ? "Image opened in the photo viewer." : "Could not launch the photo viewer.",
                    launched ? InfoBarSeverity.Informational : InfoBarSeverity.Warning);
                return;
            }
            // Clipboard wmetafile/dibitmap art can't decode to a bitmap — hand
            // the whole note RTF to the system RTF viewer instead (full size).
            string rtfFile = Path.Combine(dir, $"note-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.rtf");
            await File.WriteAllTextAsync(rtfFile, hit.FullRtf);
            var rtfTmp = await Windows.Storage.StorageFile.GetFileFromPathAsync(rtfFile);
            bool rtfLaunched = await Windows.System.Launcher.LaunchFileAsync(rtfTmp);
            ShowNoteBar(rtfLaunched
                ? "Image opened at full size in the document viewer (clipboard art can't open in Photos directly)."
                : "Could not open the image viewer.",
                rtfLaunched ? InfoBarSeverity.Informational : InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Full-size image view failed.");
            ShowNoteBar("Could not open the image in the photo viewer.", InfoBarSeverity.Warning);
        }
    }

    private static string DetectImageExtension(byte[] bytes)
    {
        try
        {
            if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                return ".png";
            if (bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                return ".jpg";
            if (bytes.Length > 1 && bytes[0] == 0x42 && bytes[1] == 0x4D)
                return ".bmp";
            if (bytes.Length > 5 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
                return ".gif";
        }
        catch { }
        return ".png";
    }

    /// <summary>
    /// Validates bitmap magic bytes before handing the file to Photos.
    /// Returns null when OK, otherwise a short cause ("bad PNG header"…).
    /// </summary>
    private static string? ValidateImageSignature(byte[] bytes)
    {
        try
        {
            if (bytes.Length < 16) return "file too small";
            // PNG: 89 50 4E 47 0D 0A 1A 0A.
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            {
                byte[] pngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
                for (int i = 0; i < pngSig.Length; i++)
                    if (bytes[i] != pngSig[i]) return "bad PNG header";
                return null;
            }
            // JPEG: FF D8 … FF D9.
            if (bytes[0] == 0xFF && bytes[1] == 0xD8)
            {
                if (bytes[^2] != 0xFF || bytes[^1] != 0xD9) return "truncated JPEG";
                return null;
            }
            // BMP: "BM".
            if (bytes[0] == 0x42 && bytes[1] == 0x4D) return null;
            // GIF: "GIF87a"/"GIF89a".
            if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return null;
            return "unknown format";
        }
        catch { return "unreadable data"; }
    }

    private string GetNoteRtf()
    {
        try
        {
            NoteEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out string rtf);
            return rtf ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>Right-click → Delete Image: removes the embedded image at the caret.</summary>
    private void OnNoteDeleteImage(object sender, RoutedEventArgs e)
    {
        try
        {
            NoteImageHit? hit = FindImageHit();
            if (hit == null)
            {
                ShowNoteBar("No image found in this note — paste an image first.", InfoBarSeverity.Warning);
                return;
            }
            hit.Range.SetText(Microsoft.UI.Text.TextSetOptions.None, string.Empty);
            NoteEditor.Focus(FocusState.Programmatic);
            _noteDirty = true;
            NoteSaveState.Text = "Editing…";
            StartNoteAutosave();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Image delete failed.");
            ShowNoteBar("Could not delete the image.", InfoBarSeverity.Warning);
        }
    }

    private async void OnBulkAddKeys(object sender, RoutedEventArgs e)
    {
        _vm.BulkKeyText = BulkKeyInput.Text;
        _vm.ValidateWhileAdding = BulkValidateBox.IsChecked == true;
        await RunDetailActionAsync(() => _vm.ImportBulkKeysAsync());
        FocusBulkInputTail(); // caret drops one line below the added keys
    }

    /// <summary>Moves the bulk-input caret to a fresh empty line at the end.</summary>
    private void FocusBulkInputTail()
    {
        try
        {
            BulkKeyInput.Focus(FocusState.Programmatic);
            BulkKeyInput.SelectionStart = BulkKeyInput.Text?.Length ?? 0;
            BulkKeyInput.SelectionLength = 0;
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Bulk input focus failed."); }
    }

    // ---------- Clipboard Grabber ----------

    private bool _grabberOn;
    private string _lastGrabbedText = string.Empty;
    private bool _grabBusy;
    private int _grabAdded;

    private async void OnGrabberToggled(object sender, RoutedEventArgs e)
    {
        bool on = GrabberSwitch.IsOn;
        if (on)
            _lastGrabbedText = await ReadClipboardTextAsync().ConfigureAwait(true);
        SetGrabber(on);
    }

    private void SetGrabber(bool on)
    {
        _grabberOn = on;
        _ = App.RunOnUIThreadAsync(() =>
        {
            try { GrabberSwitch.IsOn = on; } catch { }
        }).AsTask();
        _ = App.RunOnUIThreadAsync(() =>
        {
            _vm.IsGrabberOn = on;
            _vm.GrabberStatus = on
                ? "Grabber ON — copy any text and it lands in the box below, one key per line. Press Add All Keys to save."
                : string.Empty;
        }).AsTask();
        if (on)
        {
            _grabAdded = 0;
            Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged += OnClipboardChanged;
            FocusBulkInputTail();
        }
        else
        {
            try { Windows.ApplicationModel.DataTransfer.Clipboard.ContentChanged -= OnClipboardChanged; } catch { }
            if (_grabAdded > 0)
                ShowBar($"Grabber stopped — {_grabAdded} grabbed line(s) in the box. Press Add All Keys to save.", InfoBarSeverity.Informational);
            _grabAdded = 0;
            _lastGrabbedText = string.Empty;
        }
    }

    private static async Task<string> ReadClipboardTextAsync()
    {
        try
        {
            var data = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
                return (await data.GetTextAsync()).Trim();
        }
        catch { }
        return string.Empty;
    }

    private async void OnClipboardChanged(object? sender, object e)
    {
        if (!_grabberOn || _grabBusy) return;
        string text;
        try
        {
            var data = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (!data.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
            text = (await data.GetTextAsync()).Trim();
        }
        catch { return; }
        if (string.IsNullOrEmpty(text) || string.Equals(text, _lastGrabbedText, StringComparison.Ordinal)) return;
        _lastGrabbedText = text;
        _grabBusy = true;
        try
        {
            // Grabber collects into the bulk box (one key per line) — nothing is
            // saved until the user presses "Add All Keys".
            int added = 0;
            await App.RunOnUIThreadAsync(() =>
            {
                added = AppendGrabbedLine(text);
                if (added > 0) _grabAdded += added;
                _vm.GrabberStatus = added > 0
                    ? $"Grabber ON — {added} line(s) grabbed (total {_grabAdded}). Press Add All Keys to save."
                    : "Grabber ON — duplicate or empty line skipped.";
                FocusBulkInputTail();
            }).AsTask().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard grab handling failed.");
        }
        finally
        {
            _grabBusy = false;
        }
    }

    /// <summary>
    /// Appends one clipboard text as a single line to the bulk box. Multi-line
    /// pastes fan out to one line each; existing lines are never duplicated.
    /// Returns how many lines were appended. Runs on the UI thread.
    /// </summary>
    private int AppendGrabbedLine(string text)
    {
        string current = BulkKeyInput.Text ?? string.Empty;
        HashSet<string> existing = new(
            current.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0),
            StringComparer.Ordinal);
        List<string> fresh = text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#') && !existing.Contains(l))
            .ToList();
        if (fresh.Count == 0) return 0;
        StringBuilder sb = new(current);
        if (current.Length > 0 && !current.EndsWith('\r') && !current.EndsWith('\n'))
            sb.AppendLine();
        foreach (string line in fresh)
        {
            sb.AppendLine(line);
            existing.Add(line);
        }
        BulkKeyInput.Text = sb.ToString();
        _vm.BulkKeyText = BulkKeyInput.Text;
        return fresh.Count;
    }

    private async void OnSyncModels(object sender, RoutedEventArgs e)
    {
        await RunDetailActionAsync(() => _vm.SyncModelsAsync());
        // Safety net: a bulk Clear()+Add refresh occasionally doesn't repaint
        // in place (rows appear only after a tab switch). Rebinding the same
        // live collections forces an immediate repaint — no data change.
        try
        {
            ManualModelsList.ItemsSource = null;
            ManualModelsList.ItemsSource = _vm.ManualModels;
            ModelsList.ItemsSource = null;
            ModelsList.ItemsSource = _vm.Models;
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Models list rebind failed."); }
    }

    private async void OnTestAllModels(object sender, RoutedEventArgs e) => await RunDetailActionAsync(() => _vm.TestAllModelsAsync());

    private void OnStopModelTests(object sender, RoutedEventArgs e) => _vm.CancelModelTests();

    private async void OnTestSelectedModels(object sender, RoutedEventArgs e) => await RunDetailActionAsync(() => _vm.TestSelectedModelsAsync());

    private void OnToggleSelectAllModels(object sender, RoutedEventArgs e) => _vm.ToggleSelectAllModels();

    private async void OnHideSelectedModels(object sender, RoutedEventArgs e)
    {
        await RunDetailActionAsync(async () =>
        {
            int hidden = await _vm.HideSelectedModelsAsync();
            ShowBar($"Hidden {hidden} model(s).", InfoBarSeverity.Informational);
        });
    }

    private async void OnUnhideAllModels(object sender, RoutedEventArgs e)
    {
        await RunDetailActionAsync(async () =>
        {
            int count = await _vm.UnhideAllModelsAsync();
            ShowBar(count > 0 ? $"Unhidden {count} model(s)." : "No hidden models.", InfoBarSeverity.Informational);
        });
    }

    private async void OnDeleteSelectedModels(object sender, RoutedEventArgs e)
    {
        int count = _vm.SelectedModelCount;
        if (count == 0) return;
        ContentDialog dialog = new()
        {
            Title = "Delete selected models?",
            Content = $"{count} model(s) will be deleted.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunDetailActionAsync(async () =>
        {
            int deleted = await _vm.DeleteSelectedModelsAsync();
            ShowBar($"Deleted {deleted} model(s).", InfoBarSeverity.Informational);
        });
    }

    private async void OnToggleModelHidden(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ProviderModelRowViewModel row)
            await RunDetailActionAsync(() => _vm.ToggleModelHiddenAsync(row));
    }

    private async void OnTestModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ProviderModelRowViewModel row)
            await RunDetailActionAsync(() => _vm.TestSingleModelAsync(row));
    }

    private async void OnCopyModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ProviderModelRowViewModel row)
            await ProvidersViewModel.CopyToClipboardAsync(row.ModelId);
    }

    private async void OnDeleteModel(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProviderModelRowViewModel row) return;
        ContentDialog dialog = new()
        {
            Title = "Delete model?",
            Content = $"'{row.ModelId}' will be removed from this provider.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await _vm.DeleteModelAsync(row);
    }

    private async void OnAddModel(object sender, RoutedEventArgs e)
    {
        // Bulk-capable: one model ID per line (single ID still works).
        TextBox idBox = new()
        {
            Header = "Model ID",
            PlaceholderText = "gpt-4o-mini\none model ID per line",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 100,
            MaxHeight = 220
        };
        TextBlock helpBlock = new()
        {
            Text = "Enter one model ID per line",
            Opacity = 0.65,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };

        ContentDialog dialog = new()
        {
            Title = $"Add model — {_vm.ProviderTitle}",
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            Content = new StackPanel { Spacing = 8, MinWidth = 380, Children = { ProvidersPage.WrapWithPasteButton(idBox), helpBlock } },
            XamlRoot = XamlRoot,
            IsPrimaryButtonEnabled = false
        };
        Services.FocusBlur.AttachDialog(dialog);
        idBox.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = idBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Any(l => !string.IsNullOrWhiteSpace(l));
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        await _vm.AddManualModelsAsync(idBox.Text);
    }

    private async void OnRevealKey(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ApiKeyRowViewModel row)
            await RunDetailActionAsync(() => RevealKeyAsync(row));
    }

    private async Task RevealKeyAsync(ApiKeyRowViewModel row)
    {
        if (row.IsRevealed)
        {
            row.IsRevealed = false;
            row.MaskedSecret = "••••••••••••";
            return;
        }
        ISecretResolver secrets = App.Host.Services.GetRequiredService<ISecretResolver>();
        string? plain = await secrets.RevealApiKeySecretAsync(row.Key);
        if (string.IsNullOrEmpty(plain))
        {
            row.MaskedSecret = "(no stored secret)";
            ShowBar($"No stored secret for '{row.Label}' — re-add it via Bulk add.", InfoBarSeverity.Warning);
            return;
        }
        row.MaskedSecret = plain.Length <= 8 ? new string('•', plain.Length)
            : plain[..4] + new string('•', Math.Min(12, plain.Length - 8)) + plain[^4..];
        row.IsRevealed = true;
    }

    private async void OnCopyKey(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ApiKeyRowViewModel row) return;
        await RunDetailActionAsync(async () =>
        {
            ISecretResolver secrets = App.Host.Services.GetRequiredService<ISecretResolver>();
            string? plain = await secrets.RevealApiKeySecretAsync(row.Key);
            if (string.IsNullOrEmpty(plain))
            {
                ShowBar("No stored secret for this key — re-add it via Bulk add.", InfoBarSeverity.Warning);
                return;
            }
            await ProvidersViewModel.CopyToClipboardAsync(plain);
            ShowBar($"Key '{row.Label}' copied to clipboard.", InfoBarSeverity.Informational);
        });
    }

    private void OnToggleSelectAllKeys(object sender, RoutedEventArgs e)
    {
        _vm.ToggleSelectAll();
    }

    /// <summary>
    /// "Copy All Keys" on this page: the very same payload the provider card's button produces —
    /// every ACTIVE key, plaintext, one per line and no header.
    /// </summary>
    private async void OnCopyAllKeys(object sender, RoutedEventArgs e)
    {
        await RunDetailActionAsync(async () =>
        {
            List<string> plain = await _vm.GetPlainKeysAsync(selectedOnly: false).ConfigureAwait(true);
            if (plain.Count == 0)
            {
                ShowBar("No active key with a readable secret to copy.", InfoBarSeverity.Warning);
                return;
            }
            await ProvidersViewModel.CopyToClipboardAsync(string.Join(Environment.NewLine, plain));
            ShowBar($"{plain.Count} key(s) copied to clipboard.", InfoBarSeverity.Informational);
        });
    }

    /// <summary>Copies only the ticked rows (any status), one key per line.</summary>
    private async void OnCopySelectedKeys(object sender, RoutedEventArgs e)
    {
        await RunDetailActionAsync(async () =>
        {
            List<string> plain = await _vm.GetPlainKeysAsync(selectedOnly: true).ConfigureAwait(true);
            if (plain.Count == 0)
            {
                ShowBar("The selected key(s) have no readable secret — re-add them via Bulk add.", InfoBarSeverity.Warning);
                return;
            }
            await ProvidersViewModel.CopyToClipboardAsync(string.Join(Environment.NewLine, plain));
            ShowBar($"{plain.Count} selected key(s) copied to clipboard.", InfoBarSeverity.Informational);
        });
    }

    private async void OnDeleteSelectedKeys(object sender, RoutedEventArgs e)
    {
        int count = _vm.SelectedKeyCount;
        if (count == 0) return;
        ContentDialog dialog = new()
        {
            Title = "Delete selected keys?",
            Content = $"{count} key(s) will be deleted.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunDetailActionAsync(async () =>
        {
            int deleted = await _vm.DeleteSelectedKeysAsync();
            ShowBar($"Deleted {deleted} key(s).", InfoBarSeverity.Informational);
        });
    }

    private async void OnTestKey(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ApiKeyRowViewModel row)
            await RunDetailActionAsync(() => _vm.TestKeyAsync(row));
    }

    private async void OnTestAllKeys(object sender, RoutedEventArgs e)
    {
        await RunDetailActionAsync(() => _vm.TestAllKeysAsync());
    }

    private void OnStopKeyTests(object sender, RoutedEventArgs e) => _vm.CancelKeyTests();

    private async void OnDeleteKey(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ApiKeyRowViewModel row) return;
        ContentDialog dialog = new()
        {
            Title = "Delete key?",
            Content = $"'{row.Label}' will be deleted.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await _vm.DeleteKeyAsync(row);
    }
}
