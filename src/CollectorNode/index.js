// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The Aftory Collector SDK for Node.js (PSCP-107, docs/87).
//
//   const { start } = require('aftory-collector');            // or: import { start } from 'aftory-collector';
//   start({ enabled: true, endpoint: 'https://aftory.customer.example', installationExternalId: 'hospital-north-prod',
//           applicationDirectory: __dirname });
//
// It observes its own process at start-up and on a heartbeat and pushes each observation to the operator's Aftory. It
// opens no port, and nothing it does can block or fail the application.
'use strict';

const collector = require('./lib/collector.js');

exports.start = collector.start;
exports.current = collector.current;
exports.METHOD = collector.METHOD;
