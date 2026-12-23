// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

export interface CollectorOptions {
  /** Nothing is sent without it. AFTORY_COLLECTOR_DISABLED=true on the machine wins over it. */
  enabled?: boolean;
  /** Address of the customer's Aftory: https, or http to this machine. The token comes from AFTORY_COLLECTOR_TOKEN only. */
  endpoint?: string;
  installationExternalId?: string;
  /** Default: the name of the machine, in lower case. */
  nodeExternalId?: string;
  /** Only a claim; Aftory never recognises a release by it. */
  claimedReleaseExternalId?: string;
  /** The directory with the application's code; its packages are found from there. */
  applicationDirectory?: string | URL;
  /** Seconds between observations, 10 to 86400. Default 900. */
  heartbeatInterval?: number;
  /** Default 10. */
  maxQueuedEvents?: number;
  /** Seconds. Default 10. */
  requestTimeout?: number;
  /** Seconds. Default 300. */
  maxRetryDelay?: number;
}

/** What the collector did last, for the application's own health page. Never contains the token. */
export interface CollectorStatus {
  enabled: boolean;
  disabledReason: string | null;
  lastObservedAt: string | null;
  lastDeliveredAt: string | null;
  lastFailure: string | null;
  lastFailureAt: string | null;
  consecutiveFailures: number;
  queued: number;
  dropped: number;
  /** Another process of this application runs the same code and reports it. */
  standby: boolean;
}

export interface Collector {
  readonly status: CollectorStatus;
  /** Ends the reports of this process. Not needed at exit: the collector never keeps a process alive. */
  stop(): void;
}

/** Starts the collector of this process, once; a second call returns the first one. Never throws. */
export function start(options?: CollectorOptions): Collector;
export function current(): Collector | null;
export const METHOD: string;
