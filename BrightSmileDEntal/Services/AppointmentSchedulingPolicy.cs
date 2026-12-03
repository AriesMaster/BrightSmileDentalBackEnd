using System;

namespace BrightSmileDEntal.Services
{
    // Pure appointment scheduling rules; independent of HTTP and persistence.
    internal static class AppointmentSchedulingPolicy
    {
        internal const int AppointmentDurationMinutes = 30;

        internal static readonly TimeSpan OpeningTime =
            new(9, 0, 0);

        internal static readonly TimeSpan ClosingTime =
            new(17, 0, 0);

        internal static readonly TimeSpan SouthAfricaUtcOffset =
            TimeSpan.FromHours(2);

        internal static bool IsValidDate(DateTime date) =>
            IsValidDate(date, DateTime.UtcNow);

        // Explicit clock input makes boundary cases deterministic in tests.
        internal static bool IsValidDate(DateTime date, DateTime utcNow)
        {
            return date.Kind == DateTimeKind.Utc
                && date > utcNow
                && date <= utcNow.AddYears(2);
        }

        internal static bool IsWithinOperatingHours(
            DateTime appointmentDate)
        {
            if (appointmentDate.Kind != DateTimeKind.Utc)
                return false;

            // South Africa uses UTC+02:00 year-round.
            var southAfricanTime =
                appointmentDate.Add(SouthAfricaUtcOffset);

            // Monday to Friday only.
            if (southAfricanTime.DayOfWeek ==
                    DayOfWeek.Saturday ||
                southAfricanTime.DayOfWeek ==
                    DayOfWeek.Sunday)
            {
                return false;
            }

            // Only :00 and :30 appointment starts.
            if (southAfricanTime.Minute != 0 &&
                southAfricanTime.Minute != 30)
            {
                return false;
            }

            // No extra seconds or fractional seconds.
            if (southAfricanTime.Second != 0 ||
                southAfricanTime.Ticks %
                    TimeSpan.TicksPerSecond != 0)
            {
                return false;
            }

            var appointmentStart =
                southAfricanTime.TimeOfDay;

            var appointmentEnd =
                appointmentStart.Add(
                    TimeSpan.FromMinutes(
                        AppointmentDurationMinutes));

            return appointmentStart >= OpeningTime &&
                   appointmentEnd <= ClosingTime;
        }

        internal static bool IsActive(string status)
        {
            return status == "Pending"
                || status == "Confirmed";
        }
    }
}
