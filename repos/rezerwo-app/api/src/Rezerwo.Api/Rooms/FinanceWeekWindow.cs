using Rezerwo.Finance.Weeks;

namespace Rezerwo.Api.Rooms;

/// <summary>
/// Finance week of an office: Monday 06:00 local time (inclusive) to the next Monday 06:00 (exclusive).
/// </summary>
public static class FinanceWeekWindow
{
    private static readonly TimeOnly WeekStart = new(6, 0);

    public static (DateTime StartUtc, DateTime EndUtc) ForInstant(
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var date = DateOnly.FromDateTime(local.DateTime);
        // Bounds works on a calendar date, so Monday before 06:00 still belongs to the previous week.
        if (date.DayOfWeek == DayOfWeek.Monday && TimeOnly.FromDateTime(local.DateTime) < WeekStart)
            date = date.AddDays(-1);
        var (start, end) = FinanceWeek.Bounds(date, zone);
        // Convert each end separately: the week may contain a DST change.
        return (
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(start, DateTimeKind.Unspecified), zone),
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(end, DateTimeKind.Unspecified), zone)
        );
    }
}
