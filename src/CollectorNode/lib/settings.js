// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Settings after opt-in, opt-out and validation (docs/85 §2): either usable, or the reason the collector stays off.
'use strict';

const fs = require('node:fs');
const net = require('node:net');
const os = require('node:os');
const path = require('node:path');
const { fileURLToPath } = require('node:url');

const OPT_OUT_VARIABLE = 'AFTORY_COLLECTOR_DISABLED';
const TOKEN_VARIABLE = 'AFTORY_COLLECTOR_TOKEN';
const EXTERNAL_ID = /^[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}$/;
const KNOWN = new Set([
  'enabled', 'endpoint', 'installationExternalId', 'nodeExternalId', 'claimedReleaseExternalId', 'applicationDirectory', 'heartbeatInterval',
  'maxQueuedEvents', 'requestTimeout', 'maxRetryDelay',
]);

const off = (disabledReason) => ({ enabled: false, disabledReason });

/** Opt-out first, then opt-in, then everything a request needs. */
function read(options, environment = process.env) {
  if (/^(1|true|yes)$/i.test((environment[OPT_OUT_VARIABLE] ?? '').trim())) return off('opted_out');
  if (!/^true$/i.test(String(options?.enabled ?? '').trim())) return off('not_enabled');
  const endpoint = endpointOf(options.endpoint);
  if (!endpoint) return off('endpoint_invalid');
  const token = (environment[TOKEN_VARIABLE] ?? '').trim();
  // A token with a line break or a letter outside ASCII could not be a header; it is not one of Aftory's either.
  if (!/^[\x21-\x7e]+$/.test(token)) return off('token_missing');
  const text = (value) => String(value ?? '').trim();
  const installation = text(options.installationExternalId);
  const node = text(options.nodeExternalId) || os.hostname().toLowerCase();
  const claimedRelease = text(options.claimedReleaseExternalId) || null;
  if (![installation, node, claimedRelease ?? 'none'].every((id) => EXTERNAL_ID.test(id))) return off('identity_invalid');

  const heartbeat = seconds(options.heartbeatInterval, 900);
  if (Number.isNaN(heartbeat)) return off('setting_invalid');
  if (heartbeat < 10 || heartbeat > 86_400) return off('heartbeat_invalid');
  const timeout = seconds(options.requestTimeout, 10);
  const maxRetryDelay = seconds(options.maxRetryDelay, 300);
  const maxQueued = options.maxQueuedEvents ?? 10;
  const directory = directoryOf(options.applicationDirectory);
  const valid = Object.keys(options).every((k) => KNOWN.has(k)) && timeout > 0 && timeout <= 3600 && maxRetryDelay >= 2 && maxRetryDelay <= 86_400
    && Number.isInteger(maxQueued) && maxQueued >= 1 && maxQueued <= 1000 && directory;
  if (!valid) return off('setting_invalid');
  return {
    enabled: true, disabledReason: null, ...endpoint, token, installation, node, claimedRelease, directory, heartbeat, timeout, maxRetryDelay, maxQueued,
    maxEventBytes: 1024 * 1024,
  };
}

function seconds(value, fallback) {
  if (value === undefined || value === null) return fallback;
  return typeof value === 'number' && Number.isFinite(value) ? value : NaN;
}

function directoryOf(value) {
  try {
    const directory = path.resolve(value instanceof URL || String(value).startsWith('file:') ? fileURLToPath(value) : value);
    return fs.statSync(directory).isDirectory() ? directory : null;
  } catch {
    return null;
  }
}

/** The ingest address and its origin (for the log). https, or http to this machine; no credentials in the address. */
function endpointOf(value) {
  const text = typeof value === 'string' || value instanceof URL ? String(value).trim() : '';
  if (!/^https?:\/\/[^/?#@]+(\/[^?#]*)?$/i.test(text) || !/^[\x21-\x7e]+$/.test(text) || text.includes('\\')) return null;
  let url;
  try {
    url = new URL(text);
  } catch {
    return null;
  }
  const host = url.hostname.replace(/^\[|\]$/g, '');
  const loopback = host === 'localhost' || host === '::1' || (net.isIPv4(host) && host.startsWith('127.'));
  if (url.protocol !== 'https:' && !loopback) return null;
  return { ingestUrl: `${url.origin}${url.pathname.replace(/\/+$/, '')}/api/v1/ingest/events`, origin: url.origin };
}

module.exports = { read, OPT_OUT_VARIABLE, TOKEN_VARIABLE };
