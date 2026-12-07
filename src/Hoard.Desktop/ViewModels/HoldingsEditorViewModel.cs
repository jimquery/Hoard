using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Investments;

namespace Hoard.Desktop.ViewModels;

public sealed partial class HoldingRowItem : ObservableObject
{
    [ObservableProperty] private string? _ticker;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private decimal _quantity;
    [ObservableProperty] private decimal? _price;
    [ObservableProperty] private decimal? _value;
    [ObservableProperty] private decimal? _costBasis;
}

public sealed record SubtypeOption(string Key, string Label)
{
    public override string ToString() => Label;
}

public sealed record OwnerOption(long? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record ManualAccountOption(long Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The manual investment account dialog: a new account (name, kind, owner) or an existing manual one, and its holdings
/// as an editable table. Saving replaces the holdings; prices come from the table or, when left empty, from the price
/// history.
/// </summary>
public sealed partial class HoldingsEditorViewModel : ObservableObject
{
    private readonly ManualInvestmentService _manual;
    private readonly IInvestmentRepository _repo;
    private readonly IAccountRepository _accounts;
    private readonly IInstitutionRepository _institutions;
    private readonly IHouseholdRepository _household;

    public HoldingsEditorViewModel(ManualInvestmentService manual, IInvestmentRepository repo, IAccountRepository accounts, IInstitutionRepository institutions, IHouseholdRepository household)
    {
        _manual = manual;
        _repo = repo;
        _accounts = accounts;
        _institutions = institutions;
        _household = household;
    }

    public static IReadOnlyList<SubtypeOption> Subtypes { get; } =
    [
        new("401k", "401(k)"), new("403b", "403(b)"), new("457b", "457(b)"), new("ira", "Traditional IRA"), new("roth", "Roth IRA"),
        new("roth 401k", "Roth 401(k)"), new("hsa", "HSA"), new("529", "529 college savings"), new("brokerage", "Taxable brokerage"),
        new("pension", "Pension"), new("other", "Other"),
    ];

    public ObservableCollection<HoldingRowItem> Rows { get; } = new();
    public ObservableCollection<ManualAccountOption> ManualAccounts { get; } = new();
    public ObservableCollection<OwnerOption> Owners { get; } = new();

    [ObservableProperty] private bool _isNew;
    [ObservableProperty] private string _accountName = "";
    [ObservableProperty] private SubtypeOption _subtype = Subtypes[0];
    [ObservableProperty] private OwnerOption? _owner;
    [ObservableProperty] private ManualAccountOption? _selectedAccount;
    [ObservableProperty] private string _status = "";

    public string Title => IsNew ? "Add a manual investment account" : "Edit manual holdings";
    public bool IsEditing => !IsNew;
    partial void OnIsNewChanged(bool value) { OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(IsEditing)); }

    public async Task StartNewAccountAsync()
    {
        IsNew = true;
        await LoadOwnersAsync();
        Rows.Clear();
        Rows.Add(new HoldingRowItem());
    }

    public async Task StartEditAsync()
    {
        IsNew = false;
        ManualAccounts.Clear();
        var manual = (await _institutions.ListAsync()).FirstOrDefault(i => i.Provider == ProviderKind.Manual);
        if (manual is not null)
            foreach (var a in await _accounts.ListByInstitutionAsync(manual.Id)) ManualAccounts.Add(new ManualAccountOption(a.Id, a.EffectiveName));
        Status = ManualAccounts.Count == 0 ? "There are no manual investment accounts yet. Use Manual account to add one." : "";
        SelectedAccount = ManualAccounts.FirstOrDefault();
    }

    partial void OnSelectedAccountChanged(ManualAccountOption? value) => _ = LoadHoldingsAsync(value);

    private async Task LoadHoldingsAsync(ManualAccountOption? account)
    {
        Rows.Clear();
        if (account is null) return;
        var securities = (await _repo.ListSecuritiesAsync()).ToDictionary(s => s.Id);
        foreach (var h in (await _repo.ListHoldingsAsync()).Where(h => h.AccountId == account.Id))
        {
            var s = securities.GetValueOrDefault(h.SecurityId);
            Rows.Add(new HoldingRowItem { Ticker = s?.Ticker, Name = s?.Name ?? "", Quantity = h.Quantity, Price = h.Price, Value = h.Value, CostBasis = h.CostBasis });
        }
        if (Rows.Count == 0) Rows.Add(new HoldingRowItem());
    }

    private async Task LoadOwnersAsync()
    {
        Owners.Clear();
        Owners.Add(new OwnerOption(null, "Unassigned"));
        foreach (var m in await _household.ListAsync()) Owners.Add(new OwnerOption(m.Id, m.Name));
        Owner = Owners[0];
    }

    [RelayCommand] private void AddRow() => Rows.Add(new HoldingRowItem());

    [RelayCommand]
    private void RemoveRow(HoldingRowItem? row)
    {
        if (row is not null) Rows.Remove(row);
    }

    /// <summary>Saves; returns false (with a message) when something is missing.</summary>
    public async Task<bool> SaveAsync()
    {
        try
        {
            var entries = Rows.Where(r => !string.IsNullOrWhiteSpace(r.Ticker) || !string.IsNullOrWhiteSpace(r.Name))
                .Select(r => new HoldingEntry(string.IsNullOrWhiteSpace(r.Ticker) ? null : r.Ticker.Trim(), string.IsNullOrWhiteSpace(r.Name) ? r.Ticker!.Trim() : r.Name.Trim(),
                    r.Quantity, r.Price, r.Value, r.CostBasis,
                    string.Equals(r.Name?.Trim(), "cash", StringComparison.OrdinalIgnoreCase) || string.Equals(r.Ticker?.Trim(), "cash", StringComparison.OrdinalIgnoreCase) ? "cash" : null))
                .ToList();
            if (entries.Any(e => e.Quantity == 0 && e.Value is null))
            {
                Status = "Give each holding a quantity (or, for cash, a value).";
                return false;
            }
            long accountId;
            if (IsNew)
            {
                if (string.IsNullOrWhiteSpace(AccountName)) { Status = "Enter a name for the account."; return false; }
                accountId = await _manual.AddAccountAsync(AccountName, Subtype.Key, Owner?.Id);
            }
            else
            {
                if (SelectedAccount is null) { Status = "Choose an account."; return false; }
                accountId = SelectedAccount.Id;
            }
            await _manual.SetHoldingsAsync(accountId, entries, InvestmentSource.Manual);
            return true;
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            Services.ErrorLog.Write(ex, "Manual holdings");
            return false;
        }
    }
}
