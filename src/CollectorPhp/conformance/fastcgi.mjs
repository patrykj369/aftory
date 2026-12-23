// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// PHP-FPM for tests: starts a server of its own on a socket in a directory, and asks it for pages as a web server would.

import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { existsSync } from 'node:fs';
import { chmod, mkdir, writeFile } from 'node:fs/promises';
import { createConnection } from 'node:net';
import { join } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';

const FPM = process.env.AFTORY_PHP_FPM ?? ['/usr/sbin/php-fpm8.5', '/usr/sbin/php-fpm8.4', '/usr/sbin/php-fpm8.3', '/usr/sbin/php-fpm8.2'].find(existsSync) ?? 'php-fpm';

const record = (type, content) => {
  const header = Buffer.alloc(8);
  header.writeUInt8(1, 0);
  header.writeUInt8(type, 1);
  header.writeUInt16BE(1, 2);
  header.writeUInt16BE(content.length, 4);
  return Buffer.concat([header, content]);
};
const length = (n) => (n < 128 ? Buffer.from([n]) : Buffer.from([0x80 | (n >>> 24), (n >>> 16) & 0xff, (n >>> 8) & 0xff, n & 0xff]));
const parameters = (values) =>
  Buffer.concat(Object.entries(values).flatMap(([k, v]) => [length(Buffer.byteLength(k)), length(Buffer.byteLength(v)), Buffer.from(k), Buffer.from(v)]));

/** The body of a page and what the script wrote to its error stream. Resolves when the visitor has the answer, whatever PHP does afterwards. */
export function request(socket, script, extra = {}) {
  return new Promise((resolve, reject) => {
    const connection = createConnection(socket);
    let input = Buffer.alloc(0);
    let output = '';
    let errors = '';
    connection.on('error', reject);
    connection.on('close', () => reject(new Error(`PHP-FPM closed the connection: ${errors}`)));
    connection.on('data', (chunk) => {
      input = Buffer.concat([input, chunk]);
      while (input.length >= 8 && input.length >= 8 + input.readUInt16BE(4) + input.readUInt8(6)) {
        const type = input.readUInt8(1);
        const content = input.subarray(8, 8 + input.readUInt16BE(4)).toString();
        input = input.subarray(8 + input.readUInt16BE(4) + input.readUInt8(6));
        if (type === 6) output += content;
        if (type === 7) errors += content;
        if (type === 3) {
          connection.destroy();
          resolve({ body: output.slice(output.indexOf('\r\n\r\n') + 4), errors });
        }
      }
    });
    const values = { GATEWAY_INTERFACE: 'CGI/1.1', REQUEST_METHOD: 'GET', SERVER_PROTOCOL: 'HTTP/1.1', SCRIPT_NAME: '/index.php', REQUEST_URI: '/', SCRIPT_FILENAME: script, ...extra };
    connection.write(Buffer.concat([
      record(1, Buffer.from([0, 1, 0, 0, 0, 0, 0, 0])), record(4, parameters(values)), record(4, Buffer.alloc(0)), record(5, Buffer.alloc(0)),
    ]));
  });
}

/** `settings` are php.ini settings. */
export async function startServer(dir, { env = process.env, settings = {}, workers = 3 } = {}) {
  await mkdir(join(dir, 'tmp'), { recursive: true });
  // The workers are another user when the tests run as root.
  await chmod(dir, 0o755);
  await chmod(join(dir, 'tmp'), 0o777);
  const socket = join(dir, 'fpm.sock');
  const root = process.getuid?.() === 0;
  await writeFile(join(dir, 'fpm.conf'), [
    '[global]', 'daemonize = no', `error_log = ${join(dir, 'fpm.log')}`, 'log_level = warning', '[www]', `listen = ${socket}`, 'pm = static', `pm.max_children = ${workers}`, 'clear_env = no',
    // The number, because the group has another name on each distribution.
    'catch_workers_output = yes', ...(root ? ['user = nobody', 'group = 65534', 'listen.mode = 0666'] : []), '',
  ].join('\n'));
  const ini = { 'opcache.enable': 1, display_errors: 0, sys_temp_dir: join(dir, 'tmp'), ...settings };
  const child = spawn(FPM, ['-O', '-y', join(dir, 'fpm.conf'), ...Object.entries(ini).flatMap(([k, v]) => ['-d', `${k}=${v}`])], {
    env, stdio: ['ignore', 'ignore', 'pipe'],
  });
  const server = {
    child, socket, stderr: '',
    get: (script, extra) => request(socket, script, extra),
    /** What a deployment does: the server stays, its workers and its OPcache are new. */
    async reload() {
      child.kill('SIGUSR2');
      await sleep(700);
    },
    async stop() {
      if (child.exitCode === null && child.signalCode === null) {
        child.kill('SIGTERM');
        await once(child, 'exit');
      }
    },
  };
  child.stderr.on('data', (text) => { server.stderr += text; });
  for (let i = 0; !existsSync(socket); i++) {
    if (i > 100 || child.exitCode !== null) throw new Error(`PHP-FPM did not start: ${server.stderr}`);
    await sleep(50);
  }
  return server;
}
