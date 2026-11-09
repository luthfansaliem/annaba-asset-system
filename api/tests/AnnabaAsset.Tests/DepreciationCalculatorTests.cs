using AnnabaAsset.Domain.Entities;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>The arithmetic behind depreciation, with no database: every schedule must add up to cost − residual to the cent.</summary>
public sealed class DepreciationCalculatorTests
{
    [Fact]
    public void Straight_line_spreads_the_depreciable_amount_evenly()
    {
        var s = DepreciationCalculator.Schedule(12_000_000m, 0m, 12, DepreciationMethod.StraightLine);
        Assert.Equal(12, s.Count); Assert.All(s, a => Assert.Equal(1_000_000m, a)); Assert.Equal(12_000_000m, s.Sum());
        var withResidual = DepreciationCalculator.Schedule(1_000_000m, 100_000m, 12, DepreciationMethod.StraightLine);
        Assert.All(withResidual, a => Assert.Equal(75_000m, a)); Assert.Equal(900_000m, withResidual.Sum());
    }

    [Fact]
    public void Straight_line_puts_the_rounding_difference_in_the_last_month()
    {
        var s = DepreciationCalculator.Schedule(100_000m, 0m, 3, DepreciationMethod.StraightLine);
        Assert.Equal([33_333.33m, 33_333.33m, 33_333.34m], s.ToArray()); Assert.Equal(100_000m, s.Sum());
        foreach (var (cost, resid, life) in new[] { (999_999.99m, 12_345.67m, 7), (5_000_000m, 0m, 48), (123.45m, 0.45m, 11), (1m, 0m, 1200) })
        {
            var x = DepreciationCalculator.Schedule(cost, resid, life, DepreciationMethod.StraightLine);
            Assert.Equal(cost - resid, x.Sum()); Assert.All(x, a => Assert.True(a >= 0)); Assert.All(x, a => Assert.Equal(a, Math.Round(a, 2)));
        }
    }

    [Fact]
    public void Declining_balance_front_loads_never_goes_below_residual_and_finishes_exactly()
    {
        var s = DepreciationCalculator.Schedule(12_000_000m, 1_200_000m, 24, DepreciationMethod.DecliningBalance);
        Assert.Equal(24, s.Count); Assert.Equal(1_000_000m, s[0]);                                   // 12,000,000 × 2/24
        Assert.Equal(12_000_000m - 1_200_000m, s.Sum());                                              // ends exactly at the residual value
        for (var i = 1; i < s.Count - 1; i++) Assert.True(s[i] <= s[i - 1]);                          // charges shrink as the book value falls
        var book = 12_000_000m; foreach (var a in s) { book -= a; Assert.True(book >= 1_200_000m); }
        Assert.Equal(1_200_000m, book);
        // an asset worth little still ends at its residual
        var tiny = DepreciationCalculator.Schedule(10m, 9.99m, 6, DepreciationMethod.DecliningBalance);
        Assert.Equal(0.01m, tiny.Sum());
    }

    [Fact]
    public void No_method_zero_cost_or_zero_life_gives_no_schedule_and_residual_is_capped_at_cost()
    {
        Assert.Empty(DepreciationCalculator.Schedule(1000m, 0m, 12, DepreciationMethod.None));
        Assert.Empty(DepreciationCalculator.Schedule(0m, 0m, 12, DepreciationMethod.StraightLine));
        Assert.Empty(DepreciationCalculator.Schedule(1000m, 0m, 0, DepreciationMethod.StraightLine));
        Assert.Equal(0m, DepreciationCalculator.Schedule(1000m, 5000m, 4, DepreciationMethod.StraightLine).Sum()); // residual can't exceed cost
    }

    [Fact]
    public void Periods_are_whole_months()
    {
        Assert.Equal(new DateOnly(2026, 3, 1), DepreciationCalculator.PeriodOf(new DateOnly(2026, 3, 29)));
        Assert.Equal(14, DepreciationCalculator.MonthsBetween(new DateOnly(2025, 1, 1), new DateOnly(2026, 3, 31)));
        Assert.Equal(0, DepreciationCalculator.MonthsBetween(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
    }
}
