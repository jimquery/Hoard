using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Investments;
using Hoard.Core.Sync;

namespace Hoard.Desktop.ViewModels;

/// <summary>One Plaid institution's investment-data status in Settings › Investments.</summary>
public sealed partial class InvestmentInstitutionItem : ObservableObject
{
    public InvestmentInstitutionItem(Institution inst) => Update(inst);

    public long Id { get; private set; }
    public string Name { get; private set; } = "";
    [ObservableProperty] private InvestmentsStatus _status;
    [ObservableProperty] private string _detail = "";

    public bool CanAdd => Status is InvestmentsStatus.Off or InvestmentsStatus.NeedsConsent;
    public bool CanTurnOff => Status is InvestmentsStatus.On;
    public bool CanRetry => Status is InvestmentsStatus.NotAvailable;
    public string StatusText => Status switch
    {
        InvestmentsStatus.On => "On",
        InvestmentsStatus.NeedsConsent => "Needs your permission",
        InvestmentsStatus.NotAvailable => "Not available",
        _ => "Off",
    };

    partial void OnStatusChanged(InvestmentsStatus value)
    {
        OnPropertyChanged(nameof(CanAdd)); OnPropertyChanged(nameof(CanTurnOff)); OnPropertyChanged(nameof(CanRetry)); OnPropertyChanged(nameof(StatusText));
    }

    public void Update(Institution inst)
    {
        Id = inst.Id;
        Name = inst.Name;
        Status = inst.InvestmentsStatus;
        Detail = inst.InvestmentsStatus switch
        {
            InvestmentsStatus.On => inst.InvestmentsSyncedAtUtc is { } t ? $"Holdings and 24 months of activity · last downloaded {t.ToLocalTime():MMM d, h:mm tt}" : "Downloads with the next sync",
            InvestmentsStatus.NeedsConsent => "This connection was made before Hoard 5. Plaid needs you to allow investment data once.",
            InvestmentsStatus.NotAvailable => inst.InvestmentsError ?? "This institution does not share investment data through Plaid.",
            _ => "Holdings, prices and investment transactions are not downloaded.",
        };
    }
}

/// <summary>
/// Settings › Investments: per Plaid institution, whether investment data is downloaded (and the button that asks the
/// user's permission in Plaid Link update mode); the price-history download; the drift alert threshold; the weekly
/// email section.
/// </summary>
public sealed partial class InvestmentSettingsViewModel : ObservableObject
{
    private readonly HoardSettings _settings;
    private readonly IInstitutionRepository _institutions;

    public InvestmentSettingsViewModel(HoardSettings settings, IInstitutionRepository institutions, InstitutionService institutionService, SyncService sync, PriceHistoryService prices)
    {
        _settings = settings;
        _institutions = institutions;
        InstitutionService = institutionService;
        Sync = sync;
        Prices = prices;
        _priceHistoryEnabled = settings.Investments.PriceHistoryEnabled;
        _driftThreshold = settings.Investments.DriftAlertThreshold;
        _includeInWeeklyEmail = settings.Investments.IncludeInWeeklyEmail;
    }

    public InstitutionService InstitutionService { get; }
    public SyncService Sync { get; }
    public PriceHistoryService Prices { get; }
    public ObservableCollection<InvestmentInstitutionItem> Institutions { get; } = new();
    public bool HasInstitutions => Institutions.Count > 0;

    [ObservableProperty] private bool _priceHistoryEnabled;
    [ObservableProperty] private decimal _driftThreshold;
    [ObservableProperty] private bool _includeInWeeklyEmail;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isBusy;

    public string PriceProviderText => $"Daily closing prices come from {Prices.ProviderName} (no account or key). Only ticker symbols such as VTI are sent, never amounts or account details.";

    /// <summary>Raised when investment data changed (a first download), so pages refresh.</summary>
    public event Action? DataChanged;
    public void NotifyDataChanged() => DataChanged?.Invoke();

    public async Task LoadAsync()
    {
        Institutions.Clear();
        foreach (var inst in (await _institutions.ListAsync()).Where(i => i.Provider == ProviderKind.Plaid).OrderBy(i => i.Name))
            Institutions.Add(new InvestmentInstitutionItem(inst));
        OnPropertyChanged(nameof(HasInstitutions));
    }

    public async Task RefreshItemAsync(InvestmentInstitutionItem item)
    {
        if (await _institutions.GetAsync(item.Id) is { } inst) item.Update(inst);
    }

    [RelayCommand]
    private void Save()
    {
        _settings.Investments.PriceHistoryEnabled = PriceHistoryEnabled;
        _settings.Investments.DriftAlertThreshold = Math.Clamp(DriftThreshold, 1, 50);
        _settings.Investments.IncludeInWeeklyEmail = IncludeInWeeklyEmail;
        DriftThreshold = _settings.Investments.DriftAlertThreshold;
        SettingsStore.Save(_settings);
        Status = "Saved.";
    }

    [RelayCommand]
    private async Task TurnOffAsync(InvestmentInstitutionItem? item)
    {
        if (item is null) return;
        await InstitutionService.DisableInvestmentsAsync(item.Id);
        await RefreshItemAsync(item);
    }

    [RelayCommand]
    private async Task RetryAsync(InvestmentInstitutionItem? item)
    {
        if (item is null) return;
        IsBusy = true;
        try
        {
            await InstitutionService.EnableInvestmentsAsync(item.Id);
            var r = await Sync.SyncInstitutionAsync(item.Id);
            Status = r.Error is null ? "Investment data downloaded." : r.Error;
            await RefreshItemAsync(item);
            DataChanged?.Invoke();
        }
        catch (Exception ex) { Status = ex.Message; }
        finally { IsBusy = false; }
    }
}
