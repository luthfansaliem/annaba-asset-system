namespace AnnabaAsset.Domain.Entities;

/// <summary>
/// Monthly depreciation amounts (PRD FIN-001/003). Deterministic: the same inputs always give the same schedule, every amount has two decimals,
/// and the amounts add up to exactly cost − residual, so the asset ends its life at its residual value to the cent.
/// Convention: the first month of the schedule is the month the asset is put into use (a full month's charge).
/// </summary>
public static class DepreciationCalculator
{
    public static IReadOnlyList<decimal> Schedule(decimal cost, decimal residual, int lifeMonths, DepreciationMethod method)
    {
        if (method == DepreciationMethod.None || lifeMonths < 1 || cost <= 0) return [];
        residual = Math.Clamp(residual, 0, cost);
        var depreciable = cost - residual;
        var list = new List<decimal>(lifeMonths);
        switch (method)
        {
            case DepreciationMethod.StraightLine:
            {
                var monthly = Math.Round(depreciable / lifeMonths, 2, MidpointRounding.AwayFromZero);
                var sum = 0m;
                for (var i = 0; i < lifeMonths; i++)
                {
                    var amount = i == lifeMonths - 1 ? depreciable - sum : monthly; // the last month takes the rounding difference
                    list.Add(amount); sum += amount;
                }
                break;
            }
            case DepreciationMethod.DecliningBalance:
            {
                // double-declining balance: twice the straight-line rate on what is left, never below the residual, and the last month finishes the job
                var rate = 2m / lifeMonths; var book = cost;
                for (var i = 0; i < lifeMonths; i++)
                {
                    var amount = i == lifeMonths - 1 ? book - residual : Math.Min(Math.Round(book * rate, 2, MidpointRounding.AwayFromZero), book - residual);
                    amount = Math.Max(0, amount);
                    list.Add(amount); book -= amount;
                }
                break;
            }
        }
        return list;
    }

    /// <summary>First day of the month.</summary>
    public static DateOnly PeriodOf(DateOnly d) => new(d.Year, d.Month, 1);
    public static int MonthsBetween(DateOnly from, DateOnly to) => (to.Year - from.Year) * 12 + to.Month - from.Month;
}
