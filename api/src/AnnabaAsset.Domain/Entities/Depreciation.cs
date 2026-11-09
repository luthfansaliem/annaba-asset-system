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

    /// <summary>
    /// Fiscal (tax) schedule in months, from the group's useful life: 4, 8, 16 and 20 years for groups 1–4, 20 years for permanent buildings and 10 for the rest. There is no residual value.
    /// Straight line spreads the cost evenly. Declining balance charges twice the straight-line rate (50%, 25%, 12.5%, 10%) on the balance at the start of each year, spread over that year's
    /// months, and the last year takes whatever is left. Amounts have two decimals and add up to exactly the cost.
    /// </summary>
    public static IReadOnlyList<decimal> FiscalSchedule(decimal cost, FiscalGroup group, DepreciationMethod method)
    {
        var years = FiscalYears(group);
        if (years == 0 || cost <= 0 || method is not (DepreciationMethod.StraightLine or DepreciationMethod.DecliningBalance)) return [];
        if (method == DepreciationMethod.DecliningBalance && IsBuilding(group)) return [];
        var months = years * 12; var list = new List<decimal>(months); var book = cost;
        if (method == DepreciationMethod.StraightLine)
        {
            var monthly = Math.Round(cost / months, 2, MidpointRounding.AwayFromZero); var sum = 0m;
            for (var i = 0; i < months; i++) { var a = i == months - 1 ? cost - sum : monthly; list.Add(a); sum += a; }
            return list;
        }
        var rate = 2m / years;
        for (var y = 1; y <= years; y++)
        {
            var yearly = y == years ? book : Math.Round(book * rate, 2, MidpointRounding.AwayFromZero);
            var perMonth = Math.Round(yearly / 12, 2, MidpointRounding.AwayFromZero); var sum = 0m;
            for (var m = 1; m <= 12; m++) { var a = m == 12 ? yearly - sum : perMonth; list.Add(a); sum += a; }
            book -= yearly;
        }
        return list;
    }

    public static int FiscalYears(FiscalGroup g) => g switch { FiscalGroup.Group1 => 4, FiscalGroup.Group2 => 8, FiscalGroup.Group3 => 16, FiscalGroup.Group4 => 20, FiscalGroup.BuildingPermanent => 20, FiscalGroup.BuildingNonPermanent => 10, _ => 0 };
    public static bool IsBuilding(FiscalGroup g) => g is FiscalGroup.BuildingPermanent or FiscalGroup.BuildingNonPermanent;

    /// <summary>First day of the month.</summary>
    public static DateOnly PeriodOf(DateOnly d) => new(d.Year, d.Month, 1);
    public static int MonthsBetween(DateOnly from, DateOnly to) => (to.Year - from.Year) * 12 + to.Month - from.Month;
}
