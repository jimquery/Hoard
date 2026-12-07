using System.Text.Json.Nodes;
using Hoard.Core.Categorization;
using Hoard.Core.Configuration;
using Hoard.Core.Data;
using Hoard.Core.Domain;
using Hoard.Core.Providers.Plaid;
using Hoard.Core.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Hoard.Core.Tests;

/// <summary>A small category tree with the default names the Plaid map targets.</summary>
internal static class TestCategories
{
    public static FakeCategoryRepository Repo()
    {
        var r = new FakeCategoryRepository();
        void Add(long id, long? parent, string name, CategoryKind kind = CategoryKind.Expense, bool hidden = false) =>
            r.Categories.Add(new TransactionCategory { Id = id, ParentId = parent, Name = name, Kind = kind, IsHidden = hidden });
        Add(1, null, "Food & Dining");
        Add(11, 1, "Groceries");
        Add(12, 1, "Coffee Shops");
        Add(13, 1, "Restaurants");
        Add(2, null, "Transfer", CategoryKind.Transfer);
        Add(21, 2, "Credit Card Payment", CategoryKind.Transfer);
        Add(3, null, "Transportation");
        Add(31, 3, "Fuel", hidden: true);
        return r;
    }
}

public sealed class ProviderCategoryTests
{
    [Fact]
    public void Plaid_detailed_category_is_read_and_low_confidence_is_ignored()
    {
        JsonNode Tx(string confidence) => JsonNode.Parse($$"""
            { "transaction_id": "t", "account_id": "a", "amount": 4.5, "date": "2026-11-01", "name": "STARBUCKS",
              "personal_finance_category": { "primary": "FOOD_AND_DRINK", "detailed": "FOOD_AND_DRINK_COFFEE", "confidence_level": "{{confidence}}" } }
            """)!;

        Assert.Equal("FOOD_AND_DRINK_COFFEE", PlaidClient.ParseTransaction(Tx("VERY_HIGH"))!.Value.Tx.ProviderCategory);
        Assert.Null(PlaidClient.ParseTransaction(Tx("LOW"))!.Value.Tx.ProviderCategory);
        Assert.Null(PlaidClient.ParseTransaction(JsonNode.Parse("""{ "account_id": "a", "amount": 1, "date": "2026-11-01", "name": "X" }""")!)!.Value.Tx.ProviderCategory);
    }

    [Fact]
    public void Map_resolves_by_group_and_name_and_skips_hidden_or_missing_categories()
    {
        var map = ProviderCategoryMap.Build(TestCategories.Repo().Categories);

        Assert.Equal(12, map.Resolve("FOOD_AND_DRINK_COFFEE"));
        Assert.Equal(21, map.Resolve("loan_payments_credit_card_payment"));
        Assert.Null(map.Resolve("TRANSPORTATION_GAS"));          // Fuel is hidden
        Assert.Null(map.Resolve("TRAVEL_FLIGHTS"));              // no Travel group here
        Assert.Null(map.Resolve("GENERAL_MERCHANDISE_SUPERSTORES")); // ambiguous on purpose: not mapped
        Assert.Null(map.Resolve(null));
    }

    private readonly FakeCategoryRepository _categories = TestCategories.Repo();
    private readonly FakeTransactionRepository _transactions = new();
    private CategorizationService Sut() => new(_categories, _transactions, NullLogger<CategorizationService>.Instance);

    private Transaction Add(long id, string desc, string? bank, CategorySource source = CategorySource.None, long? category = null)
    {
        var t = new Transaction { Id = id, AccountId = 1, Description = desc, Amount = -5m, ProviderCategory = bank, CategorySource = source, CategoryId = category, PostedAtUtc = DateTime.UtcNow };
        _transactions.Items.Add(t);
        return t;
    }

    [Fact]
    public async Task Rules_win_then_the_banks_category_fills_the_rest()
    {
        _categories.Rules.Add(new CategoryRule { Id = 1, Pattern = "KROGER", CategoryId = 11 });
        var ruled = Add(1, "KROGER #12", "FOOD_AND_DRINK_COFFEE");
        var bank = Add(2, "BLUE BOTTLE 0042", "FOOD_AND_DRINK_COFFEE");
        var unmapped = Add(3, "SOMETHING", "GENERAL_MERCHANDISE_SUPERSTORES");
        var none = Add(4, "NOTHING", null);

        var result = await Sut().CategorizeNewAsync();

        Assert.Equal((11L, CategorySource.Rule), (ruled.CategoryId!.Value, ruled.CategorySource));
        Assert.Equal((12L, CategorySource.Provider), (bank.CategoryId!.Value, bank.CategorySource));
        Assert.Equal(CategorySource.None, unmapped.CategorySource);
        Assert.Equal(CategorySource.None, none.CategorySource);
        Assert.Equal(1, result.FromProvider);
        Assert.Equal(2, result.Uncategorized);
    }

