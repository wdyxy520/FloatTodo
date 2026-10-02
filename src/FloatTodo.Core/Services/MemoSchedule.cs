using FloatTodo.Core.Models;

namespace FloatTodo.Core.Services;

public static class MemoSchedule
{
    // Date-only deadlines last through the whole selected local day. Persist the
    // date itself so changing time zones does not change the selected date.
    public static DateTimeOffset? Deadline(Memo memo, TimeZoneInfo? zone = null)
    {
        if (memo.DueAt is { } instant) return instant;
        if (memo.DueDate is not { } date) return null;
        zone ??= TimeZoneInfo.Local;
        var end = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(end)) end = end.AddMinutes(1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(end, zone));
    }
}
