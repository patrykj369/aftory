// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// @vitest-environment node
import { expect, it } from 'vitest';
import example from '../../../../contracts/fixtures/customer-view/snapshot.v1.json';
import { normaliseCode, openSnapshot } from './seal';

it('opens what Aftory wrote, with a code typed in any way', async () => {
  expect(await openSnapshot(example.code, example.sealed)).toEqual(example.document);
  expect(normaliseCode(' test test-TEST testtest test ')).toBe(example.code);
  expect(normaliseCode('oil1')).toBe('0111');
});

it('does not open with another code, a changed byte or another format', async () => {
  const [header, , nonce, cipher = '', tag] = example.sealed.split('.');
  const changed = [header, '', nonce, (cipher.startsWith('A') ? 'B' : 'A') + cipher.slice(1), tag].join('.');
  const otherFormat = [btoa('{"alg":"none"}'), '', nonce, cipher, tag].join('.');
  for (const [code, sealed] of [
    ['TEST-TEST', example.sealed],
    [example.code, changed],
    [example.code, otherFormat],
    [example.code, '<html>the error page of a web server</html>'],
  ] as const)
    await expect(openSnapshot(code, sealed)).rejects.toMatchObject({ problem: 'wrong_key' });
});
