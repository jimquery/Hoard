using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hoard.Core.Categorization;
using Hoard.Core.Configuration;
using Hoard.Core.Data;

namespace Hoard.Desktop.ViewModels;

/// <summary>A bank or account type that can be ticked in the window's filters.</summary>
public sealed partial class AiFilterOption(long id, string name, bool isChecked) : ObservableObject
{
    public long Id { get; } = id;
    public string Name { get; } = name;
    [ObservableProperty] private bool _isChecked = isChecked;
}

/// <summary>One merchant's suggestion in the review list.</summary>
public sealed partial class AiSuggestionItem : ObservableObject
{
    public AiSuggestionItem(AiSuggestion s, CategoryOption? category)
    {
        Suggestion = s;
        _category = category;
        _accept = category is not null && s.Confidence == AiConfidence.High;
        _makeRule = s.Always && CanMakeRule;
    }

    public AiSuggestion Suggestion { get; }
    public string Merchant => Suggestion.Group.Key;
    public string Examples => string.Join("  ·  ", Suggestion.Group.Examples);
    public int Count => Suggestion.Group.Count;
    public decimal Total => Suggestion.Group.Total;
    public string Confidence => Suggestion.CategoryId is null ? "no fit" : Suggestion.Confidence.ToString().ToLowerInvariant();
    public string Reason => Suggestion.Reason;
    public bool CanMakeRule => AiCategorizer.CanMakeRule(Suggestion.Group.Key);
    public string RuleTip => CanMakeRule
        ? $"Make a rule: every transaction containing \"{Merchant}\" goes to this category from now on (no AI needed next time)."
        : "The merchant name is too short to be a safe rule; only these transactions are categorized.";

    [ObservableProperty] private bool _accept;
    [ObservableProperty] private bool _makeRule;
    [ObservableProperty] private CategoryOption? _category;

    partial void OnCategoryChanged(CategoryOption? value)
    {
        if (value is null) Accept = false;
        else if (!Accept) Accept = true; // picking a category by hand means "use it"
    }
}

/// <summary>
/// Transactions › Categorize with AI: shows how many uncategorized transactions (and merchants) there are and what a
/// run should cost, asks Claude, then lists one suggestion per merchant for review. Accepted suggestions become
/// rules (or one-off categories). After the first review it offers to apply high-confidence suggestions after every
/// sync.
/// </summary>
public sealed partial class AiCategorizeViewModel : ObservableObject
{
    private readonly AiCategorizer _ai;
    private readonly ICategoryRepository _categories;
    private readonly IAccountRepository _accounts;
    private readonly IInstitutionRepository _institutions;
    private readonly HoardSettings _settings;
    private IReadOnlyList<MerchantGroup> _groups = [];
    private CancellationTokenSource? _cts;
    private int _categoryCount;
    private int _recount;
    private bool _loaded;

    public AiCategorizeViewModel(AiCategorizer ai, ICategoryRepository categories, IAccountRepository accounts, IInstitutionRepository institutions, HoardSettings settings)
    {
        _ai = ai;
        _categories = categories;
        _accounts = accounts;
        _institutions = institutions;
        _settings = settings;
        _autoAfterSync = settings.Categorization.AiAfterSync;
        _purchasesOnly = settings.Categorization.AiPurchasesOnly;
    }

    public ObservableCollection<AiSuggestionItem> Items { get; } = new();
    /// <summary>Banks with at least one account.</summary>
    public ObservableCollection<AiFilterOption> Banks { get; } = new();
    public ObservableCollection<AiFilterOption> AccountTypes { get; } = new();
    [ObservableProperty] private bool _purchasesOnly;

