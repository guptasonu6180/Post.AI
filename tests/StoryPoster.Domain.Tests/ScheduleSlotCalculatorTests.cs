using StoryPoster.Domain.Services;

namespace StoryPoster.Domain.Tests;

public class ScheduleSlotCalculatorTests
{
    [Fact]
    public void GenerateSlots_ConvertsIstTimesToExpectedUtc()
    {
        var start = new DateOnly(2027, 1, 1);
        var times = new[] { new TimeOnly(20, 0), new TimeOnly(10, 0) }; // intentionally unsorted

        var slots = ScheduleSlotCalculator.GenerateSlots(start, times, partCount: 4, "Asia/Kolkata");

        Assert.Equal(4, slots.Count);

        // Day 1 10:00 IST == 04:30 UTC
        Assert.Equal(new DateTime(2027, 1, 1, 10, 0, 0), slots[0].LocalDateTime);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 4, 30, 0, TimeSpan.Zero), slots[0].UtcDateTime);

        // Day 1 20:00 IST == 14:30 UTC
        Assert.Equal(new DateTime(2027, 1, 1, 20, 0, 0), slots[1].LocalDateTime);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 14, 30, 0, TimeSpan.Zero), slots[1].UtcDateTime);

        // Day 2 10:00 IST & 20:00 IST
        Assert.Equal(new DateTime(2027, 1, 2, 10, 0, 0), slots[2].LocalDateTime);
        Assert.Equal(new DateTime(2027, 1, 2, 20, 0, 0), slots[3].LocalDateTime);
    }

    [Fact]
    public void GenerateSlots_DeduplicatesPostingTimes()
    {
        var start = new DateOnly(2027, 1, 1);
        var times = new[] { new TimeOnly(10, 0), new TimeOnly(10, 0) };

        var slots = ScheduleSlotCalculator.GenerateSlots(start, times, partCount: 2, "Asia/Kolkata");

        Assert.Equal(new DateTime(2027, 1, 1, 10, 0, 0), slots[0].LocalDateTime);
        Assert.Equal(new DateTime(2027, 1, 2, 10, 0, 0), slots[1].LocalDateTime);
    }

    [Fact]
    public void GenerateSlots_InvalidInputs_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScheduleSlotCalculator.GenerateSlots(new DateOnly(2027, 1, 1), [new TimeOnly(10, 0)], 0));

        Assert.Throws<ArgumentException>(() =>
            ScheduleSlotCalculator.GenerateSlots(new DateOnly(2027, 1, 1), [], 3));
    }
}
