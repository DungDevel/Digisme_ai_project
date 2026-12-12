using System;

namespace PosApi.Services
{
    public static class VnTime
    {
        public static TimeZoneInfo Zone { get; } = GetVnTimeZone();

        private static TimeZoneInfo GetVnTimeZone()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
            }
            catch
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Không tìm thấy múi giờ Việt Nam ('Asia/Ho_Chi_Minh' hoặc 'SE Asia Standard Time') trên hệ thống.", ex);
                }
            }
        }

        public static DateTime ToVnTime(DateTime utc)
        {
            var dt = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            return TimeZoneInfo.ConvertTimeFromUtc(dt, Zone);
        }

        public static DateTime ToUtcTime(DateTime vnTime)
        {
            var dt = DateTime.SpecifyKind(vnTime, DateTimeKind.Unspecified);
            return TimeZoneInfo.ConvertTimeToUtc(dt, Zone);
        }

        public static DateTime StartOfVnDayUtc(DateTime date)
        {
            var vnDate = date.Date;
            return ToUtcTime(vnDate);
        }

        public static DateTime EndOfVnDayUtc(DateTime date)
        {
            var vnDate = date.Date.AddDays(1);
            return ToUtcTime(vnDate);
        }

        public static DateTime ToVnDate(DateTime utc)
        {
            return ToVnTime(utc).Date;
        }

        public static int ToVnHour(DateTime utc)
        {
            return ToVnTime(utc).Hour;
        }

        public static DayOfWeek ToVnDayOfWeek(DateTime utc)
        {
            return ToVnTime(utc).DayOfWeek;
        }

        public static DateTime StartOfVnWeekUtc(DateTime utc)
        {
            var vnNow = ToVnTime(utc);
            int diff = (7 + (vnNow.DayOfWeek - DayOfWeek.Monday)) % 7;
            var startOfVnWeek = vnNow.Date.AddDays(-diff);
            return ToUtcTime(startOfVnWeek);
        }

        public static DateTime StartOfVnMonthUtc(DateTime utc)
        {
            var vnNow = ToVnTime(utc);
            var startOfVnMonth = new DateTime(vnNow.Year, vnNow.Month, 1);
            return ToUtcTime(startOfVnMonth);
        }
    }
}
