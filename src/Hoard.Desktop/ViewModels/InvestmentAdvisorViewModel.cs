using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hoard.Core.Advisor;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;

namespace Hoard.Desktop.ViewModels;

public sealed partial class GoalOption : ObservableObject
{
    public GoalOption(string label) => Label = label;
    public string Label { get; }
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class RiskQuestionItem : ObservableObject
{
    public RiskQuestionItem(RiskQuestion q) { Question = q; }
    public RiskQuestion Question { get; }
    public string Text => Question.Text;
    public IReadOnlyList<string> Answers => Question.Answers;
    /// <summary>0-based index of the chosen answer; -1 when unanswered.</summary>
    [ObservableProperty] private int _selectedIndex = -1;
}

/// <summary>
/// The Investment advisor wizard: goals and ages, the risk questionnaire, preferences (specific funds, the employer
/// plan's fund menu), then the AI advisor writes a plan from the real portfolio. The plan is saved and its target
/// allocation can be applied with one click; follow-up questions continue the same conversation.
/// </summary>
public sealed partial class InvestmentAdvisorViewModel : ObservableObject
{
    public const int GoalsStep = 0, RiskStep = 1, PreferencesStep = 2, PlanStep = 3;

    private readonly AdvisorService _advisor;
    private readonly IInvestmentRepository _repo;
    private readonly IHouseholdRepository _household;
    private readonly HoardSettings _settings;
    private AdvisorAgent? _agent;
    private CancellationTokenSource? _cts;
    private InvestmentPlanResult? _plan;
    private long? _planId;
    private decimal _dollars;

    public InvestmentAdvisorViewModel(AdvisorService advisor, IInvestmentRepository repo, IHouseholdRepository household, HoardSettings settings)
    {
        _advisor = advisor;
        _repo = repo;
        _household = household;
        _settings = settings;
        foreach (var g in new[] { "Retirement", "Grow wealth long term", "College savings", "A house down payment", "Generate income", "Preserve what I have" })
            Goals.Add(new GoalOption(g) { IsSelected = g == "Retirement" });
        foreach (var q in RiskQuestionnaire.Questions) RiskQuestions.Add(new RiskQuestionItem(q));
        _retirementAge = settings.Investments.RetirementAge ?? 65;
        _monthlyContribution = settings.Investments.MonthlyContribution;
        _annualSpending = settings.Investments.AnnualSpendingInRetirement;
    }

    public ObservableCollection<GoalOption> Goals { get; } = new();
    public ObservableCollection<RiskQuestionItem> RiskQuestions { get; } = new();
    public ObservableCollection<string> Steps { get; } = new();

    [ObservableProperty] private int _step;
    [ObservableProperty] private string? _goalNotes;
    [ObservableProperty] private int? _age;
    [ObservableProperty] private int? _retirementAge;
    [ObservableProperty] private decimal? _monthlyContribution;
    [ObservableProperty] private decimal? _annualSpending;
    [ObservableProperty] private bool _suggestSpecificFunds = true;
    [ObservableProperty] private bool _useFundsAlreadyHeld = true;
    [ObservableProperty] private bool _preferIndexFunds = true;
    [ObservableProperty] private bool _esg;
    [ObservableProperty] private string? _planFundMenu;
    [ObservableProperty] private string? _otherNotes;
    [ObservableProperty] private bool _isThinking;
    [ObservableProperty] private string _planMarkdown = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _followUp = "";
    [ObservableProperty] private bool _hasTargets;
    [ObservableProperty] private bool _targetsApplied;
    [ObservableProperty] private string _targetsSummary = "";
    [ObservableProperty] private bool _isReady;

    public bool IsGoals => Step == GoalsStep;
    public bool IsRisk => Step == RiskStep;
    public bool IsPreferences => Step == PreferencesStep;
    public bool IsPlan => Step == PlanStep;
    public bool CanGoBack => Step is > GoalsStep and < PlanStep && !IsThinking;
    public string NextLabel => Step == PreferencesStep ? "Write my plan" : "Next";
    public bool ShowNext => Step < PlanStep;
    public string RiskProfile
    {
        get
        {
            var (name, lo, hi) = RiskQuestionnaire.Profile(RiskQuestionnaire.Score(Answers()));
            return $"So far: {name} (about {lo}–{hi}% stocks as a starting point).";
        }
    }

    partial void OnStepChanged(int value)
    {
        foreach (var p in new[] { nameof(IsGoals), nameof(IsRisk), nameof(IsPreferences), nameof(IsPlan), nameof(CanGoBack), nameof(NextLabel), nameof(ShowNext) })
            OnPropertyChanged(p);
    }

    partial void OnIsThinkingChanged(bool value) => OnPropertyChanged(nameof(CanGoBack));

    public async Task LoadAsync()
    {
        IsReady = await _advisor.IsReadyAsync();
        if (!IsReady) Status = "The AI advisor is not set up yet. Turn it on in Settings › AI advisor (it needs your Anthropic API key).";
        var today = DateOnly.FromDateTime(DateTime.Today);
        var ages = (await _household.ListAsync()).Select(m => m.AgeOn(today)).Where(a => a is >= 18).Select(a => a!.Value).ToList();
        if (Age is null && ages.Count > 0) Age = ages.Max();
        foreach (var q in RiskQuestions) q.PropertyChanged += (_, _) => OnPropertyChanged(nameof(RiskProfile));
    }

