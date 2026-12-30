// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Contract tests (PSCP-004): schemas compile, valid fixtures (including real lab output) pass,
// every invalid fixture is rejected, CSV templates follow their spec, and the OpenAPI document
// is valid and resolves every reference.

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { createPublicKey, verify } from 'node:crypto';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import Ajv2020 from 'ajv/dist/2020.js';
import AjvDraft7 from 'ajv';
import addFormats from 'ajv-formats';
import SwaggerParser from '@apidevtools/swagger-parser';
import { validateCsv, idsOf, parseCsv } from './csv.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const lab = join(root, '..', 'lab', 'fixtures');
const read = (p) => readFileSync(p, 'utf8');
const json = (p) => JSON.parse(read(p));

const ajv = new Ajv2020({ allErrors: true, strict: true, strictRequired: false });
addFormats(ajv);
for (const f of readdirSync(join(root, 'schemas')).filter((x) => x.endsWith('.json'))) ajv.addSchema(json(join(root, 'schemas', f)));
const schema = (name) => {
  const v = ajv.getSchema(`https://contracts.aftory.local/schemas/${name}.v1.schema.json`);
  assert.ok(v, `schema ${name} not found`);
  return v;
};

// Schemas carry stable $id URLs; tooling resolves them to the files in schemas/ (no network).
const ID_BASE = 'https://contracts.aftory.local/schemas/';
const parserOptions = {
  resolve: {
    aftory: {
      order: 1,
      canRead: (file) => file.url.startsWith(ID_BASE),
      read: (file) => read(join(root, 'schemas', file.url.slice(ID_BASE.length).split('#')[0])),
    },
  },
};

const accept = (name, doc, label) => {
  const validate = schema(name);
  assert.ok(validate(doc), `${label} should be valid: ${ajv.errorsText(validate.errors)}`);
};

test('real lab runtime events match the ingest schema', () => {
  const dirs = [join(lab, 'events'), join(lab, 'swap', '1-no-restart'), join(lab, 'swap', '2-after-restart'), join(lab, 'measure')];
  let count = 0;
  for (const dir of dirs) {
    for (const f of readdirSync(dir).filter((x) => x.endsWith('.json'))) {
      accept('ingest-event', json(join(dir, f)), `${dir}/${f}`);
      count++;
    }
  }
  assert.ok(count >= 8, `expected lab events, found ${count}`);
});

test('a file swapped without restart is representable and flagged', () => {
  const evt = json(join(lab, 'swap', '1-no-restart', 'a1.json'));
  accept('ingest-event', evt, 'swap a1');
  assert.ok(evt.artifacts.some((a) => a.diskChangedSinceStartup === true));
});

test('real lab release manifests match the release manifest schema', () => {
  for (const f of readdirSync(join(lab, 'releases'))) accept('release-manifest', json(join(lab, 'releases', f)), f);
});

test('real JVM lab output (PSCP-089) matches the schemas: release manifests and every event the agent sent', () => {
  const java = join(lab, 'java');
  for (const f of readdirSync(join(java, 'releases'))) accept('release-manifest', json(join(java, 'releases', f)), f);
  const events = readdirSync(join(java, 'collector')).filter((f) => f.endsWith('.json'));
  assert.ok(events.length >= 5, 'the lab run saved the events the agent sent');
  for (const f of events) {
    const evt = json(join(java, 'collector', f));
    accept('ingest-event', evt, f);
    assert.equal(evt.method, 'collector-sdk-jvm-v1');
  }
  const swapped = json(join(java, 'collector', '3-heartbeat-after-swap.json'));
  assert.ok(swapped.artifacts.some((a) => a.name === 'commons-text-1.10.0.jar' && a.diskChangedSinceStartup === true));
});

