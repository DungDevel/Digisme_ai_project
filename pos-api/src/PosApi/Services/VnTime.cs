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
            var vn = TimeZoneInfo.ConvertTimeFromUtc(dt, Zone);
            return DateTime.SpecifyKind(vn, DateTimeKind.Unspecified);
        }

        public static DateTime ToUtcTime(DateTime vnTime)
        {
            var dt = DateTime.SpecifyKind(vnTime, DateTimeKind.Unspecified);
            var utc = TimeZoneInfo.ConvertTimeToUtc(dt, Zone);
            return DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        }

        public static DateTime StartOfVnDayUtc(DateTime date)
        {
            var vnDate = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
            return ToUtcTime(vnDate);
        }

        public static DateTime EndOfVnDayUtc(DateTime date)
        {
            var vnDate = DateTime.SpecifyKind(date.Date.AddDays(1), DateTimeKind.Unspecified);
            return ToUtcTime(vnDate);
        }

        public static DateTime ToVnDate(DateTime utc)
        {
            return DateTime.SpecifyKind(ToVnTime(utc).Date, DateTimeKind.Unspecified);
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