    [Fact]
    public async Task A_banks_category_is_kept_by_the_post_sync_pass_and_replaced_by_a_matching_rule_on_run_rules()
    {
        var t = Add(1, "BLUE BOTTLE 0042", "FOOD_AND_DRINK_COFFEE", CategorySource.Provider, 12);
        _categories.Rules.Add(new CategoryRule { Id = 1, Pattern = "BLUE BOTTLE", CategoryId = 13 });

        await Sut().CategorizeNewAsync();
        Assert.Equal(CategorySource.Provider, t.CategorySource);

        await Sut().RecategorizeAllAsync();
        Assert.Equal((13L, CategorySource.Rule), (t.CategoryId!.Value, t.CategorySource));
    }

    [Fact]
    public async Task Run_rules_leaves_a_banks_category_alone_when_no_rule_matches()
    {
        var t = Add(1, "BLUE BOTTLE 0042", "FOOD_AND_DRINK_COFFEE", CategorySource.Provider, 12);
        await Sut().RecategorizeAllAsync();
        Assert.Equal((12L, CategorySource.Provider), (t.CategoryId!.Value, t.CategorySource));
    }
}

public sealed class AiCategorizerTests
{
    private readonly FakeCategoryRepository _categories = TestCategories.Repo();
    private readonly FakeTransactionRepository _transactions = new();
    private readonly FakeAccountRepository _accounts = new();
    private readonly HoardSettings _settings = new();

    private AiCategorizer Sut(HoardSettings? latest = null) => new(_settings,
        new SecretSettings(new FakeSecretSettingsStore(), new CredentialVault(new FakeDataKeyStore(), new InMemorySecretProtector())),
        _categories, _transactions, _accounts, NullLogger<AiCategorizer>.Instance, () => latest ?? _settings);

    private Transaction Add(long id, string desc, decimal amount = -5m, string? payee = null, long account = 1)
    {
        var t = new Transaction { Id = id, AccountId = account, Description = desc, Payee = payee, Amount = amount, PostedAtUtc = DateTime.UtcNow, CreatedAtUtc = DateTime.UtcNow };
        _transactions.Items.Add(t);
        return t;
    }

    private static CategorizationCandidate C(long id, string desc, decimal amount, long account = 1, string? payee = null, string? bank = null) =>
        new() { Id = id, AccountId = account, Description = desc, Payee = payee, Amount = amount, ProviderCategory = bank };

    [Fact]
    public void Groups_by_merchant_masks_long_numbers_and_sorts_by_size()
    {
        var groups = AiCategorizer.Group(
        [
            C(1, "SQ *BLUE BOTTLE 1234567", -6m),
            C(2, "SQ *BLUE BOTTLE 7654321", -5m, bank: "FOOD_AND_DRINK_COFFEE"),
            C(3, "SQ *BLUE BOTTLE 7654321", -7m, account: 2),
            C(4, "ACME PAYROLL", 2500m),
        ], new Dictionary<long, string?> { [1] = "Credit Card", [2] = "Checking" });

        Assert.Equal(2, groups.Count);
        Assert.Equal("ACME PAYROLL", groups[0].Key);                 // biggest total first
        Assert.Equal("in", groups[0].Direction);
        var coffee = groups[1];
        Assert.Equal("BLUE BOTTLE", coffee.Key);
        Assert.Equal(3, coffee.Count);
        Assert.Equal("out", coffee.Direction);
        Assert.Equal(6m, coffee.TypicalAmount);
        Assert.Equal(-18m, coffee.Total);
        Assert.Equal("FOOD_AND_DRINK_COFFEE", coffee.BankCategory);
        Assert.Equal(["Credit Card", "Checking"], coffee.AccountTypes);
        Assert.All(coffee.Examples, e => Assert.DoesNotContain("1234567", e));
        Assert.Contains("SQ *BLUE BOTTLE #######", coffee.Examples);
        Assert.Equal([1L, 2L, 3L], coffee.TransactionIds);
    }

    [Fact]
    public void Request_lists_merchants_numbered_without_ids_or_account_names()
    {
        var g = new MerchantGroup("BLUE BOTTLE", ["SQ *BLUE BOTTLE ####"], 3, 6m, -18m, "out", ["Credit Card"], "FOOD_AND_DRINK_COFFEE", [101, 102, 103]);
        var json = AiCategorizer.BuildRequest([g]);

        Assert.Contains("\"merchant\":1", json);
        Assert.Contains("\"key\":\"BLUE BOTTLE\"", json);
        Assert.Contains("\"bank_category\":\"FOOD_AND_DRINK_COFFEE\"", json);
        Assert.DoesNotContain("101", json); // transaction ids never leave the PC
    }

