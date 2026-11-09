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

    [Theory]
    [InlineData(FiscalGroup.Group1, 48)] [InlineData(FiscalGroup.Group2, 96)] [InlineData(FiscalGroup.Group3, 192)] [InlineData(FiscalGroup.Group4, 240)]
    [InlineData(FiscalGroup.BuildingPermanent, 240)] [InlineData(FiscalGroup.BuildingNonPermanent, 120)]
    public void Fiscal_schedules_run_for_the_groups_life_and_add_up_to_the_cost_exactly(FiscalGroup group, int months)
    {
        foreach (var cost in new[] { 48_000_000m, 1_000_000.01m, 123.45m })
        {
            var sl = DepreciationCalculator.FiscalSchedule(cost, group, DepreciationMethod.StraightLine);
            Assert.Equal(months, sl.Count); Assert.Equal(cost, sl.Sum()); Assert.All(sl, a => Assert.True(a >= 0));
            if (!DepreciationCalculator.IsBuilding(group))
            {
                var db = DepreciationCalculator.FiscalSchedule(cost, group, DepreciationMethod.DecliningBalance);
                Assert.Equal(months, db.Count); Assert.Equal(cost, db.Sum()); Assert.All(db, a => Assert.True(a >= 0));
            }
        }
    }

    [Fact]
    public void Fiscal_declining_balance_charges_double_the_straight_line_rate_on_the_balance_each_year()
    {
        var s = DepreciationCalculator.FiscalSchedule(48_000_000m, FiscalGroup.Group1, DepreciationMethod.DecliningBalance);   // 50% a year over 4 years
        decimal Year(int y) => s.Skip((y - 1) * 12).Take(12).Sum();
        Assert.Equal(24_000_000m, Year(1)); Assert.Equal(12_000_000m, Year(2)); Assert.Equal(6_000_000m, Year(3)); Assert.Equal(6_000_000m, Year(4));   // the last year takes what is left
        Assert.All(s.Take(12), a => Assert.Equal(2_000_000m, a));
        var g2 = DepreciationCalculator.FiscalSchedule(80_000_000m, FiscalGroup.Group2, DepreciationMethod.DecliningBalance);  // 25% a year
        Assert.Equal(20_000_000m, g2.Take(12).Sum()); Assert.Equal(15_000_000m, g2.Skip(12).Take(12).Sum());
    }

    [Fact]
    public void Buildings_are_straight_line_only_and_unusable_inputs_give_no_schedule()
    {
        Assert.Empty(DepreciationCalculator.FiscalSchedule(1_000_000m, FiscalGroup.BuildingPermanent, DepreciationMethod.DecliningBalance));
        Assert.Empty(DepreciationCalculator.FiscalSchedule(1_000_000m, FiscalGroup.None, DepreciationMethod.StraightLine));
        Assert.Empty(DepreciationCalculator.FiscalSchedule(0m, FiscalGroup.Group1, DepreciationMethod.StraightLine));
        Assert.Empty(DepreciationCalculator.FiscalSchedule(1_000_000m, FiscalGroup.Group1, DepreciationMethod.None));
        Assert.Equal(Math.Round(1_000_000m / 120, 2), DepreciationCalculator.FiscalSchedule(1_000_000m, FiscalGroup.BuildingNonPermanent, DepreciationMethod.StraightLine)[0]);
    }
}