test('real Python lab output (PSCP-106) matches the schemas: release manifests and every event the collector sent', () => {
  const python = join(lab, 'python');
  const releases = readdirSync(join(python, 'releases')).map((f) => [f, json(join(python, 'releases', f))]);
  for (const [f, manifest] of releases) accept('release-manifest', manifest, f);
  const events = readdirSync(join(python, 'collector')).filter((f) => f.endsWith('.json'));
  assert.ok(events.length >= 8, 'the lab run saved the events the collector sent');
  for (const f of events) {
    const evt = json(join(python, 'collector', f));
    accept('ingest-event', evt, f);
    assert.equal(evt.method, 'collector-sdk-python-v1');
    assert.ok(evt.artifacts.every((a) => a.name.startsWith('tree:')), 'one artifact for the application and one for each package');
  }
  const digest = (f, name) => json(join(python, 'collector', f)).artifacts.find((a) => a.name === name).digest;
  assert.equal(digest('3-heartbeat-after-swap.json', 'tree:jinja2@3.1.6'), digest('1-startup.json', 'tree:jinja2@3.1.6'), 'the digest of what runs');
  assert.equal(digest('8-bytecode.json', 'tree:jinja2@3.1.6'), null, 'bytecode of another version proves nothing');
});

test('real Node.js lab output (PSCP-107) matches the schemas: release manifests and every event the collector sent', () => {
  const node = join(lab, 'node');
  for (const f of readdirSync(join(node, 'releases'))) accept('release-manifest', json(join(node, 'releases', f)), f);
  const events = readdirSync(join(node, 'collector')).filter((f) => f.endsWith('.json'));
  assert.ok(events.length >= 10, 'the lab run saved the events the collector sent');
  for (const f of events) {
    const evt = json(join(node, 'collector', f));
    accept('ingest-event', evt, f);
    assert.equal(evt.method, 'collector-sdk-node-v1');
    assert.ok(evt.artifacts.every((a) => a.name.startsWith('tree:')), 'one artifact for the application and one for each package');
  }
  const lodash = (f) => json(join(node, 'collector', f)).artifacts.find((a) => a.name === 'tree:lodash@4.18.1');
  assert.equal(lodash('3-heartbeat-after-swap.json').digest, lodash('1-startup.json').digest, 'the digest of what runs');
  assert.deepEqual(json(join(node, 'collector', '9-bundle.json')).artifacts.map((a) => a.name), ['tree:app'], 'a bundle is one file');
});

test('real C++ lab output (PSCP-108) matches the schemas: release manifests and every event the collector sent', () => {
  const native = join(lab, 'native');
  for (const f of readdirSync(join(native, 'releases'))) accept('release-manifest', json(join(native, 'releases', f)), f);
  const events = readdirSync(join(native, 'collector')).filter((f) => f.endsWith('.json'));
  assert.ok(events.length >= 10, 'the lab run saved the events the collector sent');
  for (const f of events) {
    const evt = json(join(native, 'collector', f));
    accept('ingest-event', evt, f);
    assert.equal(evt.method, 'collector-sdk-native-v1');
    assert.ok(evt.artifacts.every((a) => ['shopd', 'libshop.so', 'liblz4.so.1'].includes(a.name)), 'only files of the application');
  }
  const lz4 = (f) => json(join(native, 'collector', f)).artifacts.find((a) => a.name === 'liblz4.so.1');
  assert.equal(lz4('3-heartbeat-after-swap.json').digest, lz4('1-startup.json').digest, 'the digest of what runs');
  assert.deepEqual(json(join(native, 'collector', '9-static.json')).artifacts.map((a) => a.name), ['shopd'], 'everything linked into one file');
});

test('real Go and Rust lab output (PSCP-110) matches the schemas: release manifests and every event the collectors sent', () => {
  for (const language of ['go', 'rust']) {
    const dir = join(lab, language);
    const manifests = readdirSync(join(dir, 'releases')).map((f) => json(join(dir, 'releases', f)));
    for (const m of manifests) {
      accept('release-manifest', m, m.releaseExternalId);
      assert.deepEqual(m.artifacts.map((a) => a.name), ['shopd'], 'the application is one file');
    }
    assert.equal(new Set(manifests.map((m) => m.artifacts[0].digest)).size, 3);
    const events = readdirSync(join(dir, 'collector')).filter((f) => f.endsWith('.json'));
    assert.ok(events.length >= 8, 'the lab run saved the events the collector sent');
    for (const f of events) {
      const evt = json(join(dir, 'collector', f));
      accept('ingest-event', evt, `${language}/${f}`);
      assert.equal(evt.method, 'collector-sdk-native-v1');
    }
  }
});

