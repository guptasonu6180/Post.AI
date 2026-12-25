namespace StoryPoster.Domain.Services;

public readonly record struct ScheduledSlot(DateTime LocalDateTime, DateTimeOffset UtcDateTime);

public static class ScheduleSlotCalculator
{
    public const string DefaultTimeZoneId = "Asia/Kolkata";

    public static TimeZoneInfo ResolveTimeZone(string timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException) when (timeZoneId == "Asia/Kolkata")
        {
            return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }
        catch (TimeZoneNotFoundException) when (timeZoneId == "India Standard Time")
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        }
    }

    public static IReadOnlyList<ScheduledSlot> GenerateSlots(
        DateOnly startDateLocal,
        IReadOnlyList<TimeOnly> postingTimesLocal,
        int partCount,
        string timeZoneId = DefaultTimeZoneId)
    {
        if (partCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(partCount), "Part count must be greater than zero.");

        if (postingTimesLocal.Count == 0)
            throw new ArgumentException("At least one posting time is required.", nameof(postingTimesLocal));

        var orderedTimes = postingTimesLocal.Distinct().OrderBy(t => t).ToArray();
        var timeZone = ResolveTimeZone(timeZoneId);
        var slots = new List<ScheduledSlot>(partCount);

        var currentDate = startDateLocal;
        while (slots.Count < partCount)
        {
            foreach (var time in orderedTimes)
            {
                if (slots.Count >= partCount)
                    break;

                var localDateTime = currentDate.ToDateTime(time, DateTimeKind.Unspecified);
                var offset = timeZone.GetUtcOffset(localDateTime);
                var localWithOffset = new DateTimeOffset(localDateTime, offset);
                slots.Add(new ScheduledSlot(localDateTime, localWithOffset.ToUniversalTime()));
            }

            currentDate = currentDate.AddDays(1);
        }

        return slots;
    }
}
