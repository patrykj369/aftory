// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
'use strict';

const assert = require('node:assert/strict');
const { test } = require('node:test');
const { inspect } = require('node:util');
const { read } = require('../lib/settings.js');

const ENV = { AFTORY_COLLECTOR_TOKEN: 'test-token' };
const GOOD = {
  enabled: true, endpoint: 'https://aftory.example/', installationExternalId: 'north-prod', nodeExternalId: 'web-1', applicationDirectory: __dirname,
};
const reason = (change, env = ENV) => read({ ...GOOD, ...change }, env).disabledReason;

test('defaults', () => {
  const s = read(GOOD, ENV);
  assert.deepEqual([s.disabledReason, s.ingestUrl, s.heartbeat, s.maxQueued, s.timeout, s.maxRetryDelay],
    [null, 'https://aftory.example/api/v1/ingest/events', 900, 10, 10, 300]);
});

test('opt-out wins, and opt-in is needed', () => {
  assert.equal(reason({ enabled: false }, { ...ENV, AFTORY_COLLECTOR_DISABLED: ' Yes ' }), 'opted_out');
  for (const enabled of [undefined, null, false, '', '1', 'yes', 1]) assert.equal(reason({ enabled }), 'not_enabled');
  assert.equal(reason({ enabled: 'true' }), null);
  assert.equal(read(undefined, ENV).disabledReason, 'not_enabled');
  assert.equal(read(null, ENV).disabledReason, 'not_enabled');
});

test('addresses', () => {
  for (const endpoint of ['https://a.example:8443/x', 'http://localhost:5080', 'http://127.0.0.1', 'http://[::1]:80', 'HTTPS://a.example', new URL('https://a.example')]) {
    assert.equal(reason({ endpoint }), null, String(endpoint));
  }
  for (const endpoint of [undefined, null, '', 'a.example', 'http://a.example', 'ftp://a.example', 'https://', 'https://u:p@a.example', 'https://@a.example', 'https://a.example?x=1',
    'https://a.example/#x', 'https://a.example:port', 'https://a.example/a b', 'https://a.example/\r\nX: y', 'http://localhost.evil.example', 'http://127.evil.example',
    'http://a.example\\@localhost', 5, {}]) {
    assert.equal(reason({ endpoint }), 'endpoint_invalid', String(endpoint));
  }
});

test('the token comes from the environment only', () => {
  for (const token of [undefined, '  ', 'a\nb', 'tokeń']) assert.equal(reason({}, { AFTORY_COLLECTOR_TOKEN: token }), 'token_missing');
  assert.equal(reason({ token: 'from-code' }), 'setting_invalid');
});

test('identities', () => {
  for (const bad of [{ installationExternalId: undefined }, { installationExternalId: 'a b' }, { nodeExternalId: '-x' }, { nodeExternalId: 'x'.repeat(129) },
    { claimedReleaseExternalId: 'a\nb' }]) {
    assert.equal(reason(bad), 'identity_invalid', inspect(bad));
  }
});

test('numbers and the directory', () => {
  for (const heartbeatInterval of [9, 86_401, -1]) assert.equal(reason({ heartbeatInterval }), 'heartbeat_invalid');
  for (const bad of [{ heartbeatInterval: '900' }, { heartbeatInterval: NaN }, { maxQueuedEvents: 0 }, { maxQueuedEvents: 1.5 }, { requestTimeout: 0 }, { maxRetryDelay: 1 },
    { applicationDirectory: undefined }, { applicationDirectory: 5 }, { applicationDirectory: '/no/such/directory' }, { applicationDirectory: __filename }, { typo: 1 }]) {
    assert.equal(reason(bad), 'setting_invalid', inspect(bad));
  }
  assert.equal(reason({ applicationDirectory: require('node:url').pathToFileURL(__dirname) }), null);
});

test('start() never throws, and starts once', () => {
  const { start, current } = require('../index.js');
  const collector = start({ enabled: Object.create(null) });
  assert.equal(collector.status.enabled, false);
  assert.equal(start({ enabled: true }), collector);
  assert.equal(current(), collector);
});
