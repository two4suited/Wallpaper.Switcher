namespace Wallpaper.Core;

/// <summary>How often the wallpaper changes, and whether a change is due.</summary>
public readonly record struct ChangeSchedule
{
    private const int Day = 24;

    // The app only looks now and then, and a change is stamped after its download. Without some slack, a look
    // one interval later would find it a few seconds short and wait for the next.
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(5);

    /// <summary>Anything that isn't a positive number of hours means daily.</summary>
    public ChangeSchedule(int hours) => Hours = hours > 0 ? hours : Day;

    /// <summary>What Settings offers.</summary>
    public static IReadOnlyList<int> Choices { get; } = [1, 3, Day, 7 * Day];

    public int Hours { get; }

    public bool IsShorterThanADay => Hours < Day;

    public bool IsLongerThanADay => Hours > Day;

    public static string Label(int hours) => hours switch
    {
        1 => "Every hour",
        Day => "Every day",
        7 * Day => "Every week",
        _ => $"Every {hours} hours",
    };

    /// <summary>
    /// Judged from the clock, not from time the app has been running, so a change that came due during sleep is
    /// still due on waking. A day or more counts in calendar days.
    /// </summary>
    public bool IsDue(AppState state, DateTimeOffset now, DateOnly today)
    {
        if (IsShorterThanADay)
        {
            // A last change in the future means the clock was set back.
            return state.ChangedAt is not { } at || now < at || now - at >= TimeSpan.FromHours(Hours) - Slack;
        }

        if (state.ChangedOn is not { } on)
        {
            return true;
        }

        var passed = today.DayNumber - on.DayNumber;
        // A last change in the future means the clock was set back. Over longer intervals, one day of that is more
        // likely travel west across midnight, and no reason to change early.
        return passed < (IsLongerThanADay ? -1 : 0) || passed >= (Hours - 1L) / Day + 1;
    }
}
