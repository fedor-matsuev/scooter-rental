using ScooterRental.Application.Security;
using Xunit;

namespace ScooterRental.Tests;

public class LoginThrottleTests
{
    [Fact]
    public void Active_Lock_Survives_Cleanup_Of_Old_Entries()
    {
        var clock = new ManualTimeProvider();
        var throttle = new LoginThrottle(clock, lockAfter: 5, lockFor: TimeSpan.FromMinutes(15));

        for (var i = 0; i < 5; i++) throttle.Fail("victim");
        Assert.True(throttle.IsLocked("victim"));

        // много «мусорных» логинов запускают очистку; блокировка настоящего логина должна пережить её
        for (var i = 0; i < 1200; i++) throttle.Fail($"noise-{i}");
        clock.Advance(TimeSpan.FromMinutes(1));
        throttle.Fail("trigger-cleanup");

        Assert.True(throttle.IsLocked("victim"));
    }

    [Fact]
    public void Lock_Expires_And_Counter_Is_Forgotten_After_Quiet_Period()
    {
        var clock = new ManualTimeProvider();
        var throttle = new LoginThrottle(clock, lockAfter: 5, lockFor: TimeSpan.FromMinutes(15));

        for (var i = 0; i < 5; i++) throttle.Fail("user");
        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.False(throttle.IsLocked("user"));

        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, throttle.Failures("user"));
    }
}
