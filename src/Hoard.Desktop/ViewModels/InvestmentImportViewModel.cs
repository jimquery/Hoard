using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Hoard.Core.Investments;

namespace Hoard.Desktop.ViewModels;

public sealed record InvestmentAccountOption(long Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Import a brokerage positions or activity export into one investment account.</summary>
public sealed partial class InvestmentImportViewModel : ObservableObject
{
    private readonly PortfolioService _portfolio;
    private readonly InvestmentImportService _import;
    private InvestmentFileParse? _parsed;

    public InvestmentImportViewModel(PortfolioService portfolio, InvestmentImportService import)
    {
        _portfolio = portfolio;
        _import = import;
    }

    public ObservableCollection<InvestmentAccountOption> Accounts { get; } = new();
    [ObservableProperty] private InvestmentAccountOption? _account;
    [ObservableProperty] private string _fileName = "";
    [ObservableProperty] private string _summary = "Choose a CSV file exported from your brokerage: positions (holdings) or activity (transactions).";
    [ObservableProperty] private string _problems = "";
    [ObservableProperty] private bool _canImport;
    [ObservableProperty] private string _status = "";

    public async Task LoadAsync()
    {
        Accounts.Clear();
        var data = await _portfolio.LoadAsync();
        foreach (var a in data.Accounts.OrderBy(a => a.Institution).ThenBy(a => a.Name)) Accounts.Add(new InvestmentAccountOption(a.Id, $"{a.Name} ({a.Institution})"));
        Account = Accounts.FirstOrDefault();
        if (Accounts.Count == 0) Status = "There are no investment accounts yet. Add a manual account first, or give an account the Investment or Retirement type.";
    }

    public void LoadFile(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            _parsed = InvestmentCsvParser.Parse(reader);
            FileName = Path.GetFileName(path);
            Summary = _parsed.Kind switch
            {
                InvestmentFileKind.Holdings => $"Positions file: {_parsed.Holdings.Count} holding(s), {_parsed.Holdings.Sum(h => h.Value ?? 0):C0} in total. Importing replaces the account's holdings with these.",
                InvestmentFileKind.Transactions => $"Activity file: {_parsed.Transactions.Count} transaction(s) from {_parsed.Transactions.Min(t => t.Date):d} to {_parsed.Transactions.Max(t => t.Date):d}. Transactions already in Hoard are skipped.",
                _ => "This file was not recognized.",
            };
            if (_parsed.Kind == InvestmentFileKind.Transactions && _parsed.Transactions.Count == 0) Summary = "No transactions could be read from this file.";
            Problems = _parsed.Problems.Count == 0 ? "" : string.Join("\n", _parsed.Problems.Take(12)) + (_parsed.Problems.Count > 12 ? $"\n…and {_parsed.Problems.Count - 12} more." : "");
            CanImport = _parsed.Kind != InvestmentFileKind.Unknown && (_parsed.Holdings.Count > 0 || _parsed.Transactions.Count > 0);
        }
        catch (Exception ex)
        {
            Summary = "The file could not be read: " + ex.Message;
            CanImport = false;
        }
    }

    public async Task<bool> ImportAsync()
    {
        if (_parsed is null || Account is null) { Status = "Choose a file and an account."; return false; }
        try
        {
            var r = await _import.ImportAsync(Account.Id, _parsed);
            Status = r.Holdings > 0 ? $"Imported {r.Holdings} holding(s)." : $"Imported {r.TransactionsAdded} transaction(s); {r.TransactionsAlreadyThere} were already there.";
            return true;
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            Services.ErrorLog.Write(ex, "Investment import");
            return false;
        }
    }
}
