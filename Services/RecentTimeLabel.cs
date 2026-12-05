using System;
using System.Globalization;

namespace Scalpel.Services
{
    /// <summary>
    /// The "last opened" label under a recent file on Home: "Today, 14:02", "Yesterday", "Nov 28",
    /// or a short date for an older year. WPF-free: the localized "Today, {0}" format and the
    /// "Yesterday" text are passed in.
    /// </summary>
    public static class RecentTimeLabel
    {
        /// <param name="openedUtc">When the file was opened (UTC; an unspecified kind is read as UTC). Null gives "".</param>
        /// <param name="nowLocal">The current local time.</param>
        /// <param name="culture">Formats the time, the month name and the short date.</param>
        /// <param name="todayFormat">A format with one placeholder for the short time, e.g. "Today, {0}".</param>
        /// <param name="yesterdayText">The text for yesterday.</param>
        public static string Format(DateTime? openedUtc, DateTime nowLocal, CultureInfo culture,
            string todayFormat, string yesterdayText)
        {
            if (openedUtc is not DateTime opened) return "";
            if (opened.Kind == DateTimeKind.Unspecified) opened = DateTime.SpecifyKind(opened, DateTimeKind.Utc);
            var local = opened.ToLocalTime();
            var day = local.Date;
            var today = nowLocal.Date;

            // A timestamp a little in the future (clock change) still reads as today.
            if (day >= today)
                return string.Format(culture, todayFormat, local.ToString("t", culture));
            if (day == today.AddDays(-1))
                return yesterdayText;
            if (local.Year == nowLocal.Year)
            {
                // The culture's month-day order, with the abbreviated month ("Nov 28", "28 nov").
                string pattern = culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
                return local.ToString(pattern, culture);
            }
            return local.ToString("d", culture);
        }
    }
}