test('real PHP lab output (PSCP-109) matches the schemas: release manifests and every event the collector sent', () => {
  const php = join(lab, 'php');
  for (const f of readdirSync(join(php, 'releases'))) accept('release-manifest', json(join(php, 'releases', f)), f);
  const events = readdirSync(join(php, 'collector')).filter((f) => f.endsWith('.json'));
  assert.ok(events.length >= 12, 'the lab run saved the events the collector sent');
  for (const f of events) {
    const evt = json(join(php, 'collector', f));
    accept('ingest-event', evt, f);
    assert.equal(evt.method, 'collector-sdk-php-v1');
    assert.ok(evt.artifacts.every((a) => a.name.startsWith('tree:')), 'one artifact for the application and one for each package');
  }
  const twig = (f) => json(join(php, 'collector', f)).artifacts.find((a) => a.name === 'tree:twig+twig@v3.32.1');
  assert.equal(twig('3-heartbeat-after-swap.json').digest, twig('1-startup.json').digest, 'the digest of what runs');
  assert.equal(twig('8-worker-after.json').digest, twig('1-startup.json').digest, 'the forgotten worker runs the old package');
});

test('hand-written valid fixtures pass', () => {
  for (const f of readdirSync(join(root, 'fixtures', 'valid'))) {
    const name = f.startsWith('findings') ? 'findings-import' : f.startsWith('release') ? 'release-manifest' : 'ingest-event';
    accept(name, json(join(root, 'fixtures', 'valid', f)), f);
  }
});

test('a signed offline report from aftory-measure matches its schema and verifies with node crypto (PSCP-062)', () => {
  const dir = join(root, 'fixtures', 'signed-report');
  const report = json(join(dir, 'report.json'));
  accept('signed-report', report, 'signed-report/report.json');
  const payload = Buffer.from(report.payload, 'base64');
  const evt = JSON.parse(payload.toString('utf8'));
  accept('ingest-event', evt, 'signed report payload');
  assert.equal(evt.kind, 'offline-runtime');
  // What is signed: the context line with the key id, then the payload bytes as they are.
  const signed = Buffer.concat([Buffer.from(`aftory-signed-report-v1\n${report.keyId}\n`, 'utf8'), payload]);
  const key = createPublicKey(read(join(dir, 'public.pem')));
  const signature = Buffer.from(report.signature, 'base64');
  assert.equal(verify('sha256', signed, { key, dsaEncoding: 'ieee-p1363' }, signature), true);
  const otherId = Buffer.concat([Buffer.from(`aftory-signed-report-v1\n00000000-0000-4000-8000-000000000000\n`, 'utf8'), payload]);
  assert.equal(verify('sha256', otherId, { key, dsaEncoding: 'ieee-p1363' }, signature), false);
  const tampered = Buffer.from(signed);
  tampered[tampered.length - 5] ^= 1;
  assert.equal(verify('sha256', tampered, { key, dsaEncoding: 'ieee-p1363' }, signature), false);
  // The envelope admits nothing else: no verdict, no tenant, no second signature scheme.
  const validate = schema('signed-report');
  assert.equal(validate({ ...report, verified: true }), false);
  assert.equal(validate({ ...report, algorithm: 'rsa-pss-sha256' }), false);
  assert.equal(validate({ ...report, signature: report.signature.slice(4) }), false);
});

test('the lab SCA result agrees with the findings fixture', () => {
  const sca = json(join(lab, 'sca', 'lab-app-b101.vulnerable.json'));
  const advisories = JSON.stringify(sca).match(/GHSA-[a-z0-9-]+/g) ?? [];
  const fixture = json(join(root, 'fixtures', 'valid', 'findings-import-b101.json'));
  assert.deepEqual([...new Set(advisories)], fixture.findings.map((x) => x.vulnerabilityId));
});

test('every invalid fixture is rejected for its schema', () => {
  const dir = join(root, 'fixtures', 'invalid');
  const index = json(join(dir, 'index.json'));
  const files = readdirSync(dir).filter((f) => f.endsWith('.json') && f !== 'index.json');
  assert.deepEqual(files.sort(), Object.keys(index).filter((k) => !k.startsWith('$')).sort(), 'index.json lists every invalid fixture');
  for (const f of files) {
    const validate = schema(index[f].schema);
    assert.equal(validate(json(join(dir, f))), false, `${f} must be rejected: ${index[f].reason}`);
  }
});

