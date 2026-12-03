using BrightSmileDEntal.Services;
using Xunit;

namespace BrightSmileDEntal.Tests;

public class AppointmentSchedulingPolicyTests
{
    private static readonly DateTime Now = new(2030, 1, 7, 8, 0, 0, DateTimeKind.Utc);

    // 7 January 2030 is Monday. Local time is UTC+02:00.
    [Theory]
    [InlineData(7, 7, 0, true)]   // 09:00 opening
    [InlineData(7, 7, 30, true)]
    [InlineData(7, 14, 30, true)] // 16:30 final slot
    [InlineData(7, 6, 30, false)]
    [InlineData(7, 15, 0, false)] // 17:00 closing
    [InlineData(7, 8, 15, false)]
    [InlineData(11, 8, 0, true)]  // Friday
    [InlineData(12, 8, 0, false)] // Saturday
    [InlineData(13, 8, 0, false)] // Sunday
    public void OperatingHours_EnforceWeekdaysAndHalfHourSlots(
        int day, int hour, int minute, bool expected)
    {
        var date = new DateTime(2030, 1, day, hour, minute, 0, DateTimeKind.Utc);
        Assert.Equal(expected, AppointmentSchedulingPolicy.IsWithinOperatingHours(date));
    }

    [Fact]
    public void OperatingHours_RejectSecondsAndFractionalSeconds()
    {
        Assert.False(AppointmentSchedulingPolicy.IsWithinOperatingHours(Now.AddSeconds(1)));
        Assert.False(AppointmentSchedulingPolicy.IsWithinOperatingHours(Now.AddTicks(1)));
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void DateRules_RejectNonUtcValues(DateTimeKind kind)
    {
        var date = DateTime.SpecifyKind(Now.AddDays(1), kind);
        Assert.False(AppointmentSchedulingPolicy.IsValidDate(date, Now));
        Assert.False(AppointmentSchedulingPolicy.IsWithinOperatingHours(date));
    }

    [Fact]
    public void BookingDate_MustBeStrictlyInTheFuture()
    {
        Assert.False(AppointmentSchedulingPolicy.IsValidDate(Now.AddTicks(-1), Now));
        Assert.False(AppointmentSchedulingPolicy.IsValidDate(Now, Now));
        Assert.True(AppointmentSchedulingPolicy.IsValidDate(Now.AddTicks(1), Now));
    }

    [Fact]
    public void BookingDate_HasInclusiveTwoYearLimit()
    {
        Assert.True(AppointmentSchedulingPolicy.IsValidDate(Now.AddYears(2), Now));
        Assert.False(AppointmentSchedulingPolicy.IsValidDate(Now.AddYears(2).AddTicks(1), Now));
    }

    [Theory]
    [InlineData("Pending", true)]
    [InlineData("Confirmed", true)]
    [InlineData("Cancelled", false)]
    [InlineData("Completed", false)]
    [InlineData("Rejected", false)]
    [InlineData("pending", false)]
    [InlineData("", false)]
    public void ActiveStatus_OnlyIncludesPendingAndConfirmed(string status, bool expected)
    {
        Assert.Equal(expected, AppointmentSchedulingPolicy.IsActive(status));
    }
}
