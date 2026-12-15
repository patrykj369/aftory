// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
package aftory.collector;

import java.time.Instant;

/** What the collector did last, for the application's own health page or logs. Never contains the token. */
public final class CollectorStatus {
    private final boolean enabled;
    private final String disabledReason;
    private final Instant lastObservedAt;
    private final Instant lastDeliveredAt;
    private final String lastFailure;
    private final Instant lastFailureAt;
    private final int consecutiveFailures;
    private final int queued;
    private final long dropped;

    CollectorStatus(boolean enabled, String disabledReason, Instant lastObservedAt, Instant lastDeliveredAt, String lastFailure, Instant lastFailureAt,
            int consecutiveFailures, int queued, long dropped) {
        this.enabled = enabled;
        this.disabledReason = disabledReason;
        this.lastObservedAt = lastObservedAt;
        this.lastDeliveredAt = lastDeliveredAt;
        this.lastFailure = lastFailure;
        this.lastFailureAt = lastFailureAt;
        this.consecutiveFailures = consecutiveFailures;
        this.queued = queued;
        this.dropped = dropped;
    }

    public boolean enabled() {
        return enabled;
    }

    public String disabledReason() {
        return disabledReason;
    }

    public Instant lastObservedAt() {
        return lastObservedAt;
    }

    public Instant lastDeliveredAt() {
        return lastDeliveredAt;
    }

    /** A code from {@link AftoryCollector}: unauthorized, forbidden, rejected, rate_limited, server_error, timeout, unreachable, not_observed, too_large. */
    public String lastFailure() {
        return lastFailure;
    }

    public Instant lastFailureAt() {
        return lastFailureAt;
    }

    public int consecutiveFailures() {
        return consecutiveFailures;
    }

    public int queued() {
        return queued;
    }

    public long dropped() {
        return dropped;
    }

    @Override
    public String toString() {
        return "CollectorStatus{enabled=" + enabled + ", disabledReason=" + disabledReason + ", lastObservedAt=" + lastObservedAt + ", lastDeliveredAt="
            + lastDeliveredAt + ", lastFailure=" + lastFailure + ", consecutiveFailures=" + consecutiveFailures + ", queued=" + queued + ", dropped=" + dropped + "}";
    }
}