const spec = json(join(root, 'csv', 'columns.v1.json'));

test('CSV templates are valid against their column spec', () => {
  const customers = read(join(root, 'csv', 'customers.v1.csv'));
  const installations = read(join(root, 'csv', 'installations.v1.csv'));
  const nodes = read(join(root, 'csv', 'nodes.v1.csv'));
  const known = { customers: idsOf(spec, 'customers', customers), installations: idsOf(spec, 'installations', installations) };
  assert.deepEqual(validateCsv(spec, 'customers', customers, known), []);
  assert.deepEqual(validateCsv(spec, 'installations', installations, known), []);
  assert.deepEqual(validateCsv(spec, 'nodes', nodes, known), []);
  assert.deepEqual(validateCsv(spec, 'environment', read(join(root, 'csv', 'environment.v1.csv')), known), []);
});

test('a CSV file separated by semicolons, as Excel saves it in Poland, reads the same', () => {
  const text = read(join(root, 'csv', 'installations.v1.csv'));
  assert.deepEqual(parseCsv(text.replaceAll(',', ';')), parseCsv(text));
});

test('invalid CSV files are rejected with row-level codes', () => {
  const dir = join(root, 'fixtures', 'invalid', 'csv');
  const known = {
    customers: idsOf(spec, 'customers', read(join(root, 'csv', 'customers.v1.csv'))),
    installations: idsOf(spec, 'installations', read(join(root, 'csv', 'installations.v1.csv'))),
  };
  const codes = (file, f) => validateCsv(spec, file, read(join(dir, f)), known).map((e) => e.code);

  assert.deepEqual(codes('customers', 'customers-formula.csv'), ['formula_prefix']);
  assert.deepEqual(codes('customers', 'customers-wrong-header-order.csv'), ['header_mismatch']);
  assert.deepEqual(codes('installations', 'installations-bad-enum-and-reference.csv').sort(), ['invalid_value', 'unknown_reference']);
  assert.deepEqual(codes('installations', 'installations-confirmed-without-source.csv').sort(), ['invalid_timestamp', 'required_with']);
  assert.deepEqual(codes('nodes', 'nodes-duplicate.csv'), ['duplicate']);
});

test('OpenAPI document is valid and every reference resolves', async () => {
  const api = await SwaggerParser.validate(join(root, 'openapi', 'aftory-api.v1.yaml'), parserOptions);
  assert.equal(api.openapi.startsWith('3.1'), true);
  for (const [path, item] of Object.entries(api.paths)) {
    for (const [method, op] of Object.entries(item)) {
      if (typeof op !== 'object' || !op.operationId) continue;
      assert.ok(['implemented', 'planned'].includes(op['x-aftory-status']), `${method} ${path} needs x-aftory-status`);
      assert.match(op['x-aftory-task'] ?? '', /^PSCP-\d{3}$/, `${method} ${path} needs x-aftory-task`);
    }
  }
});

test('OpenAPI covers every route listed in docs/06 §3', async () => {
  const api = await SwaggerParser.parse(join(root, 'openapi', 'aftory-api.v1.yaml'), parserOptions);
  const expected = [
    'get /products', 'post /products', 'post /products/{productId}/releases', 'post /releases/{releaseId}/sbom-imports',
    'post /installation-imports', 'post /installation-imports/{importId}/commit', 'get /installations/{installationId}',
    'get /installations/{installationId}/nodes', 'post /installations/{installationId}/topology-observations',
    'post /releases/{releaseId}/finding-imports', 'put /releases/{releaseId}/assessments/{vulnerabilityId}', 'post /assessments/{assessmentId}/approve',
    'get /exposures', 'post /ingest/events', 'get /evidence/{evidenceId}', 'get /evaluations/{evaluationId}',
    'post /campaigns', 'get /campaigns/{campaignId}', 'post /campaigns/{campaignId}/plans', 'post /plans/{planId}/approve',
    'post /campaigns/{campaignId}/communications', 'post /campaigns/{campaignId}/exceptions', 'post /campaigns/{campaignId}/close',
    'post /campaigns/{campaignId}/reports', 'get /campaign-reports/{reportId}/export', 'get /overview', 'get /jobs/{jobId}', 'post /jobs/{jobId}/retry',
  ];
  const actual = Object.entries(api.paths).flatMap(([p, item]) => Object.keys(item).filter((m) => m !== 'parameters').map((m) => `${m} ${p}`));
  for (const route of expected) assert.ok(actual.includes(route), `missing ${route}`);
});

