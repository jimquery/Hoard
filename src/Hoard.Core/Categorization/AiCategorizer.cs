using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Hoard.Core.Advisor;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Security;
using Microsoft.Extensions.Logging;

namespace Hoard.Core.Categorization;

/// <summary>Uncategorized transactions from one merchant: what Claude is asked about, once per merchant.</summary>
/// <param name="Key">The merchant key (<see cref="MerchantKey.Extract"/>); also the pattern of a rule made from it.</param>
/// <param name="Examples">Up to three distinct bank descriptions, long digit runs masked.</param>
/// <param name="TypicalAmount">The median absolute amount.</param>
/// <param name="Direction">"out" (spending), "in" (money received) or "both".</param>
/// <param name="AccountTypes">The account types the charges were on (Credit Card, Checking...), never account names.</param>
/// <param name="BankCategory">The bank's own category (Plaid) when it sent one, as a hint.</param>
public sealed record MerchantGroup(
    string Key,
    IReadOnlyList<string> Examples,
    int Count,
    decimal TypicalAmount,
    decimal Total,
    string Direction,
    IReadOnlyList<string> AccountTypes,
    string? BankCategory,
    IReadOnlyList<long> TransactionIds);

public enum AiConfidence { Low = 0, Medium = 1, High = 2 }

/// <summary>Claude's answer for one merchant.</summary>
/// <param name="CategoryId">The suggested category, or null when none of the household's categories fits.</param>
/// <param name="Always">Every charge from this merchant belongs in that category, so a rule is safe.</param>
public sealed record AiSuggestion(MerchantGroup Group, long? CategoryId, AiConfidence Confidence, bool Always, string Reason)
{
    /// <summary>Safe to apply without review: high confidence, and the merchant always means this category.</summary>
    public bool IsAutoApplicable => CategoryId is not null && Confidence == AiConfidence.High && Always && AiCategorizer.CanMakeRule(Group.Key);
}

public sealed record AiCategorizationPlan(IReadOnlyList<AiSuggestion> Suggestions, AdvisorUsage Usage);

/// <summary>One accepted suggestion: the category the user kept (possibly changed) and whether to make a rule.</summary>
public sealed record AiAcceptance(MerchantGroup Group, long CategoryId, bool MakeRule);

public sealed record AiApplyResult(int RulesCreated, int TransactionsCategorized);

/// <summary>
/// Which uncategorized transactions AI categorization considers: by bank (institution id), by account type (account
/// category id, 0 = untyped) and direction. A null list means no filter on that dimension.
/// </summary>
public sealed record AiScope(IReadOnlyCollection<long>? InstitutionIds = null, IReadOnlyCollection<long>? AccountTypeIds = null, bool PurchasesOnly = false)
{
    public static readonly AiScope All = new();
}

/// <summary>
/// AI categorization (v5.1): groups the transactions no rule (and no bank category) claimed by merchant, asks Claude to
/// pick one of the household's categories for each merchant, and applies the suggestions the user accepts. A
/// merchant that always means the same category becomes a rule (<see cref="RuleOrigin.Ai"/>, priority
/// <see cref="AiRulePriority"/> so the user's and built-in rules still win), so the next charge from it is categorized
/// locally, at no cost. Uses the AI Advisor's API key and consent, and only when the Advisor may share merchant names.
///
/// What leaves the PC: the category names, and per merchant up to three bank descriptions (digit runs of four or more
/// masked), the number of charges, a typical amount, whether money went out or came in, the account type and the
/// bank's own category. Never account names or numbers, balances or dates.
/// </summary>
public sealed partial class AiCategorizer
{
    /// <summary>Merchants per API call.</summary>
    public const int BatchSize = 60;
    /// <summary>Rules from accepted suggestions run after the built-in rules (100) and most of the user's.</summary>
    public const int AiRulePriority = 500;

