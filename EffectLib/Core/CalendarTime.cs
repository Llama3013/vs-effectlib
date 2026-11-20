using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace EffectLib
{
    public enum EnumCalendarUnit
    {
        Minutes,
        Hours,
        Days,
        Months,
        Years,
    }

    /// <summary>
    /// In-game calendar time for effects with <c>calendarTime</c>: unit conversion, the real-time
    /// equivalent at the current speed of time, and display text.
    /// </summary>
    public static class CalendarTime
    {
        // Vanilla's defaults, for when no world calendar is up yet (e.g. while assets load).
        private const float DefaultHoursPerDay = 24f;
        private const int DefaultDaysPerMonth = 9;
        private const int MonthsPerYear = 12;
        private const float DefaultSpeedOfTime = 60f;
        private const float DefaultCalendarSpeedMul = 0.5f;

        // Only the calendar's settings are read through this, which match on client and server. The
        // current time comes from each side's own world, since singleplayer runs both in one process.
        internal static ICoreAPI Api { get; set; }

        private static IGameCalendar Calendar => Api?.World?.Calendar;

        public static double HoursPer(EnumCalendarUnit unit)
        {
            IGameCalendar cal = Calendar;
            double hoursPerDay = cal?.HoursPerDay ?? DefaultHoursPerDay;
            return unit switch
            {
                EnumCalendarUnit.Minutes => 1.0 / 60.0,
                EnumCalendarUnit.Hours => 1.0,
                EnumCalendarUnit.Days => hoursPerDay,
                EnumCalendarUnit.Months => hoursPerDay * (cal?.DaysPerMonth ?? DefaultDaysPerMonth),
                _ => hoursPerDay * (cal?.DaysPerYear ?? DefaultDaysPerMonth * MonthsPerYear),
            };
        }

        public static double ToHours(double amount, EnumCalendarUnit unit) => amount * HoursPer(unit);

        // Real seconds one in-game hour takes right now - 120 at vanilla's 48 minute day. Sleeping
        // speeds time up, so this is only an estimate of how long a calendar effect will last.
        public static double RealSecondsPerHour
        {
            get
            {
                IGameCalendar cal = Calendar;
                double speed =
                    (cal?.SpeedOfTime ?? DefaultSpeedOfTime) * (cal?.CalendarSpeedMul ?? DefaultCalendarSpeedMul);
                return 3600.0 / Math.Max(speed, 0.001);
            }
        }

        public static int ToRealSeconds(double hours) =>
            (int)Math.Clamp(Math.Round(hours * RealSecondsPerHour), 1, int.MaxValue);

        public static double FromRealSeconds(double seconds) => seconds / RealSecondsPerHour;

        // e.g. "3 days", "1.5 hours" - in the unit the effect was written in.
        public static string Describe(double hours, EnumCalendarUnit unit)
        {
            double amount = hours / HoursPer(unit);
            string key = unit.ToString().ToLowerInvariant();
            if (Math.Abs(amount - 1.0) < 0.005)
                key = key.TrimEnd('s');
            return Lang.Get("effectlib:calendar-" + key, amount.ToString("0.##"));
        }

        // A short countdown for the HUD and /efflib list, e.g. "2d 5h", "5h 12m", "12m".
        public static string Countdown(double hours)
        {
            long minutes = (long)Math.Ceiling(Math.Max(0, hours) * 60);
            double hoursPerDay = HoursPer(EnumCalendarUnit.Days);
            long minutesPerDay = Math.Max(1, (long)Math.Round(hoursPerDay * 60));

            long days = minutes / minutesPerDay;
            long hoursLeft = minutes % minutesPerDay / 60;
            long minutesLeft = minutes % 60;

            if (days > 0)
                return Lang.Get("effectlib:countdown-days", days, hoursLeft);
            if (hoursLeft > 0)
                return Lang.Get("effectlib:countdown-hours", hoursLeft, minutesLeft.ToString("00"));
            return Lang.Get("effectlib:countdown-minutes", minutesLeft);
        }
    }
}