test('implemented operations match the running API surface', async () => {
  const api = await SwaggerParser.parse(join(root, 'openapi', 'aftory-api.v1.yaml'), parserOptions);
  const endpoints = join(root, '..', 'src', 'Api', 'Endpoints');
  const source = readdirSync(endpoints).filter((f) => f.endsWith('.cs')).map((f) => read(join(endpoints, f))).join('\n');
  // Mapped routes as "METHOD path", with route constraints such as {userId:guid} normalised to {userId}.
  const mapped = new Set([...source.matchAll(/app\.Map(Get|Post|Put|Delete|Patch)\("([^"]+)"/g)]
    .map(([, m, p]) => `${m.toLowerCase()} ${p.replace(/\{(\w+):[^}]+\}/g, '{$1}')}`));
  const implemented = Object.entries(api.paths).flatMap(([p, item]) =>
    Object.entries(item).filter(([, op]) => op?.['x-aftory-status'] === 'implemented').map(([m]) => `${m} /api/v1${p}`));
  for (const route of implemented) assert.ok(mapped.has(route), `${route} is marked implemented but not mapped in the API`);
  const documented = new Set(implemented);
  for (const route of mapped) assert.ok(documented.has(route), `${route} is mapped in the API but not marked implemented in the contract`);
});

test('the ingest example in docs/06 §4 is a valid event', () => {
  const doc = read(join(root, '..', 'docs', '06_ARCHITECTURE_INTEGRATIONS.md'));
  const example = /```json\n([\s\S]*?)```/.exec(doc)?.[1];
  assert.ok(example, 'docs/06 has a JSON example');
  accept('ingest-event', JSON.parse(example), 'docs/06 §4 example');
});

test('real lab SBOMs are valid against the vendored official CycloneDX schemas (PSCP-011)', () => {
  const vendor = join(root, 'schemas', 'vendor', 'cyclonedx');
  for (const version of ['1.6', '1.7']) {
    // The official schemas are draft-07 and carry annotation keywords (meta:enum), hence not strict.
    const cdx = new AjvDraft7({ allErrors: true, strict: false, validateFormats: false });
    for (const f of readdirSync(join(vendor, version)).filter((n) => n.endsWith('.json'))) cdx.addSchema(json(join(vendor, version, f)), f);
    const validate = cdx.getSchema(`bom-${version}.schema.json`);
    assert.ok(validate, `bom-${version} schema compiles`);
    for (const f of readdirSync(join(lab, 'sbom'))) {
      const doc = json(join(lab, 'sbom', f));
      if (version === '1.6') {
        doc.specVersion = '1.6';
        doc.$schema = 'http://cyclonedx.org/schema/bom-1.6.schema.json';
      }
      assert.ok(validate(doc), `${f} as ${version}: ${JSON.stringify(validate.errors?.slice(0, 3))}`);
    }
    assert.equal(validate({ bomFormat: 'CycloneDX', specVersion: version, components: [{ type: 'spaceship', name: 'x' }] }), false);
  }
});

test('real SPDX JSON from Syft and Trivy is valid against the vendored official SPDX schemas (PSCP-060)', () => {
  const vendor = join(root, 'schemas', 'vendor', 'spdx');
  const dir = join(lab, 'sbom-formats');
  const files = readdirSync(dir).filter((n) => n.endsWith('.spdx.json'));
  assert.ok(files.length >= 3, 'lab/fixtures/sbom-formats has the SPDX JSON fixtures');
  for (const version of ['2.2', '2.3']) {
    const spdx = new AjvDraft7({ allErrors: true, strict: false, validateFormats: false });
    const validate = spdx.compile(json(join(vendor, version, 'spdx-schema.json')));
    for (const f of files) {
      const doc = json(join(dir, f));
      if (doc.spdxVersion !== `SPDX-${version}`) continue;
      assert.ok(validate(doc), `${f}: ${JSON.stringify(validate.errors?.slice(0, 3))}`);
    }
    assert.equal(validate({ spdxVersion: `SPDX-${version}`, SPDXID: 'SPDXRef-DOCUMENT', name: 'x', dataLicense: 'CC0-1.0' }), false, 'creationInfo is required');
  }
});

test('exported VEX examples are valid OpenVEX 0.2.0 and CycloneDX 1.6 (PSCP-061)', () => {
  const vex = join(root, 'fixtures', 'vex');
  // The official OpenVEX schema is draft 2020-12 with format "iri", which ajv-formats does not define.
  const open = new Ajv2020({ allErrors: true, strict: false, validateFormats: false });
  const validateOpen = open.compile(json(join(root, 'schemas', 'vendor', 'openvex', 'openvex_json_schema_0.2.0.json')));
  const openDoc = json(join(vex, 'lab-app-b101.openvex.json'));
  assert.ok(validateOpen(openDoc), JSON.stringify(validateOpen.errors?.slice(0, 3)));
  assert.equal(validateOpen({ ...openDoc, statements: [{ ...openDoc.statements[0], status: 'maybe' }] }), false);

  const cdx = new AjvDraft7({ allErrors: true, strict: false, validateFormats: false });
  const vendor = join(root, 'schemas', 'vendor', 'cyclonedx', '1.6');
  for (const f of readdirSync(vendor).filter((n) => n.endsWith('.json'))) cdx.addSchema(json(join(vendor, f)), f);
  const validateCdx = cdx.getSchema('bom-1.6.schema.json');
  const cdxDoc = json(join(vex, 'lab-app-b101.vex.cdx.json'));
  assert.ok(validateCdx(cdxDoc), JSON.stringify(validateCdx.errors?.slice(0, 3)));
  assert.equal(validateCdx({ ...cdxDoc, vulnerabilities: [{ id: 'CVE-2099-0001', analysis: { state: 'maybe' } }] }), false);
});

test('example public advisories are valid CSAF 2.0 (PSCP-100)', () => {
  const vendor = join(root, 'schemas', 'vendor', 'csaf', '2.0');
  const csaf = new Ajv2020({ allErrors: true, strict: false });
  addFormats(csaf);
  csaf.addMetaSchema(json(join(root, 'node_modules', 'ajv', 'dist', 'refs', 'json-schema-draft-07.json')));
  // The CSAF schema names the CVSS schemas by address without the ?date their $id carries.
  for (const v of ['2.0', '3.0', '3.1']) {
    const { $id: _, id: __, ...cvss } = json(join(vendor, `cvss-v${v}.json`));
    csaf.addSchema({ ...cvss, $schema: 'http://json-schema.org/draft-07/schema#' }, `https://www.first.org/cvss/cvss-v${v}.json`);
  }
  const validate = csaf.compile(json(join(vendor, 'csaf_json_schema.json')));
  const dir = join(root, 'fixtures', 'csaf');
  const files = readdirSync(dir);
  assert.ok(files.length >= 2);
  for (const f of files) {
    const doc = json(join(dir, f));
    assert.ok(validate(doc), `${f}: ${JSON.stringify(validate.errors?.slice(0, 3))}`);
    const { tracking } = doc.document;
    assert.equal(f, `${tracking.id.toLowerCase().replace(/[^+\-a-z0-9]+/g, '_')}.json`, 'the file name comes from the identifier');
    assert.equal(tracking.version, tracking.revision_history.at(-1).number);
    assert.equal(tracking.current_release_date, tracking.revision_history.at(-1).date);
    for (const v of doc.vulnerabilities) {
      const all = Object.values(v.product_status).flat();
      assert.equal(new Set(all).size, all.length, 'a version has one status');
      for (const id of v.product_status.known_affected ?? []) assert.ok(v.remediations.some((r) => r.product_ids.includes(id)), `${id} needs a remediation`);
    }
    assert.equal(validate({ ...doc, document: { ...doc.document, tracking: { ...tracking, status: 'done' } } }), false);
  }
});
