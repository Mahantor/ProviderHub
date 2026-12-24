using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProviderHub.App.ViewModels;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Application.Services;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.App.Views;

public sealed partial class ProxiesPage : Page
{
    private readonly ProxiesViewModel _vm;

    public ProxiesViewModel Vm => _vm;

    public ProxiesPage()
    {
        InitializeComponent();
        _vm = App.Host.Services.GetRequiredService<ProxiesViewModel>();
        DataContext = _vm;
        Loaded += async (_, _) =>
        {
            try { await _vm.LoadAsync(CancellationToken.None); }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Proxies load failed."); }
        };
    }

    /// <summary>
    /// Fallback when the SVG tile fails to load (e.g. stale publish output
    /// missing Assets/Proxies): hide the broken image and reveal the glyph.
    /// </summary>
    private void OnProxyIconFailed(object sender, ExceptionRoutedEventArgs e)
    {
        try
        {
            if (sender is Microsoft.UI.Xaml.Controls.Image img
                && img.Parent is Microsoft.UI.Xaml.Controls.Grid grid)
            {
                img.Visibility = Visibility.Collapsed;
                foreach (UIElement child in grid.Children)
                {
                    if (child is FontIcon icon) icon.Visibility = Visibility.Visible;
                }
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Proxy icon fallback failed."); }
        Serilog.Log.Warning("Proxy icon failed to load: {Error}", e.ErrorMessage);
    }

    /// <summary>Shows a ViewModel status/error line in the page's InfoBar.</summary>
    private void ShowProxiesBar(string message, InfoBarSeverity severity)
    {
        ProxiesBar.Message = message;
        ProxiesBar.Severity = severity;
        ProxiesBar.IsOpen = true;
    }

    /// <summary>
    /// Reloads the list and surfaces failures inline. Every mutation path
    /// (Add / Deploy / Batch / TestAll) funnels through here so a failed
    /// reload can never leave a stale list silently.
    /// When expectId is given (single new proxy), a missed row is ALSO shown
    /// as an error instead of pretending the refresh worked.
    /// BULLETPROOF FIX (log proved present=true yet UI stale): after the
    /// reload, the bound ItemsSource is re-seated on the UI thread
    /// (null → same instance). This forces the ItemsControl panel to rebuild
    /// its realized rows even if a CollectionChanged batch was coalesced away
    /// while the Deploy ContentDialog still owned the visual tree.
    /// </summary>
    private async Task RefreshListAsync(Guid? expectId = null, CancellationToken ct = default)
    {
        bool ok = await _vm.RefreshAfterChangeAsync(expectId, ct).ConfigureAwait(true);
        if (!ok)
        {
            string msg = _vm.StatusMessage.Length > 0
                ? _vm.StatusMessage
                : "The proxy was saved, but the list did not show it — reopen this tab to reload.";
            ShowProxiesBar(msg, InfoBarSeverity.Error);
            Serilog.Log.Warning("Proxies refresh missed new row {Id}.", expectId);
            return;
        }
        try
        {
            await App.RunOnUIThreadAsync(() =>
            {
                // NOTE: same instance — only re-seats the panel, never breaks binding.
                object? src = ProxyList.ItemsSource;
                ProxyList.ItemsSource = null;
                ProxyList.ItemsSource = src;
                ProxyList.UpdateLayout();
            }).AsTask().ConfigureAwait(true);
            ShowProxiesBar(
                expectId.HasValue
                    ? $"Relay added — list now shows {_vm.Proxies.Count} proxies."
                    : $"List refreshed — {_vm.Proxies.Count} proxies.",
                InfoBarSeverity.Informational);
            Serilog.Log.Information("Proxies UI re-seated: {Count} rows visible.", _vm.Proxies.Count);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Proxies UI re-seat failed.");
        }
    }

    private async void OnTestProxy(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ProxyRowViewModel row)
        {
            ProxiesBusyRing.Visibility = Visibility.Visible;
            try { await _vm.TestProxyAsync(row, CancellationToken.None); }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Proxy test failed."); }
            finally { ProxiesBusyRing.Visibility = Visibility.Collapsed; }
            try { App.MainWindow?.RefreshStatusAsync(); } catch { }
        }
    }

    private async void OnUseProxy(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ProxyRowViewModel row)
        {
            try
            {
                await _vm.UseProxyAsync(row, CancellationToken.None);
                ActiveProxyText.Text = _vm.ActiveProxyName;
                App.MainWindow?.RefreshStatusAsync();
            }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Use proxy failed."); }
        }
    }

