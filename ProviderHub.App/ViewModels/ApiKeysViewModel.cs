using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.App.ViewModels;

public partial class ApiKeyRowViewModel : ObservableObject
{
    public required ApiKey Key { get; init; }
    public Guid ProviderId => Key.ProviderId;
    public string Label => Key.Label;
    public string Status => Key.Status.ToString();
    public DateTimeOffset? LastTestedAt => Key.LastTestedAt;

    /// <summary>Badge text: Not Tested · Active · Fail · provider status.</summary>
    public string TestBadgeText => Key.LastTestStatus switch
    {
        null => "Not Tested",
        TestStatus.Success => "Active",
        TestStatus.Failed or TestStatus.TimedOut => "Fail",
        TestStatus.Warning => "Warning",
        TestStatus.Skipped => "Skipped",
        _ => Key.LastTestStatus.ToString() ?? "Not Tested"
    };

    /// <summary>Badge color hex: gray · green · red · amber.</summary>
    public string TestBadgeColor => Key.LastTestStatus switch
    {
        null or TestStatus.Skipped => "#9E9E9E",
        TestStatus.Success => "#108510",
        TestStatus.Failed or TestStatus.TimedOut => "#C42B1C",
        _ => "#8A7511"
    };

    /// <summary>Ping next to the badge: "128 ms" when tested, empty otherwise.</summary>
    public string TestLatencyText => Key.LastLatency.HasValue ? $"{Key.LastLatency.Value.Value} ms" : string.Empty;

    /// <summary>Failure cause under the row (smaller red text). Hidden on success/untested.</summary>
    public string? TestErrorText => Key.LastTestStatus is TestStatus.Failed or TestStatus.TimedOut or TestStatus.Warning
        ? Key.LastTestError
        : null;

    public bool HasTestError => !string.IsNullOrEmpty(TestErrorText);

    [ObservableProperty] private string maskedSecret = "••••••••••••";
    [ObservableProperty] private bool isRevealed;
    [ObservableProperty] private bool isTesting;

    private bool _isSelected;

    /// <summary>
    /// Selection flag that notifies the owner list via <see cref="SelectionChanged"/>.
    /// TwoWay x:Bind writes through this setter, so the toggle label stays correct
    /// no matter how the box was flipped (tap, keyboard, Select All).
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised whenever <see cref="IsSelected"/> changes on this row.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Refreshes the computed badge/latency/error bindings after an in-place test update.</summary>
    public void RefreshTestDisplay()
    {
        OnPropertyChanged(nameof(TestBadgeText));
        OnPropertyChanged(nameof(TestBadgeColor));
        OnPropertyChanged(nameof(TestLatencyText));
        OnPropertyChanged(nameof(TestErrorText));
        OnPropertyChanged(nameof(HasTestError));
    }
}

public partial class ApiKeysViewModel : ObservableObject
{
    private readonly IServiceProvider _services;

    public ObservableCollection<ApiKeyRowViewModel> Rows { get; } = new();

    [ObservableProperty] private string searchTerm = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusMessage = string.Empty;

    public ApiKeysViewModel(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    [RelayCommand]
    public async Task LoadAsync(CancellationToken ct)
    {
        IsBusy = true;
        try
        {
            IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
            PagedResult<ApiKey> page = await db.ApiKeys.GetPagedByProviderAsync(ProviderId, 1, 500, searchTerm: SearchTerm, ct: ct).ConfigureAwait(false);
            List<ApiKeyRowViewModel> snapshot = page.Items.Select(key => new ApiKeyRowViewModel { Key = key }).ToList();
            await App.RunOnUIThreadAsync(() =>
            {
                Rows.Clear();
                foreach (ApiKeyRowViewModel row in snapshot)
                    Rows.Add(row);
            }).AsTask();
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Guid ProviderId { get; set; }

    [RelayCommand]
    private async Task SearchAsync() => await LoadAsync(CancellationToken.None);

    public async Task CopyKeyAsync(ApiKeyRowViewModel row, CancellationToken ct)
    {
        ISecretResolver secrets = _services.GetRequiredService<ISecretResolver>();
        string? plain = await secrets.RevealApiKeySecretAsync(row.Key, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(plain))
        {
            StatusMessage = "No stored secret found.";
            return;
        }
        await ProvidersViewModel.CopyToClipboardAsync(plain);
        StatusMessage = "Key copied to clipboard.";
    }

    public async Task RevealKeyAsync(ApiKeyRowViewModel row, CancellationToken ct)
    {
        if (row.IsRevealed)
        {
            row.IsRevealed = false;
            row.MaskedSecret = "••••••••••••";
            return;
        }
        ISecretResolver secrets = _services.GetRequiredService<ISecretResolver>();
        string? plain = await secrets.RevealApiKeySecretAsync(row.Key, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(plain))
        {
            StatusMessage = "No stored secret found.";
            return;
        }
        row.MaskedSecret = Mask(plain);
        row.IsRevealed = true;
    }

    private static string Mask(string plain)
    {
        if (plain.Length <= 8) return new string('•', plain.Length);
        return plain[..4] + new string('•', Math.Min(12, plain.Length - 8)) + plain[^4..];
    }

    public async Task DeleteAsync(ApiKeyRowViewModel row, CancellationToken ct)
    {
        IUnitOfWork db = _services.GetRequiredService<IUnitOfWork>();
        await db.ApiKeys.DeleteAsync(row.Key.Id, ct).ConfigureAwait(false);
        Rows.Remove(row);
    }
}
