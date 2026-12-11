using TrafficChecker.Models;
using TrafficChecker.Services;
using Xunit;

namespace TrafficChecker.Tests;

public class CommuteAlertSchedulerTests
{
    [Fact]
    public void CheckDueAlert_FiresOncePerWeekdayAndSkipsWeekend()
    {
        var settings = new AppSettings();
        settings.MorningAlert.Enabled = true;
        settings.MorningAlert.TimeHHmm = "08:00";
        settings.EveningAlert.Enabled = true;
        settings.EveningAlert.TimeHHmm = "17:50";

        var scheduler = new CommuteAlertScheduler();

        // Monday 08:00 -> fires morning alert
        var mondayMorning = new DateTime(2026, 12, 14, 8, 0, 15);
        Assert.Equal(CommuteAlertType.MorningToWork, scheduler.CheckDueAlert(settings, mondayMorning));

        // 30 seconds later on same day -> must not duplicate
        Assert.Equal(CommuteAlertType.None, scheduler.CheckDueAlert(settings, mondayMorning.AddSeconds(30)));

        // Monday 17:50 -> fires evening alert
        var mondayEvening = new DateTime(2026, 12, 14, 17, 50, 10);
        Assert.Equal(CommuteAlertType.EveningToHome, scheduler.CheckDueAlert(settings, mondayEvening));

        // Saturday 08:00 -> weekend skipped
        var saturdayMorning = new DateTime(2026, 12, 19, 8, 0, 10);
        Assert.Equal(CommuteAlertType.None, scheduler.CheckDueAlert(settings, saturdayMorning));
    }
}