    public const string SystemPromptIntro = """
        You categorize bank and credit-card transactions for a household's personal-finance app. For each merchant in the
        request, choose the single best category from the household's category list below, using its id.

        How to decide:
        - Use what you know about the merchant (from the bank description, which is often abbreviated, e.g. "AMZN MKTP",
          "SQ *BLUE BOTTLE", "TST* JOES PIZZA"), the typical amount, whether money went out or came in, the account type
          and the bank's own category when given.
        - Pick a sub-category (not a group) whenever one fits. Use category_id 0 when nothing fits or the merchant cannot
          be identified; do not guess wildly.
        - Money coming in is usually income, a refund or a transfer; card payments, account transfers and ATM withdrawals
          are transfers (Transfer group), not spending.
        - confidence: "high" when you recognize the merchant and the category is clear; "medium" when it is a reasonable
          guess; "low" when unsure.
        - always: true only if every charge from this merchant would belong in this category (a coffee chain, a utility,
          a grocery store). false for merchants that sell many kinds of things or whose purpose varies (Amazon, Target,
          Costco, Walmart, PayPal, Venmo, Zelle, Square cash, checks, generic transfers).
        - reason: a few words, e.g. "coffee chain", "electric utility", "general marketplace".

        Return one result for every merchant, with the merchant's number as given.
        """;

    private readonly HoardSettings _settings;
    private readonly SecretSettings _secrets;
    private readonly ICategoryRepository _categories;
    private readonly ITransactionRepository _transactions;
    private readonly IAccountRepository _accounts;
    private readonly ILogger<AiCategorizer> _log;
    private readonly Func<HoardSettings> _latestSettings;

    /// <param name="latestSettings">
    /// Reads the settings as saved now (default: hoard.json). The Windows service loads its settings once at start, so
    /// the after-sync step re-reads them to see the user's current choice of AI categorization and Advisor consent.
    /// </param>
    public AiCategorizer(HoardSettings settings, SecretSettings secrets, ICategoryRepository categories, ITransactionRepository transactions,
        IAccountRepository accounts, ILogger<AiCategorizer> log, Func<HoardSettings>? latestSettings = null)
    {
        _latestSettings = latestSettings ?? (() => SettingsStore.Load());
        _settings = settings;
        _secrets = secrets;
        _categories = categories;
        _transactions = transactions;
        _accounts = accounts;
        _log = log;
    }

    public CategorizationSettings Settings => _settings.Categorization;

    public string Model => ModelOf(_settings);

    private static string ModelOf(HoardSettings s) => string.IsNullOrWhiteSpace(s.Advisor.Model) ? AdvisorAgent.DefaultModel : s.Advisor.Model!;

    /// <summary>Why AI categorization cannot run, or null when it can.</summary>
    public Task<string?> NotReadyReasonAsync(CancellationToken ct = default) => NotReadyReasonAsync(_settings, ct);

    private async Task<string?> NotReadyReasonAsync(HoardSettings settings, CancellationToken ct)
    {
        if (!settings.Advisor.Accepted) return "Turn on the AI Advisor first (AI Advisor › Settings). AI categorization uses its Anthropic API key.";
        if (!await _secrets.HasAsync(AdvisorService.ApiKeySetting, ct)) return "Enter an Anthropic API key first (AI Advisor › Settings).";
        if (!settings.Advisor.AllowTransactionDetail)
            return "Allow the AI Advisor to see merchant names first (AI Advisor › Settings › share merchant names and individual transactions). Categorizing needs the merchant names.";
        return null;
    }

    /// <summary>The uncategorized transactions (added since <paramref name="sinceUtc"/>, if given), one group per merchant, biggest first.</summary>
    /// <summary>The saved scope; account types default to the ones counted as spending (Cash and Credit Card unless changed).</summary>
    public async Task<AiScope> ResolveScopeAsync(CategorizationSettings s, CancellationToken ct = default)
    {
        var types = s.AiAccountTypeIds ?? (await _accounts.ListCategoriesAsync(ct)).Where(c => c.IncludeInSpending).Select(c => c.Id).ToList();
        return new AiScope(s.AiInstitutionIds, types, s.AiPurchasesOnly);
    }

