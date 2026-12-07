using Hoard.Core.Domain;

namespace Hoard.Core.Categorization;

/// <summary>
/// Maps a provider's own category (Plaid's personal_finance_category, e.g. "FOOD_AND_DRINK_COFFEE") to one of
/// Hoard's categories, by name: the target is "group › category" from Hoard's default tree, resolved against the
/// household's categories when the map is built, so a renamed or deleted category is simply skipped. Used only for
/// transactions no rule matched, and only where the meaning is unambiguous; everything else is left for the rules,
/// the AI suggestions or the user.
/// </summary>
public sealed class ProviderCategoryMap
{
    /// <summary>Plaid detailed (or primary) category → Hoard (group, category).</summary>
    public static readonly IReadOnlyDictionary<string, (string Group, string Name)> Plaid =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            // Income
            ["INCOME_WAGES"] = ("Income", "Paycheck"),
            ["INCOME_DIVIDENDS"] = ("Income", "Dividends"),
            ["INCOME_INTEREST_EARNED"] = ("Income", "Interest"),
            ["INCOME_TAX_REFUND"] = ("Income", "Refunds & Reimbursements"),
            ["INCOME_RENTAL"] = ("Income", "Rental Income"),
            // Transfers and loan payments
            ["TRANSFER_IN_ACCOUNT_TRANSFER"] = ("Transfer", "Transfer Between Accounts"),
            ["TRANSFER_OUT_ACCOUNT_TRANSFER"] = ("Transfer", "Transfer Between Accounts"),
            ["TRANSFER_IN_SAVINGS"] = ("Transfer", "Transfer Between Accounts"),
            ["TRANSFER_OUT_SAVINGS"] = ("Transfer", "Transfer Between Accounts"),
            ["TRANSFER_OUT_INVESTMENT_AND_RETIREMENT_FUNDS"] = ("Transfer", "Investment Contribution"),
            ["TRANSFER_IN_INVESTMENT_AND_RETIREMENT_FUNDS"] = ("Transfer", "Transfer Between Accounts"),
            ["TRANSFER_OUT_WITHDRAWAL"] = ("Transfer", "Cash Withdrawal"),
            ["LOAN_PAYMENTS_CREDIT_CARD_PAYMENT"] = ("Transfer", "Credit Card Payment"),
            ["LOAN_PAYMENTS_MORTGAGE_PAYMENT"] = ("Housing", "Mortgage"),
            ["LOAN_PAYMENTS_CAR_PAYMENT"] = ("Transportation", "Auto Payment"),
            ["LOAN_PAYMENTS_STUDENT_LOAN_PAYMENT"] = ("Education", "Student Loan"),
            ["LOAN_PAYMENTS_PERSONAL_LOAN_PAYMENT"] = ("Transfer", "Loan Payment"),
            // Fees
            ["BANK_FEES_ATM_FEES"] = ("Fees & Charges", "ATM Fees"),
            ["BANK_FEES_INTEREST_CHARGE"] = ("Fees & Charges", "Interest Charges"),
            ["BANK_FEES_OVERDRAFT_FEES"] = ("Fees & Charges", "Bank Fees"),
            ["BANK_FEES_INSUFFICIENT_FUNDS"] = ("Fees & Charges", "Bank Fees"),
            ["BANK_FEES_FOREIGN_TRANSACTION_FEES"] = ("Fees & Charges", "Bank Fees"),
            ["BANK_FEES_OTHER_BANK_FEES"] = ("Fees & Charges", "Bank Fees"),
            // Food and drink
            ["FOOD_AND_DRINK_GROCERIES"] = ("Food & Dining", "Groceries"),
            ["FOOD_AND_DRINK_RESTAURANT"] = ("Food & Dining", "Restaurants"),
            ["FOOD_AND_DRINK_FAST_FOOD"] = ("Food & Dining", "Fast Food"),
            ["FOOD_AND_DRINK_COFFEE"] = ("Food & Dining", "Coffee Shops"),
            ["FOOD_AND_DRINK_BEER_WINE_AND_LIQUOR"] = ("Food & Dining", "Bars & Alcohol"),
            // Transportation
            ["TRANSPORTATION_GAS"] = ("Transportation", "Fuel"),
            ["TRANSPORTATION_PARKING"] = ("Transportation", "Parking & Tolls"),
            ["TRANSPORTATION_TOLLS"] = ("Transportation", "Parking & Tolls"),
            ["TRANSPORTATION_PUBLIC_TRANSIT"] = ("Transportation", "Public Transit"),
            ["TRANSPORTATION_TAXIS_AND_RIDE_SHARES"] = ("Transportation", "Ride Share & Taxi"),
            ["GENERAL_SERVICES_AUTOMOTIVE"] = ("Transportation", "Auto Service & Parts"),
            // Rent and utilities
            ["RENT_AND_UTILITIES_RENT"] = ("Housing", "Rent"),
            ["RENT_AND_UTILITIES_GAS_AND_ELECTRICITY"] = ("Bills & Utilities", "Electricity"),
            ["RENT_AND_UTILITIES_INTERNET_AND_CABLE"] = ("Bills & Utilities", "Internet"),
            ["RENT_AND_UTILITIES_TELEPHONE"] = ("Bills & Utilities", "Mobile Phone"),
            ["RENT_AND_UTILITIES_WATER"] = ("Bills & Utilities", "Water & Sewer"),
            ["RENT_AND_UTILITIES_SEWAGE_AND_WASTE_MANAGEMENT"] = ("Bills & Utilities", "Trash & Recycling"),
            // Shopping
            ["GENERAL_MERCHANDISE_CLOTHING_AND_ACCESSORIES"] = ("Shopping", "Clothing"),
            ["GENERAL_MERCHANDISE_ELECTRONICS"] = ("Shopping", "Electronics"),
            ["GENERAL_MERCHANDISE_ONLINE_MARKETPLACES"] = ("Shopping", "Online Shopping"),
            ["GENERAL_MERCHANDISE_BOOKSTORES_AND_NEWSSTANDS"] = ("Shopping", "Books"),
            ["GENERAL_MERCHANDISE_PET_SUPPLIES"] = ("Pets", "Pet Food & Supplies"),
            ["GENERAL_MERCHANDISE_GIFTS_AND_NOVELTIES"] = ("Gifts & Donations", "Gifts"),
            // Home
            ["HOME_IMPROVEMENT_FURNITURE"] = ("Housing", "Furnishings"),
            ["HOME_IMPROVEMENT_HARDWARE"] = ("Housing", "Home Improvement"),
            ["HOME_IMPROVEMENT_REPAIR_AND_MAINTENANCE"] = ("Housing", "Home Services"),
            // Medical and personal care
            ["MEDICAL_DENTAL_CARE"] = ("Health & Fitness", "Dentist"),
            ["MEDICAL_EYE_CARE"] = ("Health & Fitness", "Eyecare"),
            ["MEDICAL_PRIMARY_CARE"] = ("Health & Fitness", "Doctor"),
            ["MEDICAL_PHARMACIES_AND_SUPPLEMENTS"] = ("Health & Fitness", "Pharmacy"),
            ["MEDICAL_VETERINARY_SERVICES"] = ("Pets", "Veterinary"),
            ["PERSONAL_CARE_GYMS_AND_FITNESS_CENTERS"] = ("Health & Fitness", "Gym"),
            ["PERSONAL_CARE_HAIR_AND_BEAUTY"] = ("Personal Care", "Hair & Salon"),
            // Entertainment and travel
            ["ENTERTAINMENT_MUSIC_AND_AUDIO"] = ("Entertainment", "Music"),
            ["ENTERTAINMENT_TV_AND_MOVIES"] = ("Bills & Utilities", "TV & Streaming"),
            ["ENTERTAINMENT_VIDEO_GAMES"] = ("Entertainment", "Games"),
            ["ENTERTAINMENT_SPORTING_EVENTS_AMUSEMENT_PARKS_AND_MUSEUMS"] = ("Entertainment", "Movies & Events"),
            ["TRAVEL_FLIGHTS"] = ("Travel", "Air Travel"),
            ["TRAVEL_LODGING"] = ("Travel", "Hotel"),
            ["TRAVEL_RENTAL_CARS"] = ("Travel", "Rental Car"),
            // Services, government, giving
            ["GENERAL_SERVICES_CHILDCARE"] = ("Kids", "Childcare"),
            ["GENERAL_SERVICES_EDUCATION"] = ("Education", "Tuition"),
            ["GOVERNMENT_AND_NON_PROFIT_DONATIONS"] = ("Gifts & Donations", "Charity"),
            ["GOVERNMENT_AND_NON_PROFIT_TAX_PAYMENT"] = ("Taxes", "Federal Tax"),
        };

    private readonly Dictionary<string, long> _ids;

    private ProviderCategoryMap(Dictionary<string, long> ids) => _ids = ids;

    public int Count => _ids.Count;

    /// <summary>Resolves the map's targets against the household's categories (hidden ones are skipped).</summary>
    public static ProviderCategoryMap Build(IEnumerable<TransactionCategory> categories)
    {
        var list = categories.Where(c => !c.IsHidden).ToList();
        var groups = list.Where(c => c.ParentId is null).ToDictionary(c => c.Id, c => c.Name);
        var byPath = new Dictionary<(string, string), long>(PathComparer.Instance);
        foreach (var c in list.Where(c => c.ParentId is not null))
            if (groups.TryGetValue(c.ParentId!.Value, out var g)) byPath.TryAdd((g, c.Name), c.Id);

        var ids = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, target) in Plaid)
            if (byPath.TryGetValue(target, out var id)) ids[key] = id;
        return new ProviderCategoryMap(ids);
    }

    /// <summary>Hoard's category for a provider category, or null when there is no unambiguous match.</summary>
    public long? Resolve(string? providerCategory) =>
        providerCategory is not null && _ids.TryGetValue(providerCategory, out var id) ? id : null;

    private sealed class PathComparer : IEqualityComparer<(string, string)>
    {
        public static readonly PathComparer Instance = new();
        public bool Equals((string, string) a, (string, string) b) =>
            string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, string) p) =>
            HashCode.Combine(p.Item1.ToUpperInvariant(), p.Item2.ToUpperInvariant());
    }
}
