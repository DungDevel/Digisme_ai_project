using System;
using Xunit;
using PosApi.Services;

namespace PosApi.Tests;

public class VnTimeTimezoneTests
{
    [Fact]
    public void Test_VnTime_Conversions_And_Boundaries()
    {
        // 17:30 UTC on day D is 00:30 VN time on day D+1
        var utcOrderTime = new DateTime(2026, 12, 1, 17, 30, 0, DateTimeKind.Utc);
        var vnTime = VnTime.ToVnTime(utcOrderTime);
        Assert.Equal(2, vnTime.Day);
        Assert.Equal(0, vnTime.Hour);
        Assert.Equal(30, vnTime.Minute);
        Assert.Equal(DayOfWeek.Wednesday, vnTime.DayOfWeek);

        // Start of VN day for Dec 2, 2026 in UTC should be Dec 1, 2026 17:00:00 UTC
        var startUtc = VnTime.StartOfVnDayUtc(new DateTime(2026, 12, 2, 0, 0, 0));
        Assert.Equal(new DateTime(2026, 12, 1, 17, 0, 0, DateTimeKind.Utc), startUtc);

        // End of VN day (start of next VN day)
        var endUtc = VnTime.EndOfVnDayUtc(new DateTime(2026, 12, 2, 0, 0, 0));
        Assert.Equal(new DateTime(2026, 12, 2, 17, 0, 0, DateTimeKind.Utc), endUtc);

        // 23:30 VN time on Dec 2 = 16:30 UTC on Dec 2
        var utcLateOrder = new DateTime(2026, 12, 2, 16, 30, 0, DateTimeKind.Utc);
        var vnLate = VnTime.ToVnTime(utcLateOrder);
        Assert.Equal(23, vnLate.Hour);
        Assert.Equal(30, vnLate.Minute);
        Assert.Equal(2, vnLate.Day);
    }
}