    public async Task<IReadOnlyList<MerchantGroup>> GroupUncategorizedAsync(DateTime? sinceUtc = null, AiScope? scope = null, CancellationToken ct = default)
    {
        scope ??= AiScope.All;
        var candidates = await _transactions.ListForCategorizationAsync(includeRuleAssigned: false, includeImported: false, institutionId: null, ct);
        var summaries = await _accounts.ListSummariesAsync(includeHidden: true, ct);
        var accountTypes = summaries.ToDictionary(a => a.Id, a => a.CategoryName);
        HashSet<long>? allowed = null;
        if (scope.InstitutionIds is not null || scope.AccountTypeIds is not null)
            allowed = summaries.Where(a => (scope.InstitutionIds is null || scope.InstitutionIds.Contains(a.InstitutionId))
                                        && (scope.AccountTypeIds is null || scope.AccountTypeIds.Contains(a.CategoryId ?? 0)))
                               .Select(a => a.Id).ToHashSet();
        return Group(candidates.Where(c => c.CategorySource == CategorySource.None
                                           && (sinceUtc is null || c.CreatedAtUtc >= sinceUtc)
                                           && (allowed is null || allowed.Contains(c.AccountId))
                                           && (!scope.PurchasesOnly || c.Amount < 0)), accountTypes);
    }

    public static IReadOnlyList<MerchantGroup> Group(IEnumerable<CategorizationCandidate> candidates, IReadOnlyDictionary<long, string?> accountTypes)
    {
        var groups = new List<MerchantGroup>();
        foreach (var g in candidates.GroupBy(c => MerchantKey.Extract(c.Description, c.Payee), StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(g.Key)) continue;
            var rows = g.ToList();
            var amounts = rows.Select(r => Math.Abs(r.Amount)).OrderBy(a => a).ToList();
            var outCount = rows.Count(r => r.Amount < 0);
            var direction = outCount == rows.Count ? "out" : outCount == 0 ? "in" : "both";
            var examples = rows.Select(r => Mask(string.IsNullOrWhiteSpace(r.Payee) || r.Payee == r.Description ? r.Description : $"{r.Description} ({r.Payee})"))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            var types = rows.Select(r => accountTypes.GetValueOrDefault(r.AccountId)).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
            var bank = rows.Select(r => r.ProviderCategory).Where(p => p is not null).GroupBy(p => p).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault();
            groups.Add(new MerchantGroup(g.Key.ToUpperInvariant(), examples, rows.Count, amounts[amounts.Count / 2], rows.Sum(r => r.Amount),
                direction, types, bank, rows.Select(r => r.Id).ToList()));
        }
        return groups.OrderByDescending(g => Math.Abs(g.Total)).ThenByDescending(g => g.Count).ToList();
    }

    [GeneratedRegex(@"\d{4,}")]
    private static partial Regex LongDigits();

    /// <summary>Masks runs of four or more digits (card and account numbers, reference numbers).</summary>
    public static string Mask(string text) => LongDigits().Replace(text, m => new string('#', m.Length));

    /// <summary>A merchant key long and specific enough to be a "contains" rule.</summary>
    public static bool CanMakeRule(string key) => key.Trim().Length >= 4;

    /// <summary>The household's categories as the model sees them: "id | Group › Category (expense)".</summary>
    public static string CategoryList(IEnumerable<TransactionCategory> categories)
    {
        var list = categories.Where(c => !c.IsHidden).ToList();
        var groups = list.Where(c => c.ParentId is null).ToDictionary(c => c.Id);
        var sb = new StringBuilder();
        foreach (var g in groups.Values.OrderBy(g => g.SortOrder).ThenBy(g => g.Name))
        {
            sb.Append(g.Id).Append(" | ").Append(g.Name).Append(" (group, ").Append(KindName(g.Kind)).AppendLine(")");
            foreach (var c in list.Where(c => c.ParentId == g.Id).OrderBy(c => c.SortOrder).ThenBy(c => c.Name))
                sb.Append(c.Id).Append(" | ").Append(g.Name).Append(" › ").Append(c.Name).Append(" (").Append(KindName(c.Kind)).AppendLine(")");
        }
        return sb.ToString();
    }

