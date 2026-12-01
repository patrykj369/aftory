// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Time;

namespace Aftory.Infrastructure.Time;

public sealed class SystemClock(TimeProvider timeProvider) : IClock
{
    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
}
