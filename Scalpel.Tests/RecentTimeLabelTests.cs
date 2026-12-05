using System;
using System.Globalization;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class RecentTimeLabelTests
    {
        private const string Today = "Today, {0}";
        private const string Yesterday = "Yesterday";
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // "Now" is 2026-12-05 16:30 local; opened times are built in local time and converted to UTC
        // the way RecentFiles stores them, so the tests hold in any time zone.
        private static readonly DateTime Now = new(2026, 12, 5, 16, 30, 0, DateTimeKind.Local);

        private static DateTime Utc(int y, int mo, int d, int h, int mi) =>
            new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Local).ToUniversalTime();

        private static string Format(DateTime? openedUtc, CultureInfo culture) =>
            RecentTimeLabel.Format(openedUtc, Now, culture, Today, Yesterday);

        [Fact]
        public void Null_IsBlank()
            => Assert.Equal("", Format(null, En));

        [Fact]
        public void Today_UsesTodayFormatWithShortTime()
            => Assert.Equal("Today, 14:02", Format(Utc(2026, 12, 5, 14, 2), Inv));

        [Fact]
        public void Today_ShortTimeFollowsCulture()
            => Assert.Equal("Today, 2:02 PM", Format(Utc(2026, 12, 5, 14, 2), En));

        [Fact]
        public void Yesterday_IsYesterdayText()
            => Assert.Equal("Yesterday", Format(Utc(2026, 12, 4, 23, 59), En));

        [Fact]
        public void JustAfterMidnightYesterday_IsYesterday()
            => Assert.Equal("Yesterday", Format(Utc(2026, 12, 4, 0, 1), En));

        [Fact]
        public void OlderSameYear_IsShortMonthAndDay()
            => Assert.Equal("Nov 28", Format(Utc(2026, 11, 28, 9, 0), En));

        [Fact]
        public void OlderSameYear_EarlyInYear()
            => Assert.Equal("Jan 2", Format(Utc(2026, 1, 2, 9, 0), En));

        [Fact]
        public void OlderYear_IsShortDate()
            => Assert.Equal("11/28/2025", Format(Utc(2025, 11, 28, 9, 0), En));

        [Fact]
        public void OlderSameYear_FollowsCultureOrder()
        {
            // Hebrew puts the day first ("d MMM").
            var he = CultureInfo.GetCultureInfo("he-IL");
            string label = Format(Utc(2026, 11, 28, 9, 0), he);
            Assert.StartsWith("28 ", label);
            Assert.Equal(new DateTime(2026, 11, 28).ToString("MMM", he), label.Substring(3));
        }

        [Fact]
        public void FutureTimestamp_FromClockSkew_IsTreatedAsToday()
            => Assert.Equal("Today, 18:00", Format(Utc(2026, 12, 5, 18, 0), Inv));

        [Fact]
        public void UnspecifiedKind_IsTreatedAsUtc()
        {
            var utc = Utc(2026, 12, 5, 14, 2);
            var unspecified = DateTime.SpecifyKind(utc, DateTimeKind.Unspecified);
            Assert.Equal("Today, 14:02", Format(unspecified, Inv));
        }
    }
}