    [Fact]
    public void Category_list_names_groups_and_subcategories_and_skips_hidden_ones()
    {
        var list = AiCategorizer.CategoryList(_categories.Categories);
        Assert.Contains("12 | Food & Dining › Coffee Shops (expense)", list);
        Assert.Contains("21 | Transfer › Credit Card Payment (transfer)", list);
        Assert.DoesNotContain("Fuel", list);
    }

    [Fact]
    public void Parses_the_answer_and_ignores_unknown_merchants_and_categories()
    {
        MerchantGroup G(string key) => new(key, [key], 1, 5m, -5m, "out", [], null, [1]);
        var batch = new[] { G("BLUE BOTTLE"), G("MYSTERY CO"), G("AMAZON") };
        var json = """
            { "results": [
              { "merchant": 1, "category_id": 12, "confidence": "high", "always": true, "reason": "coffee chain" },
              { "merchant": 2, "category_id": 999, "confidence": "high", "always": true, "reason": "made up id" },
              { "merchant": 3, "category_id": 13, "confidence": "medium", "always": false, "reason": "marketplace" },
              { "merchant": 9, "category_id": 12, "confidence": "high", "always": true, "reason": "no such merchant" }
            ] }
            """;

        var s = AiCategorizer.ParseResponse(json, batch, _categories.Categories.Select(c => c.Id).ToHashSet());

        Assert.Equal(3, s.Count);
        Assert.Equal((12L, AiConfidence.High, true), (s[0].CategoryId!.Value, s[0].Confidence, s[0].Always));
        Assert.True(s[0].IsAutoApplicable);
        Assert.Null(s[1].CategoryId);                 // invalid id → no suggestion
        Assert.False(s[1].Always);
        Assert.Equal(AiConfidence.Low, s[1].Confidence);
        Assert.False(s[2].IsAutoApplicable);          // medium, and not always the same
    }

    [Fact]
    public async Task Apply_makes_ai_rules_behind_the_users_rules_and_one_off_categories_otherwise()
    {
        Add(1, "SQ *BLUE BOTTLE 1");
        Add(2, "SQ *BLUE BOTTLE 2");
        var amazon = Add(3, "AMZN MKTP US");
        var changedMeanwhile = Add(4, "SQ *BLUE BOTTLE 3");
        var groups = await Sut().GroupUncategorizedAsync();
        changedMeanwhile.CategorySource = CategorySource.Manual; // the user categorized it while the window was open
        changedMeanwhile.CategoryId = 13;

        var coffee = groups.Single(g => g.Key == "BLUE BOTTLE");
        var amzn = groups.Single(g => g.Key != "BLUE BOTTLE");
        var result = await Sut().ApplyAsync([new AiAcceptance(coffee, 12, MakeRule: true), new AiAcceptance(amzn, 13, MakeRule: false)]);

        Assert.Equal(new AiApplyResult(1, 3), result);
        var rule = Assert.Single(_categories.Rules);
        Assert.Equal(("BLUE BOTTLE", 12L, RuleOrigin.Ai, AiCategorizer.AiRulePriority), (rule.Pattern, rule.CategoryId, rule.Origin, rule.Priority));
        Assert.Equal(2, rule.HitCount);
        Assert.All(_transactions.Items.Where(t => t.Id is 1 or 2), t => Assert.Equal((12L, CategorySource.Rule, rule.Id), (t.CategoryId!.Value, t.CategorySource, t.CategoryRuleId!.Value)));
        Assert.Equal((13L, CategorySource.Ai), (amazon.CategoryId!.Value, amazon.CategorySource));
        Assert.Equal(CategorySource.Manual, changedMeanwhile.CategorySource);
        Assert.Equal(13, changedMeanwhile.CategoryId);

        // The same merchant and category again reuses the rule instead of adding a copy.
        Add(5, "SQ *BLUE BOTTLE 9");
        var again = (await Sut().GroupUncategorizedAsync()).Single();
        Assert.Equal(new AiApplyResult(0, 1), await Sut().ApplyAsync([new AiAcceptance(again, 12, MakeRule: true)]));
        Assert.Single(_categories.Rules);
    }

    [Fact]
    public async Task Short_merchant_keys_never_become_rules()
    {
        Assert.False(AiCategorizer.CanMakeRule("ATM"));
        var t = Add(1, "ATM");
        var g = (await Sut().GroupUncategorizedAsync()).Single();
        await Sut().ApplyAsync([new AiAcceptance(g, 21, MakeRule: true)]);
        Assert.Empty(_categories.Rules);
        Assert.Equal(CategorySource.Ai, t.CategorySource);
    }

