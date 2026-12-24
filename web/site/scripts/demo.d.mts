// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
export function demoFile(address: string): { type: string; body: Buffer } | null;
export function serveDemo(): Promise<{ url: string; close: () => void }>;
