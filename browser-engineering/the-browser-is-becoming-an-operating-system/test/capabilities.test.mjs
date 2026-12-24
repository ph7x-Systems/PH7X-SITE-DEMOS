// The capability inspector's own arithmetic, without a browser: the checks themselves need one.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { CHECKS, size } from '../src/capabilities.js';

test('a storage amount is written in the binary unit it is counted in', () => {
  assert.deepEqual([0, 512, 34567, 5 * 1048576, 1073741824 * 2.5, 1073741824 * 279.4].map(size),
    ['0 bytes', '512 bytes', '34 KiB', '5.0 MiB', '2.5 GiB', '279 GiB']);
});

test('the storage check writes what this origin uses and is offered in those units', async () => {
  // It wrote 0.000 GiB for a use of a few kilobytes: the amount went through a formatter of its own.
  const check = CHECKS.find(([, id]) => id === 'storage-estimate');
  const own = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  Object.defineProperty(globalThis, 'navigator', { configurable: true, writable: true,
    value: { storage: { estimate: async () => ({ usage: 34567, quota: 1073741824 * 279.4 }) } } });
  try {
    assert.deepEqual(await check[4](), { status: 'available', detail: '34 KiB used of 279 GiB offered to this origin' });
  } finally {
    if (own) Object.defineProperty(globalThis, 'navigator', own);
    else delete globalThis.navigator;
  }
});
