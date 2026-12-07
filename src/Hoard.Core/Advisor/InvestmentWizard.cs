using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hoard.Core.Data;
using Hoard.Core.Domain;

namespace Hoard.Core.Advisor;

/// <summary>One question of the risk questionnaire: the answers score 1 (most cautious) to 4 (most risk-tolerant).</summary>
public sealed record RiskQuestion(string Key, string Text, IReadOnlyList<string> Answers);

/// <summary>
/// A short risk-tolerance questionnaire in the usual style (time horizon, reaction to a fall, experience, need for the
/// money, preference between return and stability). The total maps to a suggested stock share that the advisor treats
/// as a starting point, adjusted for age and goals.
/// </summary>
public static class RiskQuestionnaire
{
    public static IReadOnlyList<RiskQuestion> Questions { get; } =
    [
        new("horizon", "When will you need to start drawing on most of this money?",
            ["Within 3 years", "In 3 to 10 years", "In 10 to 20 years", "More than 20 years from now"]),
        new("drop", "Your portfolio falls 25% in a few months, as it did in 2008 and 2020. What do you do?",
            ["Sell everything to stop the losses", "Sell some to feel safer", "Hold and wait for it to recover", "Buy more while prices are low"]),
        new("experience", "How would you describe your investing experience?",
            ["None: this is new to me", "Some: I have a 401(k) or IRA but rarely look at it", "Comfortable: I choose my own funds", "Experienced: I follow markets and rebalance myself"]),
        new("stability", "Which matters more to you?",
            ["Never losing money, even if it barely grows", "Mostly stability, with a little growth", "A balance of growth and stability", "Maximum long-term growth; I can ride out big swings"]),
        new("income", "How secure is your income and emergency savings?",
            ["Uncertain, with little in savings", "Fairly steady, with a small cushion", "Steady, with 3 to 6 months of expenses saved", "Very secure, with more than 6 months saved"]),
    ];

    /// <summary>Total of the answers (each 1–4).</summary>
    public static int Score(IReadOnlyDictionary<string, int> answers) => Questions.Sum(q => Math.Clamp(answers.GetValueOrDefault(q.Key, 2), 1, 4));

    public static (string Profile, int StockPercentLow, int StockPercentHigh) Profile(int score) => score switch
    {
        <= 8 => ("Conservative", 20, 40),
        <= 11 => ("Moderately conservative", 40, 55),
        <= 14 => ("Moderate", 55, 70),
        <= 17 => ("Growth", 70, 85),
        _ => ("Aggressive growth", 85, 100),
    };
}

/// <summary>What the user told the wizard.</summary>
public sealed class InvestmentProfile
{
    public List<string> Goals { get; set; } = new();
    public string? GoalNotes { get; set; }
    public int? Age { get; set; }
    public int? RetirementAge { get; set; }
    public decimal? MonthlyContribution { get; set; }
    public decimal? AnnualSpendingInRetirement { get; set; }
    public Dictionary<string, int> RiskAnswers { get; set; } = new();
    /// <summary>Funds available in an employer plan (pasted from the plan's fund list), so advice can use them.</summary>
    public string? PlanFundMenu { get; set; }
    public bool PreferIndexFunds { get; set; } = true;
    public bool SuggestSpecificFunds { get; set; } = true;
    public bool UseFundsAlreadyHeld { get; set; } = true;
    public bool Esg { get; set; }
    public string? OtherNotes { get; set; }
}

/// <summary>The plan the wizard produced.</summary>
public sealed record InvestmentPlanResult(string Markdown, IReadOnlyList<InvestmentTarget> Targets, AdvisorUsage Usage);