    private Dictionary<string, int> Answers() =>
        RiskQuestions.Where(q => q.SelectedIndex >= 0).ToDictionary(q => q.Question.Key, q => q.SelectedIndex + 1);

    [RelayCommand]
    private void Back()
    {
        if (CanGoBack) Step--;
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        Status = "";
        switch (Step)
        {
            case GoalsStep:
                if (!Goals.Any(g => g.IsSelected)) { Status = "Choose at least one goal."; return; }
                Step = RiskStep;
                break;
            case RiskStep:
                if (RiskQuestions.Any(q => q.SelectedIndex < 0)) { Status = "Answer every question; there are no wrong answers."; return; }
                Step = PreferencesStep;
                break;
            case PreferencesStep:
                if (!IsReady) { Status = "Turn on the AI advisor in Settings first."; return; }
                Step = PlanStep;
                await WritePlanAsync();
                break;
        }
    }

    private InvestmentProfile Profile() => new()
    {
        Goals = Goals.Where(g => g.IsSelected).Select(g => g.Label).ToList(),
        GoalNotes = GoalNotes, Age = Age, RetirementAge = RetirementAge, MonthlyContribution = MonthlyContribution,
        AnnualSpendingInRetirement = AnnualSpending, RiskAnswers = Answers(), PlanFundMenu = PlanFundMenu,
        PreferIndexFunds = PreferIndexFunds, SuggestSpecificFunds = SuggestSpecificFunds, UseFundsAlreadyHeld = UseFundsAlreadyHeld,
        Esg = Esg, OtherNotes = OtherNotes,
    };

    private Progress<AdvisorEvent> NewProgress() => new(e =>
    {
        if (e is AdvisorToolCalled call && !Steps.Contains(call.Description)) Steps.Add(call.Description);
    });

    private async Task WritePlanAsync()
    {
        IsThinking = true;
        Steps.Clear();
        PlanMarkdown = "";
        _cts = new CancellationTokenSource();
        try
        {
            // Remember the figures for the retirement tab and the chat's projections.
            var inv = _settings.Investments;
            if (RetirementAge is { } ra) inv.RetirementAge = ra;
            if (MonthlyContribution is { } mc) inv.MonthlyContribution = mc;
            if (AnnualSpending is { } sp) inv.AnnualSpendingInRetirement = sp;
            SettingsStore.Save(_settings);

            var profile = Profile();
            _agent = await _advisor.StartInvestmentPlannerAsync();
            _plan = await InvestmentWizard.RunAsync(_agent, profile, NewProgress(), _cts.Token);
            AddCost(_plan.Usage);
            PlanMarkdown = _plan.Markdown;
            HasTargets = _plan.Targets.Count > 0;
            TargetsSummary = HasTargets
                ? "Target allocation: " + string.Join(", ", _plan.Targets.OrderByDescending(t => t.TargetPct).Select(t => $"{AssetClasses.Label(t.AssetClass)} {t.TargetPct:0.#}%"))
                : "";
            _planId = await InvestmentWizard.SaveAsync(_repo, profile, _plan);
            Status = $"Saved under Investments › Plans · about {_dollars:C2}";
        }
        catch (OperationCanceledException) { Status = "Stopped."; }
        catch (Exception ex)
        {
            Status = ex.Message;
            Services.ErrorLog.Write(ex, "Investment advisor");
        }
        finally
        {
            IsThinking = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    private void AddCost(AdvisorUsage u) =>
        _dollars += (u.InputTokens * AdvisorViewModel.InputPrice + u.OutputTokens * AdvisorViewModel.OutputPrice
                   + u.CacheReadTokens * AdvisorViewModel.CacheReadPrice + u.CacheWriteTokens * AdvisorViewModel.CacheWritePrice) / 1_000_000m;

    [RelayCommand]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private async Task ApplyTargetsAsync()
    {
        if (_plan is null || _plan.Targets.Count == 0) return;
        try
        {
            await _repo.SaveTargetsAsync(_plan.Targets);
            TargetsApplied = true;
            Status = "Targets saved. Investments › Allocation shows the drift from them.";
        }
        catch (Exception ex) { Status = ex.Message; }
    }

    [RelayCommand]
    private async Task AskFollowUpAsync()
    {
        var q = FollowUp.Trim();
        if (q.Length == 0 || _agent is null || IsThinking) return;
        FollowUp = "";
        IsThinking = true;
        Steps.Clear();
        _cts = new CancellationTokenSource();
        try
        {
            var answer = await _agent.AskAsync(q, NewProgress(), _cts.Token);
            AddCost(answer.Usage);
            PlanMarkdown += $"\n\n---\n\n**You asked:** {q}\n\n{answer.Markdown}";
            Status = $"About {_dollars:C2} so far";
        }
        catch (OperationCanceledException) { Status = "Stopped."; }
        catch (Exception ex) { Status = ex.Message; }
        finally
        {
            IsThinking = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void StartOver()
    {
        if (IsThinking) return;
        _agent = null;
        _plan = null;
        PlanMarkdown = "";
        HasTargets = TargetsApplied = false;
        Status = "";
        Step = GoalsStep;
    }

    /// <summary>The plan as Markdown, for Save as.</summary>
    public string? ExportMarkdown() => string.IsNullOrEmpty(PlanMarkdown) ? null : $"# Investment plan\n\n{PlanMarkdown}\n";
}
