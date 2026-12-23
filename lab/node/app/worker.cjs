// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
'use strict';

const http = require('node:http');
const collector = require('aftory-collector');

collector.start({
  enabled: true,
  endpoint: process.env.LAB_AFTORY,
  installationExternalId: process.env.LAB_INSTALLATION_ID,
  nodeExternalId: process.env.LAB_NODE_ID,
  applicationDirectory: __dirname,
  heartbeatInterval: 10,
});

import('./shop/page.mjs').then(({ render }) => {
  http.createServer((request, response) => {
    response.setHeader('Content-Type', 'text/plain; charset=utf-8');
    response.end(render());
  }).listen(Number(process.env.LAB_PORT), '127.0.0.1');
});
