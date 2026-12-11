using System.Globalization;
using TrafficChecker.Models;

namespace TrafficChecker.Services;

public enum CommuteAlertType
{
    None,
    MorningToWork,
    EveningToHome
}

/// <summary>
/// Evaluates whether a scheduled morning or evening commute alert should fire at the given local time,
/// ensuring each alert fires at most once per calendar date.
/// </summary>
public sealed class CommuteAlertScheduler
{
    private DateOnly? _lastMorningTriggeredDate;
    private DateOnly? _lastEveningTriggeredDate;

    public CommuteAlertType CheckDueAlert(AppSettings settings, DateTime localNow)
    {
        DateOnly today = DateOnly.FromDateTime(localNow);

        if (ShouldTrigger(settings.MorningAlert, localNow, today, _lastMorningTriggeredDate))
        {
            _lastMorningTriggeredDate = today;
            return CommuteAlertType.MorningToWork;
        }

        if (ShouldTrigger(settings.EveningAlert, localNow, today, _lastEveningTriggeredDate))
        {
            _lastEveningTriggeredDate = today;
            return CommuteAlertType.EveningToHome;
        }

        return CommuteAlertType.None;
    }

    public static bool TryParseTime(string? timeHHmm, out TimeOnly time)
    {
        return TimeOnly.TryParseExact(
            timeHHmm?.Trim(),
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out time);
    }

    private static bool ShouldTrigger(CommuteAlertConfig config, DateTime localNow, DateOnly today, DateOnly? lastTriggeredDate)
    {
        if (!config.Enabled)
        {
            return false;
        }

        if (lastTriggeredDate == today)
        {
            return false;
        }

        if (!config.ActiveDays.Contains(localNow.DayOfWeek))
        {
            return false;
        }

        if (!TryParseTime(config.TimeHHmm, out TimeOnly targetTime))
        {
            return false;
        }

        TimeOnly currentTime = TimeOnly.FromDateTime(localNow);
        // Trigger within a 2-minute window after the configured minute so a 30s timer never misses it.
        TimeSpan diff = currentTime - targetTime;
        return diff >= TimeSpan.Zero && diff < TimeSpan.FromMinutes(2);
    }
}
