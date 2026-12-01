// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Time;

namespace Aftory.UnitTests;

public class SystemClockTests
{
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void Reads_time_from_the_injected_provider()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var clock = new SystemClock(new FixedTimeProvider(fixedNow));

        Assert.Equal(fixedNow, clock.UtcNow);
    }
}