/// <summary>
/// Builds the Investment advisor's request from the wizard's answers, runs it through an <see cref="AdvisorAgent"/>
/// with the investment system prompt, and reads back the plan and its target allocation (a fenced JSON block at the
/// end of the answer). Plans are saved so the user can reopen them and the advisor can check progress against them.
/// </summary>
public static class InvestmentWizard
{
    public const string SystemPrompt = """
        You are the investment planner built into Hoard, a personal-finance app that keeps a household's accounts on their
        own PC. The user has just answered a short questionnaire about their goals and risk tolerance. Your job is to
        review their actual portfolio and write a clear, personal investment plan.

        How to work:
        - Call get_investment_portfolio and get_investment_holdings first; get_financial_overview for cash, debt and ages;
          get_retirement_projection when retirement is a goal (use their ages, contribution and spending). Ground every
          figure in a tool result.
        - Recommend a target allocation by asset class that fits the risk profile, the time horizon and the goals; explain
          in one or two sentences why. Compare it with what they hold now and say what would move them there, in dollars:
          which account, sell or buy what, or simply where to direct new contributions (often enough, and tax-free).
        - Use the funds they already hold and the funds in their employer plan's menu when these are reasonable choices. When
          the user asked for specific suggestions, you may name broad, low-cost index funds or ETFs with ticker, what they
          hold and expense ratio as you know it (to be checked). No individual stocks or market timing.
        - Place assets sensibly: bonds and high-yield holdings in tax-deferred accounts where possible, broad stock index
          funds in taxable accounts, highest expected growth in Roth accounts. Mention fees, cash drag and concentration
          when they matter. Check the emergency fund and high-interest debt before recommending more investing.
        - You are not a licensed financial adviser; say so once at the end in one sentence.

        Write the plan in Markdown with these sections: Summary (two or three sentences), Your profile, Where you are now,
        Recommended allocation (a table: asset class, now %, target %), Steps to get there (numbered, with dollar amounts),
        Fund choices, Retirement outlook (only when relevant), Review schedule.

        End with exactly one fenced code block tagged json holding the targets, percentages summing to 100, using only these
        keys: UsStocks, InternationalStocks, Bonds, Cash, RealEstate, Balanced, Crypto, Other. For example:
        ```json
        {"targets": {"UsStocks": 50, "InternationalStocks": 25, "Bonds": 20, "Cash": 5}}
        ```
        """;

    /// <summary>The first (and usually only) message of the wizard's conversation.</summary>
    public static string BuildRequest(InvestmentProfile p)
    {
        var score = RiskQuestionnaire.Score(p.RiskAnswers);
        var (profile, lo, hi) = RiskQuestionnaire.Profile(score);
        var sb = new StringBuilder();
        sb.AppendLine("Please write my investment plan.");
        sb.AppendLine();
        sb.AppendLine("Goals: " + (p.Goals.Count == 0 ? "not stated" : string.Join(", ", p.Goals)) + (string.IsNullOrWhiteSpace(p.GoalNotes) ? "" : $" ({p.GoalNotes.Trim()})"));
        if (p.Age is { } age) sb.AppendLine($"My age: {age}");
        if (p.RetirementAge is { } ra) sb.AppendLine($"Planned retirement age: {ra}");
        if (p.MonthlyContribution is { } mc) sb.AppendLine($"I can invest about {mc.ToString("C0", CultureInfo.GetCultureInfo("en-US"))} a month.");
        if (p.AnnualSpendingInRetirement is { } sp) sb.AppendLine($"I expect to need about {sp.ToString("C0", CultureInfo.GetCultureInfo("en-US"))} a year from my investments in retirement (today's dollars, after Social Security or pensions).");
        sb.AppendLine();
        sb.AppendLine($"Risk questionnaire: score {score} of 20, which Hoard reads as \"{profile}\" (about {lo}–{hi}% stocks as a starting point).");
        foreach (var q in RiskQuestionnaire.Questions)
            if (p.RiskAnswers.TryGetValue(q.Key, out var a) && a is >= 1 and <= 4)
                sb.AppendLine($"- {q.Text} → {q.Answers[a - 1]}");
        sb.AppendLine();
        sb.AppendLine("Preferences:");
        sb.AppendLine(p.SuggestSpecificFunds ? "- Please suggest specific funds where it helps." : "- Keep it to asset classes and fund types; no specific funds.");
        if (p.UseFundsAlreadyHeld) sb.AppendLine("- Prefer the funds I already hold where they are good choices.");
        if (p.PreferIndexFunds) sb.AppendLine("- I prefer low-cost index funds.");
        if (p.Esg) sb.AppendLine("- I would like ESG / socially responsible options where available.");
        if (!string.IsNullOrWhiteSpace(p.PlanFundMenu))
        {
            sb.AppendLine();
            sb.AppendLine("Funds offered in my employer retirement plan:");
            sb.AppendLine(p.PlanFundMenu.Trim());
        }
        if (!string.IsNullOrWhiteSpace(p.OtherNotes))
        {
            sb.AppendLine();
            sb.AppendLine("Other notes: " + p.OtherNotes.Trim());
        }
        return sb.ToString();
    }