    private async void OnUseDirect(object sender, RoutedEventArgs e)
    {
        try
        {
            await _vm.UseDirectAsync(CancellationToken.None);
            ActiveProxyText.Text = _vm.ActiveProxyName;
            App.MainWindow?.RefreshStatusAsync();
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Use direct failed."); }
    }

    private async void OnDeleteProxy(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProxyRowViewModel row) return;
        try
        {
            ContentDialog dialog = new()
            {
                Title = "Delete proxy?",
                Content = $"'{row.Name}' will be deleted.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                await _vm.DeleteProxyAsync(row, CancellationToken.None);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Delete proxy failed."); }
    }

    private async void OnEditProxy(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProxyRowViewModel row) return;
        if (_vm.IsBusy || row.IsTesting) return;
        try
        {
            IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
            Proxy original = await db.Proxies.GetByIdAsync(row.Proxy.Id)
                ?? throw new InvalidOperationException("Proxy no longer exists.");
            bool isRelay = original.Type == ProxyType.Cloudflare;
            CloudflareWorker? worker = isRelay && original.CloudflareWorkerId.HasValue
                ? await db.CloudflareWorkers.GetByIdAsync(original.CloudflareWorkerId.Value)
                : null;
            if (isRelay && worker == null)
                throw new InvalidOperationException("The linked Cloudflare worker could not be found.");

            string originalWorkerUrl = worker?.WorkerUrl ?? string.Empty;
            TextBox nameBox = new() { Header = "Name", Text = original.Name };
            ComboBox typeBox = new()
            {
                Header = "Type",
                ItemsSource = new[] { "HTTP", "HTTPS", "SOCKS4", "SOCKS5" },
                SelectedIndex = isRelay ? 0 : (int)original.Type
            };
            TextBox hostBox = new() { Header = "Host", Text = original.Host };
            NumberBox portBox = new() { Header = "Port", Minimum = 1, Maximum = 65535, Value = original.Port };
            TextBox userBox = new() { Header = "Username (optional)", Text = original.Username ?? string.Empty };
            PasswordBox passBox = new() { Header = "New password (leave blank to keep current)" };
            TextBox urlBox = new() { Header = "Worker URL", Text = worker?.WorkerUrl ?? string.Empty };
            TextBlock errorBlock = new()
            {
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.DarkRed),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            StackPanel form = new() { Spacing = 12, MinWidth = 400 };
            form.Children.Add(nameBox);
            if (isRelay)
            {
                form.Children.Add(urlBox);
                form.Children.Add(new TextBlock
                {
                    Text = "Updates local relay settings only; does not redeploy the worker.",
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.7
                });
            }
            else
            {
                form.Children.Add(typeBox);
                form.Children.Add(hostBox);
                form.Children.Add(portBox);
                form.Children.Add(userBox);
                form.Children.Add(passBox);
            }
            form.Children.Add(errorBlock);
            ContentDialog dialog = new()
            {
                Title = isRelay ? "Edit Cloudflare relay" : "Edit proxy",
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                Content = new ScrollViewer { Content = form, MaxHeight = 520 },
                XamlRoot = XamlRoot
            };
            Services.FocusBlur.AttachDialog(dialog);
            bool saving = false;
            bool saved = false;
            dialog.Closing += (s, args) => args.Cancel = saving;
            dialog.PrimaryButtonClick += async (s, args) =>
            {
                args.Cancel = true;
                if (saving) return;
                saving = true;
                dialog.IsPrimaryButtonEnabled = false;
                foreach (Control input in form.Children.OfType<Control>()) input.IsEnabled = false;
                errorBlock.Visibility = Visibility.Collapsed;
                try
                {
                    if (string.IsNullOrWhiteSpace(nameBox.Text))
                        throw new ArgumentException("Enter a proxy name.");
                    if (isRelay && (!Uri.TryCreate(urlBox.Text.Trim(), UriKind.Absolute, out Uri? uri)
                        || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host)
                        || !string.IsNullOrEmpty(uri.UserInfo)))
                        throw new ArgumentException("Enter a valid HTTPS worker URL without credentials.");
                    if (!isRelay && (string.IsNullOrWhiteSpace(hostBox.Text)
                        || typeBox.SelectedIndex < 0 || !double.IsFinite(portBox.Value)
                        || portBox.Value < 1 || portBox.Value > 65535 || portBox.Value != Math.Truncate(portBox.Value)))
                        throw new ArgumentException("Enter a host and a whole-number port from 1 to 65535.");

                    Proxy proxy = await db.Proxies.GetByIdAsync(original.Id)
                        ?? throw new InvalidOperationException("Proxy no longer exists.");
                    string? username = isRelay ? proxy.Username
                        : string.IsNullOrWhiteSpace(userBox.Text) ? null : userBox.Text.Trim();
                    bool replacePassword = !isRelay && !string.IsNullOrEmpty(passBox.Password);
                    ProxyAuthenticationMethod auth = isRelay ? proxy.AuthMethod
                        : username != null || replacePassword || !string.IsNullOrEmpty(proxy.StorageReference)
                            ? ProxyAuthenticationMethod.Basic : ProxyAuthenticationMethod.None;
                    bool connectionChanged = isRelay
                        ? originalWorkerUrl != urlBox.Text.Trim()
                        : proxy.Type != (ProxyType)typeBox.SelectedIndex
                            || !string.Equals(proxy.Host, hostBox.Text.Trim(), StringComparison.OrdinalIgnoreCase)
                            || proxy.Port != (int)portBox.Value || proxy.Username != username
                            || proxy.AuthMethod != auth || replacePassword;
                    if (connectionChanged) proxy.ResetTestResult();
                    proxy.UpdateBasicInfo(nameBox.Text.Trim(), isRelay ? proxy.Type : (ProxyType)typeBox.SelectedIndex,
                        isRelay ? proxy.Host : hostBox.Text.Trim(), isRelay ? proxy.Port : (int)portBox.Value,
                        auth, username, proxy.CountryIso, proxy.IsEnabled, proxy.Priority,
                        proxy.BandwidthLimitBytesPerSec, proxy.CloudflareWorkerId);
                    await App.Host.Services.GetRequiredService<IDuplicateDetector>().ThrowIfDuplicateAsync(proxy);

                    if (replacePassword)
                    {
                        Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                            App.Host.Services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
                        AppSettings settings = await db.LoadOrCreateSettingsAsync();
                        using ProtectedString password = ProtectedString.FromPlaintext(passBox.Password);
                        (string storageRef, SecureStorageBackend backend) = await storage.StoreDefaultWithBackendAsync(
                            "Proxy", proxy.Id, "password-" + Guid.NewGuid().ToString("N"), password, settings.DefaultStorageBackend);
                        string? oldReference = proxy.StorageReference;
                        SecureStorageBackend oldBackend = proxy.PasswordStorageBackend;
                        proxy.AttachStorageReference(storageRef, backend);
                        try { await db.Proxies.UpdateAsync(proxy); }
                        catch
                        {
                            try { await storage.For(backend).DeleteSecretAsync(storageRef); } catch { }
                            throw;
                        }
                        if (!string.IsNullOrEmpty(oldReference))
                        {
                            try { await storage.For(oldBackend).DeleteSecretAsync(oldReference); } catch { }
                        }
                    }
                    else
                    {
                        CloudflareWorker? previousWorker = null;
                        if (worker != null && connectionChanged)
                        {
                            previousWorker = await db.CloudflareWorkers.GetByIdAsync(worker.Id)
                                ?? throw new InvalidOperationException("The linked Cloudflare worker could not be found.");
                            worker.UpdateBasicInfo(previousWorker.Name, urlBox.Text.Trim(), previousWorker.AccountId, previousWorker.ZoneId,
                                previousWorker.WorkerScriptName, previousWorker.HealthCheckIntervalSeconds, previousWorker.ExpectedHealthCheckResponse,
                                previousWorker.MaxConcurrentConnections, previousWorker.RoutingMode, previousWorker.IsEnabled);
                            await db.CloudflareWorkers.UpdateAsync(worker);
                        }
                        try { await db.Proxies.UpdateAsync(proxy); }
                        catch
                        {
                            if (previousWorker != null)
                            {
                                await db.CloudflareWorkers.UpdateAsync(previousWorker);
                                worker = previousWorker;
                            }
                            throw;
                        }
                    }
                    saved = true;
                    saving = false;
                    dialog.Hide();
                }
                catch (Exception ex)
                {
                    errorBlock.Text = ex.Message;
                    errorBlock.Visibility = Visibility.Visible;
                }
                finally
                {
                    saving = false;
                    dialog.IsPrimaryButtonEnabled = true;
                    foreach (Control input in form.Children.OfType<Control>()) input.IsEnabled = true;
                }
            };
            await dialog.ShowAsync();
            passBox.Password = string.Empty;
            if (saved)
            {
                await RefreshListAsync();
                ActiveProxyText.Text = _vm.ActiveProxyName;
                App.MainWindow?.RefreshStatusAsync();
            }
        }
        catch (Exception ex)
        {
            ShowProxiesBar(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void OnAddProxy(object sender, RoutedEventArgs e)
    {
        TextBox nameBox = new() { Header = "Name", PlaceholderText = "Germany SOCKS5" };
        ComboBox typeBox = new()
        {
            Header = "Type",
            ItemsSource = new[] { "HTTP", "HTTPS", "SOCKS4", "SOCKS5" },
            SelectedIndex = 0
        };
        TextBox hostBox = new() { Header = "Host", PlaceholderText = "127.0.0.1" };
        NumberBox portBox = new() { Header = "Port", Minimum = 1, Maximum = 65535, Value = 1080, SpinButtonPlacementMode = Microsoft.UI.Xaml.Controls.NumberBoxSpinButtonPlacementMode.Inline };
        TextBox userBox = new() { Header = "Username (optional)" };
        PasswordBox passBox = new() { Header = "Password (optional)" };
        // NOTE: errors surface inline — a second ContentDialog would crash ("only a single ContentDialog").
        TextBlock errorBlock = new() { Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.DarkRed), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

        ContentDialog dialog = new()
        {
            Title = "Add proxy",
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            Content = new StackPanel { Spacing = 12, MinWidth = 400, Children = { nameBox, typeBox, hostBox, portBox, userBox, passBox, errorBlock } },
            XamlRoot = XamlRoot,
            IsPrimaryButtonEnabled = false
        };
        Services.FocusBlur.AttachDialog(dialog);
        void Validate() => dialog.IsPrimaryButtonEnabled =
            !string.IsNullOrWhiteSpace(nameBox.Text) && !string.IsNullOrWhiteSpace(hostBox.Text) && portBox.Value >= 1;
        nameBox.TextChanged += (_, _) => Validate();
        hostBox.TextChanged += (_, _) => Validate();
        portBox.ValueChanged += (_, _) => Validate();

        // Retry loop: keep the dialog open on save errors (a nested error dialog would crash).
        while (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            errorBlock.Visibility = Visibility.Collapsed;
            try
            {
                IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
                IDuplicateDetector detector = App.Host.Services.GetRequiredService<IDuplicateDetector>();

                ProxyType type = typeBox.SelectedIndex switch
                {
                    1 => ProxyType.Https,
                    2 => ProxyType.Socks4,
                    3 => ProxyType.Socks5,
                    _ => ProxyType.Http
                };
                string? username = string.IsNullOrWhiteSpace(userBox.Text) ? null : userBox.Text.Trim();
                string? password = string.IsNullOrEmpty(passBox.Password) ? null : passBox.Password;

                Proxy proxy = Proxy.Create(nameBox.Text.Trim(), type, hostBox.Text.Trim(), (int)portBox.Value,
                    username != null || password != null ? ProxyAuthenticationMethod.Basic : ProxyAuthenticationMethod.None,
                    username, password);
                await detector.ThrowIfDuplicateAsync(proxy);
                await db.Proxies.AddAsync(proxy);
                // Persist proxy password to secure storage (same reason as API keys).
                if (!string.IsNullOrEmpty(password))
                {
                    try
                    {
                        Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                            App.Host.Services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
                        AppSettings settings = await db.LoadOrCreateSettingsAsync().ConfigureAwait(false);
                        using ProtectedString ps = ProtectedString.FromPlaintext(password);
                        (string storageRef, SecureStorageBackend actualBackend) = await storage.StoreDefaultWithBackendAsync(
                            "Proxy", proxy.Id, "password", ps, settings.DefaultStorageBackend).ConfigureAwait(false);
                        proxy.AttachStorageReference(storageRef, actualBackend);
                        await db.Proxies.UpdateAsync(proxy);
                    }
                    catch (Exception storeEx)
                    {
                        Serilog.Log.Warning(storeEx, "Proxy saved but password storage failed.");
                    }
                }
                await _vm.AddProxyRowAsync(proxy, CancellationToken.None).ConfigureAwait(true);
                await RefreshListAsync(proxy.Id, CancellationToken.None).ConfigureAwait(true);
                break;
            }
            catch (Exception ex)
            {
                errorBlock.Text = ex.Message;
                errorBlock.Visibility = Visibility.Visible;
            }
        }
    }

    /// <summary>
    /// Deploys a Cloudflare Worker relay (9router-style proxy-pool relay):
    /// the worker forwards provider traffic through Cloudflare's edge network.
    /// The API token is used once for deployment and never stored.
    /// </summary>
    private async void OnDeployCloudflareRelay(object sender, RoutedEventArgs e)
    {
        TextBox accountBox = new() { Header = "Account ID", PlaceholderText = "your-cloudflare-account-id" };
        TextBlock accountHint = new()
        {
            Text = "Found on the right side of the Cloudflare dashboard overview page.",
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12
        };
        PasswordBox tokenBox = new() { Header = "API Token", PlaceholderText = "your-cloudflare-api-token" };
        TextBlock tokenHint = new()
        {
            Text = "Requires \"Workers Scripts: Edit\" permission. Create one at dash.cloudflare.com → My Profile → API Tokens → Create Token → Custom token (Account | Workers Scripts | Edit).",
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12
        };
        TextBox nameBox = new() { Header = "Worker name (optional)", PlaceholderText = "providerhub-relay" };
        TextBlock nameHint = new()
        {
            Text = "Unique name for your Cloudflare Worker. Leave empty for an auto-generated name.",
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12
        };
        TextBlock whatBox = new()
        {
            Text = "What is Cloudflare Relay?\nDeploys a Cloudflare Worker as a proxy relay. All AI provider requests are forwarded through Cloudflare's global edge network.\n• High-performance global routing and IP masking via Cloudflare Workers\n• Free tier: 100,000 requests per day\n• Requires Cloudflare Account ID and a Workers API Token (Edit Workers permission)",
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12
        };
        TextBlock errorBlock = new() { Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.DarkRed), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        // NOTE: staged loading indicator — the deploy takes a while (3 REST
        // calls to api.cloudflare.com), so the dialog shows an animated ring
        // + live step text instead of a frozen form. The whole input form is
        // disabled while busy so the user can't edit mid-flight.
        ProgressRing busy = new() { Width = 28, Height = 28, IsActive = false, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        TextBlock busyText = new()
        {
            Text = "Deploying…",
            FontSize = 13,
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        StackPanel busyRow = new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Children = { busy, busyText }
        };
        StackPanel formPanel = new()
        {
            Spacing = 8,
            Children = { whatBox, accountBox, accountHint, tokenBox, tokenHint, nameBox, nameHint }
        };

        StackPanel content = new()
        {
            Spacing = 8,
            MinWidth = 460,
            Children = { formPanel, busyRow, errorBlock }
        };

        ContentDialog dialog = new()
        {
            Title = "Deploy Cloudflare Relay",
            PrimaryButtonText = "Deploy Worker",
            CloseButtonText = "Cancel",
            Content = content,
            XamlRoot = XamlRoot,
            IsPrimaryButtonEnabled = false
        };
        Services.FocusBlur.AttachDialog(dialog);
        bool deployRunning = false;
        void Validate() => dialog.IsPrimaryButtonEnabled =
            !deployRunning && !string.IsNullOrWhiteSpace(accountBox.Text) && !string.IsNullOrEmpty(tokenBox.Password);
        accountBox.TextChanged += (_, _) => Validate();
        tokenBox.PasswordChanged += (_, _) => Validate();

        // NOTE: the deploy takes a while (3 REST calls + DB writes). The
        // dialog MUST stay open during the work (args.Cancel = true) —
        // otherwise it closes the instant Deploy is clicked and the busyRow
        // ProgressRing inside it is never visible ("I don't see the ring").
        // NOTE: (s, args) — NOT (_, args): the body assigns "_ = Task" and a
        // "_" lambda parameter would capture that assignment (Task→ContentDialog
        // CS0029). Named sender avoids the clash.
        dialog.PrimaryButtonClick += (s, args) =>
        {
            args.Cancel = true;
            if (deployRunning) return;
            _ = DeployRelayFlowAsync();
        };

        await dialog.ShowAsync();
        return;

        async Task DeployRelayFlowAsync()
        {
            deployRunning = true;
            errorBlock.Visibility = Visibility.Collapsed;
            // Staged loading state: freeze the inputs, show ring + live step.
            // NOTE: StackPanel is not a Control (no IsEnabled) — disable each
            // input directly; Opacity on the panel still dims the whole form.
            accountBox.IsEnabled = false;
            tokenBox.IsEnabled = false;
            nameBox.IsEnabled = false;
            formPanel.Opacity = 0.6;
            busyRow.Visibility = Visibility.Visible;
            busy.Visibility = Visibility.Visible;
            busy.IsActive = true;
            busyText.Visibility = Visibility.Visible;
            busyText.Text = "Contacting Cloudflare…";
            dialog.IsPrimaryButtonEnabled = false;
            // NOTE: Progress<T> captures the UI-thread context here (dialog is
            // open on the UI thread), so step text marshals back automatically.
            Progress<string> deployProgress = new(step => busyText.Text = step);
            try
            {
                Core.Application.Abstractions.Providers.ICloudflareDeployService deployer =
                    App.Host.Services.GetRequiredService<Core.Application.Abstractions.Providers.ICloudflareDeployService>();
                Core.Application.Abstractions.Providers.CloudflareDeployResult result = await deployer.DeployRelayAsync(
                    accountBox.Text.Trim(), tokenBox.Password, nameBox.Text.Trim(), CancellationToken.None, deployProgress);
                if (!result.Success || string.IsNullOrEmpty(result.WorkerUrl))
                    throw new InvalidOperationException(result.Error ?? "Deploy failed.");

                busyText.Text = "Saving relay…";
                IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
                CloudflareWorker worker = CloudflareWorker.Create(
                    string.IsNullOrWhiteSpace(nameBox.Text) ? "Cloudflare Relay" : nameBox.Text.Trim(),
                    result.WorkerUrl,
                    accountId: accountBox.Text.Trim(),
                    workerScriptName: string.IsNullOrWhiteSpace(nameBox.Text) ? null : nameBox.Text.Trim());
                await db.CloudflareWorkers.AddAsync(worker);

                Uri workerUri = new(result.WorkerUrl);
                Proxy relay = Proxy.CreateCloudflareRelay(worker.Name, worker.Id);
                await db.Proxies.AddAsync(relay);
                // NOTE: insert the relay row INSTANTLY, then reload for
                // authoritative order/count. A failed reload shows inline
                // instead of a silently stale list.
                await _vm.AddProxyRowAsync(relay, CancellationToken.None).ConfigureAwait(true);
                await RefreshListAsync(relay.Id, CancellationToken.None).ConfigureAwait(true);
                Serilog.Log.Information("Cloudflare relay '{Name}' deployed ({Url}) [pid={Pid}].",
                    relay.Name, result.WorkerUrl, Environment.ProcessId);
                deployRunning = false;
                try { dialog.Hide(); }
                catch (Exception hideEx) { Serilog.Log.Warning(hideEx, "Deploy dialog hide failed."); }
            }
            catch (Exception ex)
            {
                errorBlock.Text = ex.Message;
                errorBlock.Visibility = Visibility.Visible;
                deployRunning = false;
                dialog.IsPrimaryButtonEnabled = true;
                busy.IsActive = false;
                busy.Visibility = Visibility.Collapsed;
                busyText.Visibility = Visibility.Collapsed;
                busyRow.Visibility = Visibility.Collapsed;
                accountBox.IsEnabled = true;
                tokenBox.IsEnabled = true;
                nameBox.IsEnabled = true;
                formPanel.Opacity = 1;
            }
        }
    }

    /// <summary>9router-style batch proxy import: paste one proxy per line.</summary>
    private async void OnBatchImportProxies(object sender, RoutedEventArgs e)
    {
        TextBox input = new()
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 200,
            MaxHeight = 260,
            PlaceholderText = "http://user:pass@127.0.0.1:7897\nsocks5://1.2.3.4:1080\nhost:port:user:pass"
        };
        ContentDialog dialog = new()
        {
            Title = "Batch import proxies",
            PrimaryButtonText = "Import",
            CloseButtonText = "Cancel",
            Content = new StackPanel
            {
                Spacing = 12,
                MinWidth = 480,
                Children =
                {
                    new TextBlock { Text = "Paste proxies one per line. Supported: scheme://user:pass@host:port, host:port, host:port:user:pass", Opacity = 0.7, TextWrapping = TextWrapping.Wrap },
                    input
                }
            },
            XamlRoot = XamlRoot,
            IsPrimaryButtonEnabled = false
        };
        Services.FocusBlur.AttachDialog(dialog);
        input.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = input.Text.Trim().Length > 0;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        BulkProxyParseResult parse = BulkProxyParser.Parse(input.Text);
        if (parse.Entries.Count == 0)
        {
            await ShowErrorAsync("Nothing to import — no valid lines found.");
            return;
        }

        IUnitOfWork db = App.Host.Services.GetRequiredService<IUnitOfWork>();
        IDuplicateDetector detector = App.Host.Services.GetRequiredService<IDuplicateDetector>();
        int created = 0, skipped = 0, failed = 0;

        foreach (BulkProxyEntry entry in parse.Entries.Where(x => x.IsValid))
        {
            try
            {
                Proxy proxy = Proxy.Create(entry.Name, entry.Type, entry.Host, entry.Port,
                    entry.Username != null || entry.Password != null ? ProxyAuthenticationMethod.Basic : ProxyAuthenticationMethod.None,
                    entry.Username, entry.Password);
                await detector.ThrowIfDuplicateAsync(proxy);
                await db.Proxies.AddAsync(proxy);
                if (!string.IsNullOrEmpty(entry.Password))
                {
                    try
                    {
                        Core.Application.Abstractions.Security.IMultiBackendSecureStorageService storage =
                            App.Host.Services.GetRequiredService<Core.Application.Abstractions.Security.IMultiBackendSecureStorageService>();
                        AppSettings settings = await db.LoadOrCreateSettingsAsync().ConfigureAwait(false);
                        using ProtectedString ps = ProtectedString.FromPlaintext(entry.Password);
                        (string storageRef, SecureStorageBackend actualBackend) = await storage.StoreDefaultWithBackendAsync(
                            "Proxy", proxy.Id, "password", ps, settings.DefaultStorageBackend).ConfigureAwait(false);
                        proxy.AttachStorageReference(storageRef, actualBackend);
                        await db.Proxies.UpdateAsync(proxy);
                    }
                    catch
                    {
                        // Best effort — the proxy row is already saved.
                    }
                }
                created++;
            }
            catch (DuplicateEntityException)
            {
                skipped++;
            }
            catch
            {
                failed++;
            }
        }

        await RefreshListAsync(ct: CancellationToken.None).ConfigureAwait(true);
        await ShowInfoAsync($"Imported {created} proxies · skipped {skipped} duplicates · failed {failed}"
            + (parse.InvalidCount > 0 ? $"\n{parse.InvalidCount} invalid lines were ignored." : string.Empty));
    }

    /// <summary>Tests every enabled proxy in sequence and refreshes the list.</summary>
    private async void OnHealthCheckAll(object sender, RoutedEventArgs e)
    {
        ProxiesBusyRing.Visibility = Visibility.Visible;
        try
        {
            Infrastructure.Testing.TestRunner runner = App.Host.Services.GetRequiredService<Infrastructure.Testing.TestRunner>();
            Infrastructure.Testing.BulkTestSummary summary = await runner.TestAllProxiesAsync(null, CancellationToken.None);
            await RefreshListAsync(ct: CancellationToken.None).ConfigureAwait(true);
            await ShowInfoAsync($"Test complete — {summary.Total} tested: ✓ {summary.Working}  ✕ {summary.Failed}  ⚠ {summary.Warning}");
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Proxy health check failed.");
            try { await ShowErrorAsync(ex.Message); } catch { }
        }
        finally
        {
            ProxiesBusyRing.Visibility = Visibility.Collapsed;
        }
    }

    private async Task ShowInfoAsync(string message)
    {
        ContentDialog dlg = new() { Title = "Done", Content = message, CloseButtonText = "OK", XamlRoot = XamlRoot };
        await dlg.ShowAsync();
    }

    private async Task ShowErrorAsync(string message)
    {
        ContentDialog dlg = new() { Title = "Error", Content = message, CloseButtonText = "OK", XamlRoot = XamlRoot };
        await dlg.ShowAsync();
    }
}