    [Fact]
    public async Task Groups_since_a_time_only_cover_transactions_added_after_it()
    {
        var old = Add(1, "OLD MERCHANT");
        old.CreatedAtUtc = DateTime.UtcNow.AddDays(-3);
        Add(2, "NEW MERCHANT");

        var groups = await Sut().GroupUncategorizedAsync(DateTime.UtcNow.AddHours(-1));

        Assert.Equal("NEW MERCHANT", Assert.Single(groups).Key);
    }

    [Fact]
    public async Task Scope_filters_by_bank_account_type_and_direction()
    {
        _accounts.Categories.Add(new AccountCategory { Id = 1, Name = "Cash", IncludeInSpending = true });
        _accounts.Categories.Add(new AccountCategory { Id = 2, Name = "Credit Card", IncludeInSpending = true });
        _accounts.Categories.Add(new AccountCategory { Id = 3, Name = "Brokerage" });
        _accounts.Items.Add(new Account { Id = 1, InstitutionId = 10, Name = "Checking", CategoryId = 1 });
        _accounts.Items.Add(new Account { Id = 2, InstitutionId = 10, Name = "Card", CategoryId = 2 });
        _accounts.Items.Add(new Account { Id = 3, InstitutionId = 20, Name = "Other card", CategoryId = 2 });
        _accounts.Items.Add(new Account { Id = 4, InstitutionId = 10, Name = "Brokerage", CategoryId = 3 });
        _accounts.Items.Add(new Account { Id = 5, InstitutionId = 10, Name = "Untyped" });
        Add(1, "TARGET 1", account: 1);
        Add(2, "AMAZON MKTP", account: 2);
        Add(3, "BEST BUY", account: 3);
        Add(4, "VANGUARD BUY", account: 4);
        Add(5, "ETSY", account: 5);
        Add(6, "ACME PAYROLL", 2000m, account: 1);

        // Saved defaults: every bank, the spending account types, purchases only.
        var scope = await Sut().ResolveScopeAsync(_settings.Categorization);
        Assert.Null(scope.InstitutionIds);
        Assert.Equal([1L, 2L], scope.AccountTypeIds!.Order());
        Assert.True(scope.PurchasesOnly);
        var keys = (await Sut().GroupUncategorizedAsync(null, scope)).Select(g => g.Key).Order().ToList();
        Assert.Equal(["AMAZON MKTP", "BEST BUY", "TARGET"], keys);

        // One bank, credit cards only.
        keys = (await Sut().GroupUncategorizedAsync(null, new AiScope([10], [2], true))).Select(g => g.Key).ToList();
        Assert.Equal(["AMAZON MKTP"], keys);

        // Untyped accounts are "0"; money coming in is included when purchases-only is off.
        keys = (await Sut().GroupUncategorizedAsync(null, new AiScope(null, [0, 1], false))).Select(g => g.Key).Order().ToList();
        Assert.Equal(["ACME PAYROLL", "ETSY", "TARGET"], keys);
    }

    [Fact]
    public async Task Auto_mode_does_nothing_unless_turned_on_and_the_advisor_is_set_up()
    {
        Add(1, "SQ *BLUE BOTTLE 1");
        Assert.Null(await Sut().AutoApplyAsync(DateTime.UtcNow.AddHours(-1)));

        // Turned on in the saved settings (the service's in-memory copy is stale), but the Advisor is off: still nothing.
        var saved = new HoardSettings();
        saved.Categorization.AiAfterSync = true;
        Assert.Null(await Sut(saved).AutoApplyAsync(DateTime.UtcNow.AddHours(-1)));
        Assert.Equal(CategorySource.None, _transactions.Items[0].CategorySource);
    }

    [Fact]
    public async Task Not_ready_explains_what_to_turn_on()
    {
        Assert.Contains("Turn on the AI Advisor", await Sut().NotReadyReasonAsync());
        _settings.Advisor.Accepted = true;
        Assert.Contains("API key", await Sut().NotReadyReasonAsync());
    }

    [Fact]
    public void Estimate_grows_with_the_number_of_merchants()
    {
        MerchantGroup G(int i) => new($"M{i}", [$"MERCHANT {i}"], 1, 5m, -5m, "out", [], null, [i]);
        var small = AiCategorizer.EstimateTokens(Enumerable.Range(1, 10).Select(G).ToList(), 90);
        var big = AiCategorizer.EstimateTokens(Enumerable.Range(1, 200).Select(G).ToList(), 90);
        Assert.True(big.Input > small.Input && big.Output > small.Output);
    }
}