    /// <summary>Reads the targets block; returns the plan text without it, and the targets (empty when absent or invalid).</summary>
    public static (string Markdown, IReadOnlyList<InvestmentTarget> Targets) ParsePlan(string answer)
    {
        var matches = Regex.Matches(answer, "```json\\s*(\\{.*?\\})\\s*```", RegexOptions.Singleline);
        if (matches.Count == 0) return (answer.Trim(), []);
        var last = matches[^1];
        var targets = new List<InvestmentTarget>();
        try
        {
            using var doc = JsonDocument.Parse(last.Groups[1].Value);
            var root = doc.RootElement.TryGetProperty("targets", out var t) ? t : doc.RootElement;
            foreach (var prop in root.EnumerateObject())
                if (Enum.TryParse<AssetClass>(prop.Name, ignoreCase: true, out var cls) && prop.Value.TryGetDecimal(out var pct) && pct > 0)
                    targets.Add(new InvestmentTarget { AssetClass = cls, TargetPct = Math.Round(pct, 2) });
        }
        catch (JsonException) { return (answer.Trim(), []); }
        var total = targets.Sum(x => x.TargetPct);
        if (total <= 0) return (answer.Trim(), []);
        if (Math.Abs(total - 100m) > 0.5m)
            foreach (var x in targets) x.TargetPct = Math.Round(x.TargetPct * 100m / total, 2); // normalize a sloppy total
        var markdown = (answer[..last.Index] + answer[(last.Index + last.Length)..]).Trim();
        return (markdown, targets);
    }

    public static async Task<InvestmentPlanResult> RunAsync(AdvisorAgent agent, InvestmentProfile profile, IProgress<AdvisorEvent>? progress, CancellationToken ct = default)
    {
        var answer = await agent.AskAsync(BuildRequest(profile), progress, ct);
        var (markdown, targets) = ParsePlan(answer.Markdown);
        return new InvestmentPlanResult(markdown, targets, answer.Usage);
    }

    public static async Task<long> SaveAsync(IInvestmentRepository repo, InvestmentProfile profile, InvestmentPlanResult plan, CancellationToken ct = default)
    {
        var (name, _, _) = RiskQuestionnaire.Profile(RiskQuestionnaire.Score(profile.RiskAnswers));
        return await repo.InsertPlanAsync(new InvestmentPlan
        {
            CreatedAtUtc = DateTime.UtcNow,
            Title = $"{name} plan, {DateTime.Now.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}",
            AnswersJson = JsonSerializer.Serialize(profile),
            PlanMarkdown = plan.Markdown,
            TargetsJson = plan.Targets.Count == 0 ? null : JsonSerializer.Serialize(plan.Targets.ToDictionary(t => t.AssetClass.ToString(), t => t.TargetPct)),
        }, ct);
    }

    public static IReadOnlyList<InvestmentTarget> TargetsOf(InvestmentPlan plan)
    {
        if (string.IsNullOrEmpty(plan.TargetsJson)) return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, decimal>>(plan.TargetsJson)!
                .Where(kv => Enum.TryParse<AssetClass>(kv.Key, out _))
                .Select(kv => new InvestmentTarget { AssetClass = Enum.Parse<AssetClass>(kv.Key), TargetPct = kv.Value }).ToList();
        }
        catch (JsonException) { return []; }
    }
}