    private static string KindName(CategoryKind k) => k switch { CategoryKind.Income => "income", CategoryKind.Transfer => "transfer", _ => "expense" };

    /// <summary>The user message for one batch: the merchants as a JSON array, numbered from 1.</summary>
    public static string BuildRequest(IReadOnlyList<MerchantGroup> batch)
    {
        var arr = new JsonArray();
        for (var i = 0; i < batch.Count; i++)
        {
            var g = batch[i];
            var o = new JsonObject
            {
                ["merchant"] = i + 1,
                ["key"] = g.Key,
                ["examples"] = new JsonArray(g.Examples.Select(e => (JsonNode?)JsonValue.Create(e)).ToArray()),
                ["charges"] = g.Count,
                ["typical_amount"] = Math.Round(g.TypicalAmount, 2),
                ["money"] = g.Direction,
            };
            if (g.AccountTypes.Count > 0) o["account_type"] = string.Join(", ", g.AccountTypes);
            if (g.BankCategory is not null) o["bank_category"] = g.BankCategory;
            arr.Add(o);
        }
        return "Categorize these merchants:\n" + arr.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>Reads the model's JSON for one batch. Unknown merchant numbers and category ids are ignored.</summary>
    public static IReadOnlyList<AiSuggestion> ParseResponse(string json, IReadOnlyList<MerchantGroup> batch, IReadOnlySet<long> validCategoryIds)
    {
        var result = new Dictionary<int, AiSuggestion>();
        if (JsonNode.Parse(json)?["results"] is not JsonArray items) return [];
        foreach (var item in items)
        {
            if (item is null) continue;
            var n = item["merchant"]?.GetValue<int>() ?? 0;
            if (n < 1 || n > batch.Count || result.ContainsKey(n)) continue;
            var id = item["category_id"]?.GetValue<long>() ?? 0;
            long? category = id > 0 && validCategoryIds.Contains(id) ? id : null;
            var confidence = (item["confidence"]?.GetValue<string>() ?? "").ToLowerInvariant() switch
            {
                "high" => AiConfidence.High,
                "medium" => AiConfidence.Medium,
                _ => AiConfidence.Low,
            };
            var always = item["always"]?.GetValue<bool>() ?? false;
            var reason = item["reason"]?.GetValue<string>() ?? "";
            result[n] = new AiSuggestion(batch[n - 1], category, category is null ? AiConfidence.Low : confidence, category is not null && always, reason.Trim());
        }
        return result.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
    }

    /// <summary>A rough token estimate for the cost shown before a run (about 4 characters a token).</summary>
    public static (long Input, long Output) EstimateTokens(IReadOnlyList<MerchantGroup> groups, int categoryCount)
    {
        var batches = (groups.Count + BatchSize - 1) / BatchSize;
        var system = (SystemPromptIntro.Length + categoryCount * 40) / 4;
        var perMerchantIn = groups.Count == 0 ? 0 : (long)groups.Average(g => 60 + g.Examples.Sum(e => e.Length)) / 4;
        long input = batches * (long)system + groups.Count * perMerchantIn;
        long output = groups.Count * 40L + batches * 300L; // the JSON plus some thinking at low effort
        return (input, output);
    }

    /// <summary>Asks Claude about every group, <see cref="BatchSize"/> merchants per call.</summary>
    public Task<AiCategorizationPlan> SuggestAsync(IReadOnlyList<MerchantGroup> groups, IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default) =>
        SuggestAsync(_settings, groups, progress, ct);

    private async Task<AiCategorizationPlan> SuggestAsync(HoardSettings settings, IReadOnlyList<MerchantGroup> groups, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (await NotReadyReasonAsync(settings, ct) is { } why) throw new AdvisorException(why);
        var key = await _secrets.GetAsync(AdvisorService.ApiKeySetting, ct) ?? throw new AdvisorException("Enter an Anthropic API key first (AI Advisor › Settings).");
        var categories = await _categories.ListCategoriesAsync(ct: ct);
        var valid = categories.Where(c => !c.IsHidden).Select(c => c.Id).ToHashSet();
        var system = SystemPromptIntro + "\nThe household's categories (id | name):\n" + CategoryList(categories);
        var client = new AnthropicClient { ApiKey = key };

        var suggestions = new List<AiSuggestion>();
        long input = 0, output = 0, cacheRead = 0, cacheWrite = 0;
        var calls = 0;
        progress?.Report((0, groups.Count));
        for (var start = 0; start < groups.Count; start += BatchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batch = groups.Skip(start).Take(BatchSize).ToList();
            BetaMessage response;
            try
            {
                response = await client.Beta.Messages.Create(new MessageCreateParams
                {
                    Model = ModelOf(settings),
                    MaxTokens = 16000,
                    System = new List<BetaTextBlockParam> { new() { Text = system, CacheControl = new BetaCacheControlEphemeral() } },
                    Messages = [new BetaMessageParam { Role = Role.User, Content = BuildRequest(batch) }],
                    OutputConfig = new BetaOutputConfig { Effort = Effort.Low, Format = new BetaJsonOutputFormat { Schema = ResponseSchema } },
                    Fallbacks = new Default(), // a declined request is re-served on Anthropic's recommended fallback model
                    Betas = [AdvisorAgent.FallbackBeta],
                }, ct);
            }
            catch (AnthropicApiException ex)
            {
                throw new AdvisorException(ex switch
                {
                    AnthropicUnauthorizedException => "The Anthropic API key was rejected. Check it under AI Advisor › Settings.",
                    AnthropicRateLimitException => "The Anthropic API is rate-limiting this key. Wait a minute and try again.",
                    _ when ex.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase) => "The Anthropic account has no credit left. Add credit at console.anthropic.com.",
                    _ => "The Anthropic API returned an error: " + ex.Message,
                }, ex);
            }
            calls++;
            input += response.Usage.InputTokens;
            output += response.Usage.OutputTokens;
            cacheRead += response.Usage.CacheReadInputTokens ?? 0;
            cacheWrite += response.Usage.CacheCreationInputTokens ?? 0;

            if (response.StopReason == "refusal")
                throw new AdvisorException("Claude declined to categorize these transactions.");
            var text = string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
            try
            {
                suggestions.AddRange(ParseResponse(text, batch, valid));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
            {
                _log.LogWarning(ex, "AI categorization: unreadable answer for merchants {Start}-{End} (stop reason {Stop})", start + 1, start + batch.Count, response.StopReason);
            }
            progress?.Report((Math.Min(start + batch.Count, groups.Count), groups.Count));
        }

        _log.LogInformation("AI categorization: {Merchants} merchants in {Calls} call(s), {Suggested} with a category; tokens in {In} (cache read {Read}), out {Out}",
            groups.Count, calls, suggestions.Count(s => s.CategoryId is not null), input, cacheRead, output);
        return new AiCategorizationPlan(suggestions, new AdvisorUsage(input, output, cacheRead, cacheWrite, calls, 0));
    }

    private static readonly Dictionary<string, JsonElement> ResponseSchema = new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new
        {
            results = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        merchant = new { type = "integer" },
                        category_id = new { type = "integer" },
                        confidence = new { type = "string", @enum = new[] { "high", "medium", "low" } },
                        always = new { type = "boolean" },
                        reason = new { type = "string" },
                    },
                    required = new[] { "merchant", "category_id", "confidence", "always", "reason" },
                    additionalProperties = false,
                },
            },
        }),
        ["required"] = JsonSerializer.SerializeToElement(new[] { "results" }),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };

    /// <summary>
    /// Applies accepted suggestions to the merchant's transactions that are still uncategorized. With
    /// <see cref="AiAcceptance.MakeRule"/> (and a usable merchant key) a rule is created first and the transactions are
    /// recorded as categorized by it; otherwise they are marked <see cref="CategorySource.Ai"/>.
    /// </summary>
    public async Task<AiApplyResult> ApplyAsync(IEnumerable<AiAcceptance> accepted, CancellationToken ct = default)
    {
        var stillOpen = (await _transactions.ListForCategorizationAsync(includeRuleAssigned: false, includeImported: false, institutionId: null, ct))
            .Where(c => c.CategorySource == CategorySource.None).Select(c => c.Id).ToHashSet();
        var existingRules = (await _categories.ListRulesAsync(ct))
            .Where(r => r.MatchType == RuleMatchType.Contains && r.AccountId is null && r.AmountMin is null && r.AmountMax is null)
            .ToLookup(r => r.Pattern.Trim().ToUpperInvariant());
        int rules = 0, categorized = 0;
        foreach (var a in accepted)
        {
            ct.ThrowIfCancellationRequested();
            long? ruleId = null;
            if (a.MakeRule && CanMakeRule(a.Group.Key))
            {
                var key = a.Group.Key.Trim();
                ruleId = existingRules[key.ToUpperInvariant()].FirstOrDefault(r => r.CategoryId == a.CategoryId)?.Id;
                if (ruleId is null)
                {
                    ruleId = await _categories.InsertRuleAsync(new CategoryRule
                    {
                        Priority = AiRulePriority, MatchField = RuleMatchField.Any, MatchType = RuleMatchType.Contains,
                        Pattern = key, CategoryId = a.CategoryId, IsEnabled = true, Origin = RuleOrigin.Ai,
                    }, ct);
                    rules++;
                }
            }
            var applied = 0;
            foreach (var id in a.Group.TransactionIds.Where(stillOpen.Contains))
            {
                await _transactions.SetCategoryAsync(id, a.CategoryId, ruleId is null ? CategorySource.Ai : CategorySource.Rule, ruleId, ct);
                stillOpen.Remove(id);
                applied++;
            }
            if (ruleId is not null && applied > 0) await _categories.RecordRuleHitsAsync(ruleId.Value, applied, ct);
            categorized += applied;
        }
        _log.LogInformation("AI categorization applied: {Rules} rule(s) created, {Transactions} transaction(s) categorized", rules, categorized);
        return new AiApplyResult(rules, categorized);
    }

    /// <summary>
    /// After a sync, when <see cref="CategorizationSettings.AiAfterSync"/> is on and AI categorization can run: asks
    /// about the merchants of transactions the sync added (since <paramref name="sinceUtc"/>) that are still
    /// uncategorized, and applies only the high-confidence, always-the-same suggestions, as rules. Everything else
    /// stays uncategorized for review, and is not asked about again automatically. Null when it did not run.
    /// </summary>
    public async Task<AiApplyResult?> AutoApplyAsync(DateTime sinceUtc, CancellationToken ct = default)
    {
        HoardSettings settings;
        try { settings = _latestSettings(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { settings = _settings; }
        if (!settings.Categorization.AiAfterSync || await NotReadyReasonAsync(settings, ct) is not null) return null;
        var groups = await GroupUncategorizedAsync(sinceUtc, await ResolveScopeAsync(settings.Categorization, ct), ct);
        if (groups.Count == 0) return new AiApplyResult(0, 0);
        var plan = await SuggestAsync(settings, groups, null, ct);
        return await ApplyAsync(plan.Suggestions.Where(s => s.IsAutoApplicable).Select(s => new AiAcceptance(s.Group, s.CategoryId!.Value, MakeRule: true)), ct);
    }
}
