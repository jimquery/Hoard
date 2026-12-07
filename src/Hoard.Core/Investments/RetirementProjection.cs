namespace Hoard.Core.Investments;

public sealed record RetirementInputs(
    decimal CurrentValue,
    decimal MonthlyContribution,
    int CurrentAge,
    int RetirementAge,
    int EndAge,
    decimal AnnualSpending,
    // Share of the portfolio in stocks (0–1); the rest in bonds and cash.
    decimal EquityShare,
    decimal CashShare = 0m,
    int Paths = 2000,
    int Seed = 20261206);

public sealed record ProjectionYear(int Age, int Year, decimal P10, decimal P50, decimal P90);

public sealed record RetirementResult(
    IReadOnlyList<ProjectionYear> Years,
    // Share of simulated paths that still had money at EndAge.
    decimal SuccessRate,
    decimal MedianAtRetirement,
    decimal P10AtRetirement,
    decimal P90AtRetirement,
    decimal ExpectedRealReturn,
    decimal Volatility,
    // A starting withdrawal rate at retirement (spending ÷ median balance).
    decimal? WithdrawalRate);

/// <summary>
/// Monte Carlo projection in today's dollars (returns are real, after inflation): each path draws a yearly return
/// from a normal distribution whose mean and spread follow the stock/bond/cash mix, adds the contributions until
/// retirement and takes the spending after. Long-run real-return assumptions: stocks 5% (σ 17%), bonds 2% (σ 7%),
/// cash 0.5% (σ 1%), stocks and bonds treated as uncorrelated. It shows a range, not a forecast.
/// </summary>
public static class RetirementProjection
{
    public const double StockReturn = 0.05, StockVol = 0.17, BondReturn = 0.02, BondVol = 0.07, CashReturn = 0.005, CashVol = 0.01;

    public static RetirementResult Run(RetirementInputs i)
    {
        var eq = (double)Math.Clamp(i.EquityShare, 0m, 1m);
        var cash = Math.Min((double)Math.Clamp(i.CashShare, 0m, 1m), 1 - eq);
        var bond = Math.Max(0, 1 - eq - cash);
        var mean = eq * StockReturn + bond * BondReturn + cash * CashReturn;
        var vol = Math.Sqrt(Math.Pow(eq * StockVol, 2) + Math.Pow(bond * BondVol, 2) + Math.Pow(cash * CashVol, 2));

        var years = Math.Max(1, i.EndAge - i.CurrentAge);
        var rng = new Random(i.Seed);
        var paths = Math.Max(100, i.Paths);
        var balances = new double[years + 1, paths];
        var survived = 0;
        for (var p = 0; p < paths; p++)
        {
            var b = (double)i.CurrentValue;
            balances[0, p] = b;
            var alive = true;
            for (var y = 1; y <= years; y++)
            {
                var age = i.CurrentAge + y;
                var r = mean + vol * Gaussian(rng);
                b *= 1 + r;
                if (age <= i.RetirementAge) b += (double)i.MonthlyContribution * 12;
                else b -= (double)i.AnnualSpending;
                if (b <= 0) { b = 0; alive = false; }
                balances[y, p] = b;
            }
            if (alive) survived++;
        }

        var result = new List<ProjectionYear>(years + 1);
        decimal med = 0, p10 = 0, p90 = 0;
        for (var y = 0; y <= years; y++)
        {
            var row = new double[paths];
            for (var p = 0; p < paths; p++) row[p] = balances[y, p];
            Array.Sort(row);
            var point = new ProjectionYear(i.CurrentAge + y, DateTime.Today.Year + y, (decimal)Math.Round(row[(int)(paths * 0.1)]),
                (decimal)Math.Round(row[paths / 2]), (decimal)Math.Round(row[(int)(paths * 0.9)]));
            result.Add(point);
            if (i.CurrentAge + y == Math.Clamp(i.RetirementAge, i.CurrentAge, i.EndAge)) { med = point.P50; p10 = point.P10; p90 = point.P90; }
        }
        return new RetirementResult(result, (decimal)survived / paths, med, p10, p90, (decimal)Math.Round(mean, 4), (decimal)Math.Round(vol, 4),
            med > 0 ? Math.Round(i.AnnualSpending / med, 4) : null);
    }

    private static double Gaussian(Random rng)
    {
        var u1 = 1.0 - rng.NextDouble();
        var u2 = rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
