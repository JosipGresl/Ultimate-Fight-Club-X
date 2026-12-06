using Ultimate_Fight_Club_X.Helpers;

namespace UfcX.Tests;

public class FeeStatusTests
{
    private static readonly DateTime Today = new(2026, 11, 15);

    [Fact]
    public void No_payment_gives_NoPayment()
    {
        Assert.Equal(FeeState.NoPayment, FeeStatus.Get(null, Today));
    }

    [Theory]
    [InlineData(-30, FeeState.Overdue)]
    [InlineData(-1, FeeState.Overdue)]   // expired yesterday
    [InlineData(0, FeeState.DueSoon)]    // still valid today
    [InlineData(1, FeeState.DueSoon)]
    [InlineData(7, FeeState.DueSoon)]    // last day of the due-soon window
    [InlineData(8, FeeState.Paid)]
    [InlineData(365, FeeState.Paid)]
    public void Status_depends_on_days_until_expiry(int daysFromToday, FeeState expected)
    {
        var validUntil = Today.AddDays(daysFromToday);

        Assert.Equal(expected, FeeStatus.Get(validUntil, Today));
    }

    [Fact]
    public void Time_of_day_is_ignored()
    {
        var validUntil = Today.AddHours(1);
        var now = Today.AddHours(20);

        Assert.Equal(FeeState.DueSoon, FeeStatus.Get(validUntil, now));
    }

    [Fact]
    public void States_are_ordered_so_problems_come_first()
    {
        // The fees screen sorts by this order.
        Assert.True(FeeState.Overdue < FeeState.NoPayment);
        Assert.True(FeeState.NoPayment < FeeState.DueSoon);
        Assert.True(FeeState.DueSoon < FeeState.Paid);
    }
}