    partial void OnPurchasesOnlyChanged(bool value) => _ = RecountAsync();
    public ObservableCollection<CategoryOption> CategoryOptions { get; } = new();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsIntro), nameof(IsRunning), nameof(IsReview), nameof(IsDone))] private Stage _step = Stage.Intro;
    [ObservableProperty] private string? _notReadyReason;
    [ObservableProperty] private string _summary = "Counting uncategorized transactions…";
    [ObservableProperty] private string _estimate = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _reviewSummary = "";
    [ObservableProperty] private bool _autoAfterSync;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(StartCommand))] private bool _canStart;

    public enum Stage { Intro, Running, Review, Done }
    public bool IsIntro => Step == Stage.Intro;
    public bool IsRunning => Step == Stage.Running;
    public bool IsReview => Step == Stage.Review;
    public bool IsDone => Step == Stage.Done;
    public bool HasNotReadyReason => NotReadyReason is not null;
    /// <summary>The automatic option is offered once the user has reviewed suggestions at least once (or during the first review).</summary>
    public bool ShowAutoOnIntro => _settings.Categorization.AiReviewedOnce;

    /// <summary>True when categories changed, so the Transactions page reloads.</summary>
    public bool Changed { get; private set; }

    partial void OnNotReadyReasonChanged(string? value) => OnPropertyChanged(nameof(HasNotReadyReason));

    public async Task LoadAsync()
    {
        try
        {
            NotReadyReason = await _ai.NotReadyReasonAsync();
            var cats = await _categories.ListCategoriesAsync(includeHidden: false);
            _categoryCount = cats.Count;
            CategoryOptions.Clear();
            foreach (var o in CategoryOption.Flatten(cats)) CategoryOptions.Add(o);

            // Filters: every bank that has an account, every account type in use, ticked from the saved scope.
            var scope = await _ai.ResolveScopeAsync(_settings.Categorization);
            var accounts = await _accounts.ListSummariesAsync(includeHidden: true);
            var names = (await _institutions.ListAsync()).ToDictionary(i => i.Id, i => i.Name);
            Banks.Clear();
            foreach (var id in accounts.Select(a => a.InstitutionId).Distinct().OrderBy(id => names.GetValueOrDefault(id, "")))
                Banks.Add(Watch(new AiFilterOption(id, names.GetValueOrDefault(id, "Bank " + id), scope.InstitutionIds is null || scope.InstitutionIds.Contains(id))));
            AccountTypes.Clear();
            var used = accounts.Select(a => a.CategoryId ?? 0).ToHashSet();
            foreach (var t in await _accounts.ListCategoriesAsync())
                if (used.Contains(t.Id)) AccountTypes.Add(Watch(new AiFilterOption(t.Id, t.Name, scope.AccountTypeIds!.Contains(t.Id))));
            if (used.Contains(0)) AccountTypes.Add(Watch(new AiFilterOption(0, "No type", scope.AccountTypeIds!.Contains(0))));
            _loaded = true;
            await RecountAsync();
        }
        catch (Exception ex)
        {
            Summary = "Could not read the transactions: " + ex.Message;
            CanStart = false;
        }
    }

    private AiFilterOption Watch(AiFilterOption o)
    {
        o.PropertyChanged += (_, _) => _ = RecountAsync();
        return o;
    }

    /// <summary>The scope the ticked filters describe. Every bank ticked means "every bank", so banks added later are included.</summary>
    private AiScope CurrentScope() => new(
        Banks.All(b => b.IsChecked) ? null : Banks.Where(b => b.IsChecked).Select(b => b.Id).ToList(),
        AccountTypes.Where(t => t.IsChecked).Select(t => t.Id).ToList(),
        PurchasesOnly);

    /// <summary>Re-counts what the filters cover; a newer recount (another tick) wins over a slower older one.</summary>
    private async Task RecountAsync()
    {
        if (!_loaded || Step != Stage.Intro) return;
        var mine = ++_recount;
        Summary = "Counting uncategorized transactions…";
        CanStart = false;
        try
        {
            var groups = await _ai.GroupUncategorizedAsync(null, CurrentScope());
            if (mine != _recount) return;
            _groups = groups;
            if (groups.Count == 0)
            {
                Summary = "No uncategorized transactions match these filters.";
                Estimate = "";
                return;
            }
            Summary = $"{groups.Sum(g => g.Count):N0} uncategorized transaction(s) from {groups.Count:N0} merchant(s) match. Claude is asked once per merchant, {AiCategorizer.BatchSize} merchants at a time.";
            var (inTok, outTok) = AiCategorizer.EstimateTokens(groups, _categoryCount);
            var dollars = (inTok * AdvisorViewModel.InputPrice + outTok * AdvisorViewModel.OutputPrice) / 1_000_000m;
            Estimate = $"Estimated cost: about {Money(dollars)} with {_ai.Model}, billed to your Anthropic account.";
            CanStart = NotReadyReason is null;
        }
        catch (Exception ex)
        {
            if (mine == _recount) Summary = "Could not read the transactions: " + ex.Message;
        }
    }

    /// <summary>Remembers the filters; automatic categorization after sync uses the same ones.</summary>
    private void SaveScope()
    {
        var scope = CurrentScope();
        _settings.Categorization.AiInstitutionIds = scope.InstitutionIds?.ToList();
        _settings.Categorization.AiAccountTypeIds = scope.AccountTypeIds!.ToList();
        _settings.Categorization.AiPurchasesOnly = PurchasesOnly;
    }

    private static string Money(decimal d) => d < 0.01m ? "under 1¢" : d < 1m ? $"{Math.Ceiling(d * 100)}¢" : d.ToString("C2");

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        SaveScope();
        SettingsStore.Save(_settings);
        Step = Stage.Running;
        Status = "";
        _cts = new CancellationTokenSource();
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            Progress = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
            ProgressText = $"Asked about {p.Done:N0} of {p.Total:N0} merchants…";
        });
        try
        {
            var plan = await _ai.SuggestAsync(_groups, progress, _cts.Token);
            var byId = CategoryOptions.ToDictionary(o => o.Id);
            Items.Clear();
            foreach (var s in plan.Suggestions.OrderByDescending(s => s.CategoryId is not null).ThenByDescending(s => s.Confidence).ThenByDescending(s => s.Group.Count))
                Items.Add(new AiSuggestionItem(s, s.CategoryId is { } id ? byId.GetValueOrDefault(id) : null));
            var u = plan.Usage;
            var cost = (u.InputTokens * AdvisorViewModel.InputPrice + u.OutputTokens * AdvisorViewModel.OutputPrice
                      + u.CacheReadTokens * AdvisorViewModel.CacheReadPrice + u.CacheWriteTokens * AdvisorViewModel.CacheWritePrice) / 1_000_000m;
            var high = Items.Count(i => i.Accept);
            var noFit = Items.Count(i => i.Category is null);
            ReviewSummary = $"{Items.Count:N0} merchant(s): {high:N0} high-confidence suggestion(s) are ticked; {noFit:N0} had no good fit. "
                          + $"Change any category, untick what you don't want, then Apply. This run cost about {Money(cost)}.";
            if (!_settings.Categorization.AiReviewedOnce) AutoAfterSync = true; // the offer, made once: the user can untick it
            Step = Stage.Review;
        }
        catch (OperationCanceledException)
        {
            Step = Stage.Intro;
            Status = "Stopped. Nothing was changed.";
        }
        catch (Exception ex)
        {
            Step = Stage.Intro;
            Status = ex.Message;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void SelectHighConfidence()
    {
        foreach (var i in Items) i.Accept = i.Category is not null && i.Suggestion.Confidence == AiConfidence.High;
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var i in Items) i.Accept = i.Category is not null;
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var i in Items) i.Accept = false;
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        var accepted = Items.Where(i => i.Accept && i.Category is { Id: > 0 })
            .Select(i => new AiAcceptance(i.Suggestion.Group, i.Category!.Id, i.MakeRule && i.CanMakeRule)).ToList();
        try
        {
            var result = await _ai.ApplyAsync(accepted);
            SaveAutoChoice(reviewed: true);
            Changed = result.TransactionsCategorized > 0;
            Status = $"Categorized {result.TransactionsCategorized:N0} transaction(s) and created {result.RulesCreated:N0} rule(s)."
                   + (AutoAfterSync ? " New merchants' high-confidence suggestions will be applied after each sync." : "");
            Step = Stage.Done;
        }
        catch (Exception ex)
        {
            Status = "Could not apply the suggestions: " + ex.Message;
        }
    }

    /// <summary>Saves the after-sync choice (from the intro, without a run, too).</summary>
    [RelayCommand]
    private void SaveAuto()
    {
        SaveAutoChoice(reviewed: false);
        Status = AutoAfterSync ? "High-confidence suggestions will be applied after each sync." : "Suggestions will no longer be applied after syncs.";
    }

    private void SaveAutoChoice(bool reviewed)
    {
        SaveScope();
        _settings.Categorization.AiAfterSync = AutoAfterSync;
        if (reviewed) _settings.Categorization.AiReviewedOnce = true;
        SettingsStore.Save(_settings);
    }
}
